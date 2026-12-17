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

## Using the CLI

```
AnimeStudio.CLI.exe <input file or folder> <output folder> --game <BH3|SR> [options]
```

Export pictures (PNG is the default conversion, set by `convertType` in `AnimeStudio.CLI.dll.config`):

```
AnimeStudio.CLI.exe "<BH3 game folder>" out\bh3 --game BH3 --types Texture2D Sprite --group_assets ByContainer
AnimeStudio.CLI.exe "<StarRail game folder>" out\sr --game SR --types Texture2D Sprite --group_assets ByContainer
```

- `--types` accepts `Texture2D Sprite` or `Texture2D,Sprite`. `Type:Parse` / `Type:Export` / `Type:Both` sets
  the flags per type.
- `--names <regex...>` and `--containers <regex...>` filter by asset name / container path (case-insensitive),
  or give a text file with one regex per line.
- `--group_assets ByType|ByContainer|BySource|None` sets the output folder layout. `--silent` hides the log.
- The input can be a single bundle or a folder (searched recursively). Point it at the game's asset folder
  (the folder holding the asset bundles) rather than the whole install to save time.

Build an AssetMap (a list of every asset: name, container, type, PathID, source bundle) without exporting:

```
AnimeStudio.CLI.exe "<game folder>" out\maps --game SR --map_op AssetMap --map_type JSON --map_name sr_assets
AnimeStudio.CLI.exe "<game folder>" out\maps --game SR --map_op AssetMap --map_type XML --types Texture2D Sprite
```

`--map_type` is `XML`, `JSON` or `MessagePack` (`.map`); the file is written to the output folder. The type /
name / container filters also apply to the map. To export only the bundles that a map lists for a filter, load
it back (XML or MessagePack) with `--map_op Load,AssetMap --map_type XML --map_name out\maps\sr_assets.xml`.

Run `AnimeStudio.CLI.exe --help` for every option. Settings that have no flag (texture conversion, image format,
file logging) are in `AnimeStudio.CLI.dll.config` next to the exe.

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
runtime) and creates a GitHub Release with `AnimeStudio-CLI-<tag>-win-x64.zip` and its `.sha256`. Every other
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
