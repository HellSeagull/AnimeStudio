<#
.SYNOPSIS
  Shows what upstream (Escartem/AnimeStudio) changed since the last merge, limited to the files
  that matter for this fork (BH3 / SR picture extraction). Read-only: never merges.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\upstream_check.ps1
  powershell -ExecutionPolicy Bypass -File tools\upstream_check.ps1 -FullDiff
#>
param(
    [string]$Remote = 'upstream',
    [string]$Branch = 'master',
    [int]$DiffLines = 200,     # lines of the watched-files diff to print (0 = none)
    [switch]$FullDiff          # print the whole watched-files diff
)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

# Keep in sync with the "Watched files" list in FORK.md.
$Watched = @(
    'AnimeStudio/GameManager.cs'            # game list, keys
    'AnimeStudio/Crypto/Mr0kUtils.cs'       # BH3 / SR bundle decryption
    'AnimeStudio/Crypto/CryptoHelper.cs'
    'AnimeStudio/Crypto/BlbUtils.cs'
    'AnimeStudio/BlbFile.cs'
    'AnimeStudio/BundleFile.cs'
    'AnimeStudio/FileReader.cs'
    'AnimeStudio/FileType.cs'
    'AnimeStudio/ImportHelper.cs'
    'AnimeStudio/AssetsManager.cs'
    'AnimeStudio/SerializedFile.cs'
    'AnimeStudio/ObjectReader.cs'
    'AnimeStudio/OodleHelper.cs'            # SR Oodle decompression
    'AnimeStudio/AssetsHelper.cs'           # AssetMap / CABMap
    'AnimeStudio/AssetMap.cs'
    'AnimeStudio/ILogger.cs'                # "[Info] ..." line format parsed by Honkai Studio
    'AnimeStudio/Classes/Texture.cs'
    'AnimeStudio/Classes/Texture2D.cs'
    'AnimeStudio/Classes/Sprite.cs'
    'AnimeStudio/Classes/SpriteAtlas.cs'
    'AnimeStudio/Extensions/Texture2DConverter.cs'
    'AnimeStudio/Extensions/Texture2DExtensions.cs'
    'AnimeStudio/Extensions/ImageExtensions.cs'
    'AnimeStudio.Utility/SpriteHelper.cs'
    'AnimeStudio.CLI'                        # whole CLI project
    'AnimeStudio.Libraries/AnimeStudio.Ooz.dll'
    'AnimeStudio/AnimeStudio.csproj'
    'AnimeStudio.Utility/AnimeStudio.Utility.csproj'
    'Directory.Build.props'
)

# Projects removed in this fork: upstream changes there only matter as merge conflicts.
$Removed = @('AnimeStudio.GUI', 'AnimeStudio.Patcher', 'AnimeStudio.ACL', 'AnimeStudio.FBXNative',
             'AnimeStudio.HLSLDecompiler', 'build.ps1')

if (-not (git remote | Where-Object { $_ -eq $Remote })) {
    throw "No '$Remote' remote. Add it with: git remote add $Remote https://github.com/Escartem/AnimeStudio.git"
}

Write-Host "Fetching $Remote..." -ForegroundColor Cyan
git fetch $Remote --quiet
if ($LASTEXITCODE -ne 0) { throw "git fetch $Remote failed" }

$ref = "$Remote/$Branch"
$base = (git merge-base HEAD $ref).Trim()
$count = [int](git rev-list --count "HEAD..$ref")

if ($count -eq 0) {
    Write-Host "Up to date: no upstream commits to merge." -ForegroundColor Green
    exit 0
}

Write-Host "`n$count upstream commit(s) not merged yet:" -ForegroundColor Yellow
git --no-pager log --no-merges --date=short --format='  %h %ad %<(14,trunc)%an %s' "HEAD..$ref"

Write-Host "`nWatched files changed upstream (since merge-base $($base.Substring(0,7))):" -ForegroundColor Yellow
$stat = git --no-pager diff --stat=160 $base $ref -- $Watched
if ($stat) { $stat | ForEach-Object { "  $_" } } else { Write-Host "  (none - the update should not affect BH3/SR picture export)" -ForegroundColor Green }

$touchedRemoved = git --no-pager diff --name-only $base $ref -- $Removed
if ($touchedRemoved) {
    Write-Host "`nRemoved-in-fork paths touched upstream (expect modify/delete conflicts, resolve with git rm):" -ForegroundColor Yellow
    $touchedRemoved | ForEach-Object { $_.Split('/')[0] } | Sort-Object -Unique | ForEach-Object { "  $_" }
}

$other = git --no-pager diff --name-only $base $ref -- ':/' ($Watched + $Removed | ForEach-Object { ":(exclude)$_" })
if ($other) {
    Write-Host "`nOther files changed upstream: $(@($other).Count) (git diff --stat $($base.Substring(0,7)) $ref to see them)" -ForegroundColor DarkGray
}

if ($stat -and ($FullDiff -or $DiffLines -gt 0)) {
    Write-Host "`nDiff of watched files:" -ForegroundColor Yellow
    $diff = git --no-pager diff $base $ref -- $Watched
    if ($FullDiff -or @($diff).Count -le $DiffLines) { $diff }
    else {
        $diff | Select-Object -First $DiffLines
        Write-Host "... ($(@($diff).Count - $DiffLines) more lines, use -FullDiff)" -ForegroundColor DarkGray
    }
}

Write-Host "`nTo merge: git merge $ref   (see FORK.md for conflict handling)" -ForegroundColor Cyan
