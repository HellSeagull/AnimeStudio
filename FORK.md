# About this fork

This is a trimmed fork of [Escartem/AnimeStudio](https://github.com/Escartem/AnimeStudio) (itself built on
Razmoth's Studio and Perfare's AssetStudio). All credit for the extractor goes to them, see `README.md` and
`LICENSE` (MIT, the copyright notices must be kept).

It is a **command-line picture extractor** for **Honkai Impact 3rd** (`--game BH3`) and **Honkai: Star Rail**
(`--game SR`): `Texture2D` and `Sprite` exported as PNG, plus AssetMap (index) generation. Releases are a
self-contained Windows x64 zip (no .NET runtime needed), meant to be downloaded and called by other tools.
Music/audio is not a goal for now.

The core library is left as upstream has it (all games and their crypto stay), so upstream fixes merge cleanly.

## What was removed, and why

| Removed | Why |
|---|---|
| `AnimeStudio.GUI` | The viewer; the fork only ships the CLI. |
| `AnimeStudio.Patcher`, `build.ps1` | Only used to package the GUI + CLI into `dist/`. Replaced by `.github/workflows/build.yml` (`dotnet publish`). |
| `AnimeStudio.ACL`, `AnimeStudio.FBXNative`, `AnimeStudio.HLSLDecompiler` | C++ sources. Their DLLs are already shipped prebuilt in `AnimeStudio.Libraries/`, which the `.csproj` files copy; nothing that builds references the sources. |

Kept: `AnimeStudio` (core), `AnimeStudio.CLI`, `AnimeStudio.Utility` (texture / sprite conversion),
`AnimeStudio.FBXWrapper` and `AnimeStudio.PInvoke` (referenced by Utility), `AnimeStudio.Ooz` (source of the
Oodle DLL used by Star Rail) and `AnimeStudio.Libraries` (the prebuilt native DLLs).

Changes to shared files (keep them small):
- `AnimeStudio.slnx`: entries of removed projects dropped.
- `AnimeStudio.CLI/Program.cs`: `--types Texture2D,Sprite` is split on commas (before, `Enum.Parse` OR'ed the
  two values into `AnimatorOverrideController` and nothing was exported).
- `.github/workflows/build.yml`: replaced by the fork's CLI build.
- `README.md`: one note at the top pointing here.
- Multi-threaded AssetMap build. The work is in the fork-owned `AnimeStudio/AssetsHelper.Parallel.cs`; the
  shared files only get small hooks, each marked `// Fork:`:
  - `AnimeStudio/AssetsHelper.cs`: class made `partial`; its `assetsManager` is now a property that returns a
    per-thread worker manager when one is set; the two `ForEachLoadedBundle` calls of the AssetMap build go
    through `ForEachLoadedBundleCollect`; `BuildAssetMap` hashes only the entries kept by the filters, and
    only when the map format stores the hash (MessagePack / JSON, not XML).
  - `AnimeStudio/AssetMap.cs`: `StringCache` is per thread.
  - `AnimeStudio/Crypto/XORShift128.cs`: state is per thread (BH3 bundle header decryption).
  - `AnimeStudio/BundleFile.cs`: the temp file for bundles over 512 MB decompressed gets a unique name.
  - `AnimeStudio.CLI/App.config`, `Settings.cs`, `Program.cs`: the `mapThreads` setting.
  - `AnimeStudio.CLI/AnimeStudio.CLI.csproj`: `ServerGarbageCollection` on (server GC).

## Using the CLI

```
AnimeStudio.CLI.exe <input file or folder> <output folder> --game <BH3|SR> [options]
```

Export pictures (PNG is the default conversion, set by `convertType` in `AnimeStudio.CLI.dll.config`):

```
AnimeStudio.CLI.exe "<HI3 install>\BH3_Data\StreamingAssets\Asb\pc" out\bh3 --game BH3 --types Texture2D Sprite --group_assets ByContainer
AnimeStudio.CLI.exe "<HSR install>\StarRail_Data\StreamingAssets\Asb\Windows" out\sr --game SR --types Texture2D Sprite --group_assets ByContainer
```

