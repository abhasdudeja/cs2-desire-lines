# Tests, builds and publishes a new version of Desire Lines to Paradox Mods (docs/PUBLISHING.md).
#
#   .\release.ps1               update main from GitHub, test, build, ask, publish
#   .\release.ps1 -NoPublish    test and build what is on disk into the game's Mods folder, to try it in the game (any branch, no upload)
#   .\release.ps1 -SkipTests    leave the tests out
#
# Before a release: raise ModVersion and add a "# <version>" entry at the top of ChangeLog in src\CS2Od\Properties\PublishConfiguration.xml, and commit.
# During a release your other local mods are moved out of the game's Mods folder (to "Mods.release-backup" beside it) and always moved back at the end, also after a failure.
# If the window was closed half way, the next run moves them back. After a successful upload the local CS2Od build is deleted, so the game does not load it beside the
# subscribed mod; -KeepLocal keeps it.
# Any failed step stops the script before the upload. Nothing is uploaded until you type the version number.
param(
    [switch]$NoPublish,
    [switch]$SkipTests,
    [switch]$KeepLocal,
    [string]$PublisherPath = $env:CSII_MODPUBLISHERPATH
)
$ErrorActionPreference = "Stop"

function Write-Step($text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Assert-Native($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." } }

# Moves everything in the backup folder back into the Mods folder. Never overwrites: an item whose name is taken stays in the backup, with a warning.
function Restore-OtherMods {
    if (-not $backup -or -not (Test-Path -LiteralPath $backup)) { return }
    foreach ($item in @(Get-ChildItem -LiteralPath $backup -Force)) {
        try {
            if (Test-Path -LiteralPath (Join-Path $mods $item.Name)) { throw "the Mods folder already has an item with this name" }
            Move-Item -LiteralPath $item.FullName -Destination $mods -ErrorAction Stop
            Write-Host "Restored $($item.Name)"
        } catch {
            Write-Host "NOT RESTORED: $($item.Name) is still in $backup ($($_.Exception.Message)). Move it back by hand." -ForegroundColor Red
        }
    }
    if (-not (Get-ChildItem -LiteralPath $backup -Force)) { Remove-Item -LiteralPath $backup }
}

$mods = $null
$backup = $null
Push-Location $PSScriptRoot
try {
    Write-Step "Checks"
    foreach ($tool in "git", "npm", "dotnet") {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool was not found. Install it, then open a new terminal." }
    }
    if (-not $env:CSII_TOOLPATH -or -not $env:CSII_LOCALMODSPATH) { throw "The game's Modding Tools are not set up (CSII_TOOLPATH / CSII_LOCALMODSPATH). Check Options > Modding in the game, then open a new terminal." }
    if (Get-Process -Name "Cities2" -ErrorAction SilentlyContinue) { throw "Cities: Skylines II is running and locks the mod's files. Close it and run this again." }
    $mods = $env:CSII_LOCALMODSPATH.TrimEnd("\", "/")
    $backup = "$mods.release-backup"
    Restore-OtherMods # left over from a run that was cut off
    if (Test-Path -LiteralPath $backup) { throw "$backup still holds mods from an earlier run. Move them back by hand first." }
    if (-not $NoPublish) {
        if (-not $PublisherPath -or -not (Test-Path -LiteralPath $PublisherPath)) { throw "ModPublisher.exe was not found. Pass its full path: .\release.ps1 -PublisherPath ""...\ModPublisher.exe""" }
        $branch = git rev-parse --abbrev-ref HEAD
        Assert-Native "git"
        if ($branch -ne "main") { throw "You are on branch '$branch'. Releases are made from main: git switch main" }
        $dirty = git status --porcelain
        Assert-Native "git status"
        if ($dirty) { throw "There are uncommitted changes. Commit or undo them first:`n$($dirty -join "`n")" }
        git pull --ff-only
        Assert-Native "git pull"
        if ([int](git rev-list --count "origin/main..HEAD") -gt 0) { throw "main has commits that are not on GitHub yet. Run git push first." }
    }

    $listing = [xml](Get-Content -LiteralPath "src\CS2Od\Properties\PublishConfiguration.xml" -Raw -Encoding UTF8)
    $version = $listing.Publish.ModVersion.Value
    $log = "$($listing.Publish.ChangeLog)".Trim() -split "\r?\n"
    if (-not $NoPublish -and $log[0].Trim() -ne "# $version") { throw "ModVersion is $version but the newest ChangeLog entry is '$($log[0])'. Make them match in PublishConfiguration.xml." }
    Write-Host "Version $version"

    if (-not (Test-Path "ui\node_modules\esbuild")) {
        Write-Step "Install the panel's build tools"
        npm --prefix ui ci
        Assert-Native "npm ci"
    }

    if (-not $SkipTests) {
        Write-Step "Tests"
        python run_tests.py
        Assert-Native "The tests"
    }

    Write-Step "Build the panel"
    npm --prefix ui run build
    Assert-Native "The panel build"

    if (-not $NoPublish -and (Test-Path -LiteralPath $mods)) {
        $others = @(Get-ChildItem -LiteralPath $mods -Force | Where-Object { $_.Name -ne "CS2Od" })
        if ($others.Count) {
            Write-Step "Move your other local mods aside"
            New-Item -ItemType Directory -Path $backup | Out-Null
            foreach ($item in $others) {
                Move-Item -LiteralPath $item.FullName -Destination $backup
                Write-Host "Moved $($item.Name)"
            }
        }
    }

    Write-Step "Build the mod"
    $started = Get-Date
    dotnet build src/CS2Od -c Release --no-incremental
    Assert-Native "The mod build"

    Write-Step "Check the built files"
    $content = Join-Path $mods "CS2Od"
    $dll = Join-Path $content "CS2Od.dll"
    $mjs = Join-Path $content "CS2Od.mjs"
    foreach ($f in $dll, $mjs) { if (-not (Test-Path -LiteralPath $f)) { throw "$f is missing: the build did not deploy it." } }
    if ((Get-Item -LiteralPath $dll).LastWriteTime -lt $started.AddSeconds(-5)) { throw "$dll is older than this build: the new one was not deployed." }
    if ((Get-FileHash -LiteralPath $mjs).Hash -ne (Get-FileHash "ui\dist\CS2Od.mjs").Hash) { throw "$mjs is not the panel that was just built." }
    Get-ChildItem -LiteralPath $content | Format-Table Name, Length, LastWriteTime | Out-Host

    if ($NoPublish) {
        Write-Host "Built into $content. Nothing was published: start the game to try it." -ForegroundColor Green
        return
    }

    Write-Step "Publish"
    Write-Host "Mod $($listing.Publish.ModId.Value), version $version, change log:"
    for ($i = 1; $i -lt $log.Count -and $log[$i] -notmatch "^# "; $i++) { if ($log[$i].Trim()) { Write-Host "  $($log[$i])" } }
    Write-Host ""
    if ((Read-Host "This goes live to every subscriber. Type $version to publish, anything else to stop") -ne $version) {
        Write-Host "Stopped. Nothing was published." -ForegroundColor Yellow
        return
    }
    # the publisher resolves the image paths of the listing against the current directory
    Push-Location "src\CS2Od"
    try {
        $ErrorActionPreference = "Continue" # Windows PowerShell turns redirected error output into errors
        & $PublisherPath NewVersion "Properties\PublishConfiguration.xml" -c $content -v 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath "publish.log"
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = "Stop"
        Pop-Location
    }
    if ($code -ne 0) { throw "The publisher failed (exit code $code). Read src\CS2Od\publish.log and the mod's page before trying again: part of the upload may have gone through." }
    Write-Host "The publisher finished. Check that the mod's page on Paradox Mods shows $version." -ForegroundColor Green
    if (-not $KeepLocal) {
        try {
            Remove-Item -LiteralPath $content -Recurse -Force
            Write-Host "Deleted the local build $content. Subscribe to the mod in the game to use it."
        } catch {
            Write-Host "Published, but the local build could not be deleted: remove $content by hand." -ForegroundColor Yellow
        }
    }
} catch {
    Write-Host ""
    Write-Host "STOPPED: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
} finally {
    Restore-OtherMods
    Pop-Location
}
