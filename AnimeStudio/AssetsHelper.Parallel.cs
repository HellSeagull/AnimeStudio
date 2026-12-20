using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace AnimeStudio
{
    // Fork (HellSeagull): multi-threaded AssetMap build. This file is fork-owned (it does not exist
    // upstream), so upstream merges never conflict here. See FORK.md, "Merging upstream".
    //
    // Every input file is loaded by a worker thread with its own AssetsManager, and BuildAssetMap
    // runs on that worker. All container / animator / MiHoYoBinData fix-ups in BuildAssetMap resolve
    // inside the bundle that is loaded at that moment (PPtr lookups go through that manager), so
    // files are independent. The calling thread writes each file's entries in input order, so the
    // map is the same as the serial build. MapThreads = 1 runs the unchanged upstream loop.
    public static partial class AssetsHelper
    {
        /// <summary>
        /// Worker threads for AssetMap builds: 0 = automatic, 1 = serial (the upstream code path),
        /// N = N threads. The ANIMESTUDIO_MAP_THREADS environment variable overrides it.
        /// </summary>
        public static int MapThreads = 0;

        public const string MapThreadsVariable = "ANIMESTUDIO_MAP_THREADS";

        /// <summary>
        /// Set when BuildAssetMap caught an exception: it only logs "AssetMap was not build" as a
        /// warning, so the CLI checks this flag to exit with code 1.
        /// </summary>
        public static bool AssetMapFailed;

        // Automatic mode: at most one worker per logical core and per GiB of RAM (one worker holds
        // one decompressed bundle; the serial build peaked at about 430 MB), and never more than this.
        private const int MaxMapThreads = 32;
        private const long MapWorkerMemoryBudget = 1L << 30;

        /// <summary>
        /// Same contract as <c>ForEachLoadedBundle(files, file => { batch.Clear(); collect(file, batch); consume(batch); })</c>:
        /// <paramref name="collect"/> fills the entries of one loaded bundle, <paramref name="consume"/> receives
        /// them on the calling thread, in input-file order. With more than one thread, collect runs on
        /// worker threads and consume gets all the entries of a file at once.
        /// </summary>
        private static void ForEachLoadedBundleCollect(string[] files, Game game, Action<string, List<AssetEntry>> collect, Action<List<AssetEntry>> consume)
        {
            var threads = ResolveMapThreads(game, files.Length);
            if (threads <= 1)
            {
                var batch = new List<AssetEntry>(256);
                ForEachLoadedBundle(files, file =>
                {
                    batch.Clear();
                    collect(file, batch);
                    consume(batch);
                });
                return;
            }

            // Same preparation as ForEachLoadedBundle, done once on this thread (it may write merged files).
            var path = Path.GetDirectoryName(Path.GetFullPath(files[0]));
            ImportHelper.MergeSplitAssets(path);
            var fileList = ImportHelper.ProcessingSplitFiles(files.ToList());
            if (fileList.Length == 0)
            {
                return;
            }
            threads = Math.Min(threads, fileList.Length);
            Logger.Info($"Building AssetMap on {threads} threads");

            // AssetsManager.Load clears this static dictionary after every file. It is empty during a
            // map build; clearing it here (as the first serial load would) keeps the concurrent
            // Clear() calls from the workers no-ops.
            ClearOffsets();

            var run = new ParallelMapRun
            {
                Files = fileList,
                Results = new MapFileResult[fileList.Length],
                // At most this many files are loaded or waiting ahead of the writer (bounds RAM).
                Window = new SemaphoreSlim(threads * 4),
                Abort = new CancellationTokenSource(),
                Collect = collect,
                Game = game,
                UnityVersion = assetsManager.SpecifyUnityVersion,
                Culture = CultureInfo.CurrentCulture,
                UICulture = CultureInfo.CurrentUICulture,
            };

            // Serial loads run with Logger.Silent / Progress.Silent set by the (Silent) manager. Those
            // flags are global, so workers use non-silent managers and are muted per thread instead:
            // log lines from a worker while it loads a file are dropped, and Progress is reported
            // only from this thread.
            var previousLogger = Logger.Default;
            var previousFileLogger = Logger.File;
            var previousProgressSilent = Progress.Silent;
            Logger.Default = new WorkerFilterLogger(previousLogger);
            if (previousFileLogger != null)
            {
                Logger.File = new WorkerFilterLogger(previousFileLogger);
            }
            Progress.Silent = true;

            var workers = new Thread[threads];
            try
            {
                for (int t = 0; t < threads; t++)
                {
                    workers[t] = new Thread(() => RunMapWorker(run))
                    {
                        IsBackground = true,
                        Name = $"AssetMap worker {t + 1}",
                    };
                    workers[t].Start();
                }

                var lastProgress = 0;
                for (int i = 0; i < fileList.Length; i++)
                {
                    MapFileResult result;
                    lock (run.Gate)
                    {
                        while ((result = run.Results[i]) == null)
                        {
                            Monitor.Wait(run.Gate);
                        }
                        run.Results[i] = null;
                    }
                    run.Window.Release();

                    // A failure aborts the build at the same file as the serial loop would.
                    result.Error?.Throw();

                    if (result.Processed)
                    {
                        consume(result.Entries);
                    }

                    var msg = result.Processed
                        ? $"Processed {Path.GetFileName(fileList[i])}"
                        : $"Removed {Path.GetFileName(fileList[i])}, no assets found";
                    Logger.Info($"[{i + 1}/{fileList.Length}] {msg}");

                    var value = (int)((i + 1) * 100f / fileList.Length);
                    if (!previousProgressSilent && value > lastProgress)
                    {
                        lastProgress = value;
                        Progress.Default.Report(value);
                    }

                    if ((i + 1) % 32 == 0)
                    {
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
                    }
                }
            }
            finally
            {
                run.Abort.Cancel();
                foreach (var worker in workers)
                {
                    worker?.Join();
                }
                Logger.Default = previousLogger;
                if (previousFileLogger != null)
                {
                    Logger.File = previousFileLogger;
                }
                Progress.Silent = previousProgressSilent;
                run.Abort.Dispose();
                run.Window.Dispose();
            }
        }

        private static int ResolveMapThreads(Game game, int fileCount)
        {
            var requested = MapThreads;
            var variable = Environment.GetEnvironmentVariable(MapThreadsVariable);
            if (!string.IsNullOrWhiteSpace(variable) && int.TryParse(variable.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromVariable))
            {
                requested = fromVariable;
            }

            if (requested == 1 || fileCount <= 1)
            {
                return 1;
            }

            // Only the BH3 / SR loading paths were audited for thread safety. Other games use static
            // crypto state (UnityCN, VFS, ...) or carry state between files (AFK Journey's Unity
            // version), so they keep the serial build.
            if (game == null || !(game.Type.IsBH3Group() || game.Type.IsBH3PrePre() || game.Type.IsSRGroup()))
            {
                if (requested > 1)
                {
                    Logger.Info($"Parallel AssetMap build is only enabled for BH3 / SR, building {game?.Name} serially.");
                }
                return 1;
            }

            if (requested > 1)
            {
                return Math.Min(requested, MaxMapThreads);
            }

            var threads = Environment.ProcessorCount;
            var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (memory > 0)
            {
                threads = (int)Math.Min(threads, Math.Max(1, memory / MapWorkerMemoryBudget));
            }
            return Math.Clamp(threads, 1, MaxMapThreads);
        }

        private static void RunMapWorker(ParallelMapRun run)
        {
            Thread.CurrentThread.CurrentCulture = run.Culture;
            Thread.CurrentThread.CurrentUICulture = run.UICulture;

            // Same settings as the shared manager, except Silent: it would flip the global Logger /
            // Progress flags under the other threads (see WorkerFilterLogger).
            var manager = new AssetsManager
            {
                Game = run.Game,
                SpecifyUnityVersion = run.UnityVersion,
                Silent = false,
                SkipProcess = true,
                ResolveDependencies = false,
            };
            workerAssetsManager = manager;
            try
            {
                while (true)
                {
                    try
                    {
                        run.Window.Wait(run.Abort.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    var i = Interlocked.Increment(ref run.NextIndex);
                    if (i >= run.Files.Length)
                    {
                        return;
                    }

                    var result = new MapFileResult();
                    try
                    {
                        var entries = new List<AssetEntry>();
                        result.Processed = LoadAndCollect(manager, run.Files[i], file => run.Collect(file, entries));
                        result.Entries = entries;
                    }
                    catch (Exception e)
                    {
                        result.Error = ExceptionDispatchInfo.Capture(e);
                    }

                    lock (run.Gate)
                    {
                        run.Results[i] = result;
                        Monitor.PulseAll(run.Gate);
                    }

                    if (result.Error != null)
                    {
                        return;
                    }
                }
            }
            finally
            {
                workerAssetsManager = null;
                StringCache.Clear();
            }
        }

        /// <summary>
        /// Per-file body of ForEachLoadedBundle (AssetsHelper.cs) for one worker's manager. Keep it in
        /// step with upstream changes to that method. Returns whether the file had assets.
        /// </summary>
        private static bool LoadAndCollect(AssetsManager manager, string file, Action<string> process)
        {
            var processedViaCallback = false;

            manager.AfterBundleLoaded = () =>
            {
                if (manager.assetsFileList.Count == 0
                    && manager.ResourceFileCount == 0)
                {
                    return;
                }
                processedViaCallback = true;
                if (manager.assetsFileList.Count > 0)
                {
                    process(file);
                }
                manager.ClearLoadedAssets();
                StringCache.Clear();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
            };

            // The serial build loads with Logger.Silent set (this includes the callback above).
            WorkerFilterLogger.Quiet = true;
            try
            {
                manager.LoadFiles(new[] { file }, mergeSplitAssets: false);
            }
            finally
            {
                WorkerFilterLogger.Quiet = false;
                manager.AfterBundleLoaded = null;
            }

            // Non-bundle assets files never trip AfterBundleLoaded: process once here.
            if (!processedViaCallback && manager.assetsFileList.Count > 0)
            {
                process(file);
                processedViaCallback = true;
            }

            manager.Clear();
            StringCache.Clear();
            return processedViaCallback;
        }

        private sealed class ParallelMapRun
        {
            public string[] Files;
            public MapFileResult[] Results;
            public readonly object Gate = new object();
            public SemaphoreSlim Window;
            public CancellationTokenSource Abort;
            public int NextIndex = -1;
            public Action<string, List<AssetEntry>> Collect;
            public Game Game;
            public string UnityVersion;
            public CultureInfo Culture;
            public CultureInfo UICulture;
        }

        private sealed class MapFileResult
        {
            public bool Processed;
            public List<AssetEntry> Entries;
            public ExceptionDispatchInfo Error;
        }

        /// <summary>Drops log lines from a thread while its <see cref="Quiet"/> flag is set.</summary>
        private sealed class WorkerFilterLogger : ILogger
        {
            [ThreadStatic] public static bool Quiet;

            private readonly ILogger inner;

            public WorkerFilterLogger(ILogger inner)
            {
                this.inner = inner;
            }

            public void Log(LoggerEvent loggerEvent, string message)
            {
                if (!Quiet)
                {
                    inner.Log(loggerEvent, message);
                }
            }
        }
    }
}