Where the bundles are (the HoYoPlay launcher installs under `C:\Program Files\HoYoPlay\games\` by default, in
`Honkai Impact 3rd game` and `Star Rail Games`):

| Game | Folder (relative to the install) | Content |
|---|---|---|
| HI3 | `BH3_Data\StreamingAssets\Asb\pc` | 845 files, about 34 GB. The `.wmv` files are Unity bundles with a disguised extension. |
| HSR | `StarRail_Data\StreamingAssets\Asb\Windows` | about 9900 `.block` files, about 60 GB. |
| HSR | `StarRail_Data\Persistent\Asb\Windows` | Hotfix bundles, small (16 files, about 170 MB). Untested. |

Point the CLI at these folders, not at the whole install (the other `StreamingAssets` folders are audio / video).

- `--types` accepts `Texture2D Sprite` or `Texture2D,Sprite`. `Type:Parse` / `Type:Export` / `Type:Both` sets
  the flags per type.
- `--names <regex...>` and `--containers <regex...>` filter by asset name / container path (case-insensitive),
  or give a text file with one regex per line. Relative paths (filter files, `--map_name`) are resolved from the
  current folder, not from the exe's folder. A single value ending in `.txt` that does not exist is an error
  ("Filter file not found"), not a regex.
- `--group_assets ByType|ByContainer|BySource|None` sets the output folder layout. `--silent` hides the log.
- Speed: `types` in `AnimeStudio.CLI.dll.config` now parses only picture-related types (faster, less RAM); pass
  `--types` to enable others. PNGs are encoded with zlib level 3 (faster, slightly bigger files). For art that is
  not in a sprite atlas, `--types Texture2D` alone avoids decoding each picture twice (Sprite and Texture2D).
- The input can be a single bundle or a folder (searched recursively). Point it at the game's asset folder
  (the folder holding the asset bundles) rather than the whole install to save time.

Build an AssetMap (a list of every asset: name, container, type, PathID, source bundle) without exporting:

```
AnimeStudio.CLI.exe "<HSR install>\StarRail_Data\StreamingAssets\Asb\Windows" out\maps --game SR --map_op AssetMap --map_type JSON --map_name sr_assets
AnimeStudio.CLI.exe "<HSR install>\StarRail_Data\StreamingAssets\Asb\Windows" out\maps --game SR --map_op AssetMap --map_type XML --types Texture2D Sprite
```

`--map_type` is `XML`, `JSON` or `MessagePack` (`.map`); the file is written to the output folder. The type /
name / container filters also apply to the map. To export only the bundles that a map lists for a filter, load
it back (XML or MessagePack) with `--map_op Load,AssetMap --map_type XML --map_name out\maps\sr_assets.xml`.

Run `AnimeStudio.CLI.exe --help` for every option. Settings that have no flag (texture conversion, image format,
file logging) are in `AnimeStudio.CLI.dll.config` next to the exe.

### Recommended workflow

1. Build the map once per game version, as **XML or MessagePack** (a JSON map cannot be loaded back):
   ```
   AnimeStudio.CLI.exe "<bundle folder>" out\maps --game SR --map_op AssetMap --map_type XML --map_name sr_assets --types Texture2D Sprite
   ```
2. Export with the map loaded. Only the bundles that match the filter are opened:
   ```
   AnimeStudio.CLI.exe "<bundle folder>" out\sr --game SR --map_op Load,AssetMap --map_type XML --map_name out\maps\sr_assets.xml --types Texture2D Sprite --group_assets ByContainer --containers "avatardrawcard/130\d\.png"
   ```

Tested: a single SR file exports in about 1 s with a map, against 5 to 40 minutes when the CLI has to scan every
bundle without one. The comma form `Load,AssetMap` parses and works.

#### HI3: targeted picture export

The `filters/` folder ships in the release zip next to the exe, so the commands below work as written when run
from a terminal opened in the unzipped folder (the paths are relative to the current folder).

`filters/bh3_pictures.txt` is a `--containers` filter file (one case-insensitive regex per line). It keeps only
the pictures a character / equipment browser needs, all under `assets/asbres/spriteoutput/`: astra card figures
(`astracardfigures`), avatar (battlesuit) card figures = character cut-outs (`avatarcardfigures`), stigmata icons
(`stigmataicons`), weapon icons (`weaponicons`) and open-world quest boss icons (`openworld/questbossicon`).

```
AnimeStudio.CLI.exe "<HI3 install>\BH3_Data\StreamingAssets\Asb\pc" out\maps --game BH3 --map_op AssetMap --map_type MessagePack --map_name bh3_assets
AnimeStudio.CLI.exe "<HI3 install>\BH3_Data\StreamingAssets\Asb\pc" out\bh3 --game BH3 --types Texture2D Sprite --group_assets ByContainer --map_op Load,AssetMap --map_type MessagePack --map_name out\maps\bh3_assets.map --containers filters\bh3_pictures.txt
```

The first command writes `out\maps\bh3_assets.map` (once per game version). Measured on one test machine
(game version of December 2026): map build 46 s (41 MB `.map`); filtered export 28 s, 2,486 PNGs (6 astra,
391 avatar, 735 stigmata, 821 weapon, 533 quest boss icons), identical by name and size to the same folders of
a full export. The full export without the filter took 35 min and produced 115,527 PNGs (21.7 GB).

Naming notes for the tool that sorts the output (Honkai Creator, not this repo):

- Stigmata icons are `S<gen><letters>_<1|2|3>`: 1 / 2 / 3 = top / middle / bottom piece (some sets have a single
  piece). The letters count like A..Z then AA..ZZ, and after `S4ZZ` comes `S5AA`. The newest at the time of
  writing is `S4GW`. Sort by gen, then letter-part length, then letters.
- Weapon icons ending `_6` are PRI arms (the strongest version of a weapon).
- Avatar card figures are numeric ids, apparently `6` + 2-digit character + battlesuit digits, with optional
  `_NN_NN` variants. Character names are not in the pictures.

AssetMap builds use several cores for BH3 and SR: each worker thread loads whole bundles with its own
loader, and the entries are written in the same order as a single-threaded build, so the map is the same.
`mapThreads` in `AnimeStudio.CLI.dll.config` sets the thread count: `0` (default) = one per logical core,
at most one per GB of RAM and 32; `1` = single-threaded (the upstream code path, useful to compare or
debug); `N` = N threads. The `ANIMESTUDIO_MAP_THREADS` environment variable overrides it for one run, e.g.
`set ANIMESTUDIO_MAP_THREADS=1`. The log then shows `Building AssetMap on N threads`. Other games, and
`--map_op Both` / `CABMap`, stay single-threaded. RAM use grows with the thread count (one loaded bundle
per thread).

The CLI runs with server GC (`ServerGarbageCollection` in `AnimeStudio.CLI.csproj`), which lets the
worker threads collect in parallel. Set `DOTNET_gcServer=0` to turn it off for one run.

BH3 map build (`Asb\pc`, 845 bundles, XML, `--types Texture2D Sprite`, 24 logical cores, NVMe SSD):

| Build | Time | Peak RAM |
|---|---|---|
| Single-threaded | 154 s | 430 MB |
| 24 threads | 43 s | 770 MB |
| 24 threads + server GC | 33 s | 670 MB |

Map build times and sizes (picture-only, measured with JSON, both games run at the same time, before the
multi-threaded build):

| | BH3 | SR |
|---|---|---|
| Build time | 166 s | 332 s |
| Entries | 175,297 | 176,341 |
| File size | 72 MB | 80 MB |

Each picture appears twice in a map (a Texture2D and a Sprite entry with the same container).

#### HSR: targeted picture export

`filters/sr_pictures.txt` (also in the release zip) is the same kind of `--containers` filter file for Star Rail, all under
`assets/asbres/spriteoutput/`: character splash art (`avatardrawcard`, skins in `avatardrawcard/avatarskin/`),
light cones (`lightconemaxfigures`), relic icons (`relicfigures`, named `IconRelic_<set>_<piece>`), challenge
medals (`challengepeak/medallionicon`, one subfolder per medal, 4 files each) and story CGs (`pictalkcg`:
`common/` holds most, named by numeric id like `104366003_f.png`, plus `chapter2/` and `pic/`).

```
AnimeStudio.CLI.exe "<HSR install>\StarRail_Data\StreamingAssets\Asb\Windows" out\maps --game SR --map_op AssetMap --map_type XML --map_name sr_assets
AnimeStudio.CLI.exe "<HSR install>\StarRail_Data\StreamingAssets\Asb\Windows" out\sr --game SR --types Texture2D Sprite --group_assets ByContainer --map_op Load,AssetMap --map_type XML --map_name out\maps\sr_assets.xml --containers filters\sr_pictures.txt
```

Measured on one test machine (game version of December 2026): map build 1 min 24 s (about 9,900 bundles,
63 GB; 72 MB XML map); filtered export 3 min 10 s, 1,226 PNGs (2.1 GB): 699 story CGs (1.4 GB), 113 splash art (8 of them skins),
173 light cones, 197 relics, 44 medal files. The CGs alone add about 1 min 50 s, so drop or narrow that line (by id)
when they are not needed. Export time is dominated by opening the large bundles and loading the XML map, not by
writing PNGs; a MessagePack map may load faster (untested).

Other CG-like pictures are `storyreview` (story recap pictures, about 39) and event comic strips such as
`gridfight/season2/partnercomic`; animated cutscenes are videos, not in the Asb bundles, and out of scope.

`itemfigures` was tried and dropped: it holds furniture, chat bubbles, pets, outfit icons and smaller light
cone copies, not relics.

The map lists 114 folders under `spriteoutput/`. Other candidates: `avatarroundicon`, `avataricon` (character
icons), `monsterfigure`, `monstermiddleicon` (enemies), `avatardrawcardresult`, `avatarcutinfigures`.

### Character art containers

Container paths in the map are lowercase and sit under `assets/asbres/`. Filter with `--containers <regex>`.
Counts are map entries (Texture2D plus Sprite).

| Game | Container (under `spriteoutput/`) | Content | Entries |
|---|---|---|---|
| BH3 | `avatarcardfigures` | character cards | 782 |
| BH3 | `avatartachie` | standing art | 752 |
| BH3 | `dressfigures` | outfits | 718 |
| BH3 | `avataricon` | icons | 795 |
| BH3 | `stigmatafigures` | stigmata | 2210 |
| BH3 | `cgreplay`, `mainline_cg`, `honkaitcg` | CGs | 845 / 252 / 332 |
| SR | `avatardrawcard` | character splash art (skins in `avatardrawcard/avatarskin/`) | 448 |
| SR | `avatardrawcardresult` | warp result art | 222 |
| SR | `avatarcutinfigures` | cut-in art | 228 |
| SR | `avatarimgfront` | front images | 162 |
| SR | `avatarspecialactionfigures` | special action art | 232 |
| SR | `lightconemaxfigures` | light cones | 346 |
| SR | `itemfigures` | items | 3263 |
| SR | `drawcardpic` | warp pictures | 1786 |
| SR | `pictalkcg` | story CGs | 1398 |

BH3 also has event copies of cards and standing art under `event/immediately/` (including `_truecolor` variants).

Examples and sample filters:

| Game | Example container | Sample filter |
|---|---|---|
| BH3 | `assets/asbres/spriteoutput/avatarcardfigures/60506.png` | `--containers "avatarcardfigures/605\d\d"` |
| SR | `assets/asbres/spriteoutput/avatardrawcard/1308.png` | `--containers "avatardrawcard/130\d\.png"` |

Typical output: SR drawcards are about 2048x2048 PNGs (up to about 4.7 MB); `avatarcutinfigures` are 480 to 1560 px
wide. BH3 cards are about 500 to 960 px wide (300 to 600 KB each).

### Known issues

- `--silent` does not hide the `[Info] Nothing exported.` lines, so logs of a full scan get very long.
- An SR export **without** a map wrote all its files and then hung (no output, high RAM) and had to be killed.
  Always use a map for SR.

### Exit codes

`0` = success, non-zero = failure (usage/parse errors such as a missing or invalid `--game`, and runtime errors such
as an unhandled exception while loading or exporting). Common mistakes print one error line and exit non-zero:
input path not found, no bundles found in the input folder, no assets match the filters, no valid `--types`,
AssetMap not found or unreadable (for example `--map_type XML` on a `.map` file), filter file not found. A single
asset that fails to export is logged but does not change the exit code.

## Merging upstream

HoYoverse updates often break decryption; upstream usually fixes it quickly. To see what changed first:

```
powershell -ExecutionPolicy Bypass -File tools\upstream_check.ps1
```

It fetches `upstream`, lists the commits not merged yet and the diff of the watched files below. It never merges.
Then:

```
git remote add upstream https://github.com/Escartem/AnimeStudio.git   # once
git fetch upstream
git merge upstream/master
```

Conflicts to expect:
- **`// Fork:` lines** in `AssetsHelper.cs`, `AssetMap.cs`, `Crypto/XORShift128.cs`, `BundleFile.cs` (see
  "Changes to shared files"): take upstream's change and re-apply the small fork edit. Keep `[ThreadStatic]`
  on `XORShift128` and `StringCache`, or parallel map builds corrupt BH3 headers / the string cache.
- **`AnimeStudio/AssetsHelper.Parallel.cs`** is fork-owned and never conflicts, but `LoadAndCollect` there
  copies the per-file body of `ForEachLoadedBundle` in `AssetsHelper.cs`. When upstream changes that method,
  port the change to `LoadAndCollect`. If upstream adds static state to the BH3 / SR loading path (crypto,
  readers, `AssetsHelper`), make it per-thread or force `mapThreads` to `1` until it is.
- **modify/delete** in a removed project (`AnimeStudio.GUI/...`, `AnimeStudio.ACL/...`, `build.ps1`, ...):
  keep it deleted: `git rm -r --quiet AnimeStudio.GUI` (same for the others).
- **`AnimeStudio.slnx`**: keep our version, but add any **new** project upstream introduced if the CLI or core
  now references it.
- **`.github/workflows/build.yml`**: keep ours: `git checkout --ours .github/workflows/build.yml`.
- **`README.md`**: take upstream's text and keep the fork note at the top.
- If upstream adds a new project reference to `AnimeStudio.CLI`, `AnimeStudio` or `AnimeStudio.Utility` that
  points at a removed project, restore that project (`git checkout upstream/master -- <folder>`) rather than
  editing core code.

Then `git commit`, push, and check the CI build passes before tagging a release.

## Cutting a release

```
git tag v2026.12.17      # vYYYY.MM.DD (add .2, .3 for more than one per day)
git push origin master --tags
```

The workflow builds, checks the output (CLI, config, `CNKeys.json`, `AnimeStudio.Ooz.dll`, SkiaSharp, bundled
runtime), copies `FORK.md` and `filters/` next to the exe, and creates a GitHub Release with
`AnimeStudio-CLI-<tag>-win-x64.zip` and its `.sha256`. Every other
push uploads the same zip as a workflow artifact only.

Local build (needs the .NET 10 SDK):

```
dotnet publish AnimeStudio.CLI/AnimeStudio.CLI.csproj -c Release -f net10.0-windows -r win-x64 --self-contained true -o publish
```

## Watched files

Upstream changes to these matter for BH3 / SR picture export (same list as in `tools/upstream_check.ps1`):

- Game definitions and keys: `AnimeStudio/GameManager.cs`
- Crypto: `AnimeStudio/Crypto/Mr0kUtils.cs`, `CryptoHelper.cs`, `BlbUtils.cs`
- File / bundle readers: `AnimeStudio/BundleFile.cs`, `BlbFile.cs`, `FileReader.cs`, `FileType.cs`,
  `ImportHelper.cs`, `AssetsManager.cs`, `SerializedFile.cs`, `ObjectReader.cs`, `OodleHelper.cs`,
  `AnimeStudio.Libraries/AnimeStudio.Ooz.dll`
- AssetMap: `AnimeStudio/AssetsHelper.cs`, `AssetMap.cs`
- Pictures: `AnimeStudio/Classes/Texture.cs`, `Texture2D.cs`, `Sprite.cs`, `SpriteAtlas.cs`,
  `AnimeStudio/Extensions/Texture2DConverter.cs`, `Texture2DExtensions.cs`, `ImageExtensions.cs`,
  `AnimeStudio.Utility/SpriteHelper.cs`
- CLI: everything in `AnimeStudio.CLI/`
- Build: `AnimeStudio/AnimeStudio.csproj`, `AnimeStudio.Utility/AnimeStudio.Utility.csproj`, `Directory.Build.props`

## Python tools (names and library)

The Python scripts that name and sort the extracted pictures (HI3 tables decrypted from the data cache, SR
character names, the library builder) now live in Honkai Creator, under `animestudio/tools/`. Its `animestudio/`
package also pins the release, installs it and wraps the CLI.
