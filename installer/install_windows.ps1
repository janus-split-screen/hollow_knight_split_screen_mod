# Installs the Split Screen mod on Windows: finds the game, puts BepInEx and the newest version of the mod in.
# Run it again to update. What differs per game is in game.conf. Keep it working with Windows PowerShell 5.1.
param(
    [string]$GameDir,   # the game's folder, if it isn't found by itself
    [switch]$Uninstall, # take the mod out again
    [string]$From,      # install this SplitScreen.dll instead of downloading the newest one
    [switch]$Yes        # don't ask anything
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # the progress bar makes downloads many times slower
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch {}

$conf = @{}
Get-Content -LiteralPath (Join-Path $PSScriptRoot 'game.conf') | ForEach-Object { if ($_ -match '^(\w+)=(.*)$') { $conf[$matches[1]] = $matches[2].Trim() } }
$name = $conf.NAME

$bepinex = '5.4.23.6'
$bepinexUrl = if ($env:BEPINEX_URL) { $env:BEPINEX_URL } else { "https://github.com/BepInEx/BepInEx/releases/download/v$bepinex" }
$bepinexSha = '6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755'
$modUrl = if ($env:MOD_URL) { $env:MOD_URL } else { "https://github.com/$($conf.REPO)/releases/latest/download/SplitScreen.dll" }
$mark = 'BepInEx\.installed-by-splitscreen'

function Fail($text) { Write-Host ""; Write-Host $text -ForegroundColor Red; exit 1 }

function Test-Game($dir) { $dir -and (Test-Path -LiteralPath (Join-Path $dir $conf.EXE_WIN) -PathType Leaf) }

function Get-SteamRoots {
    foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam') {
        try {
            $p = Get-ItemProperty -Path $key -ErrorAction Stop
            foreach ($v in $p.SteamPath, $p.InstallPath) { if ($v) { $v -replace '/', '\' } }
        } catch {}
    }
    if (${env:ProgramFiles(x86)}) { Join-Path ${env:ProgramFiles(x86)} 'Steam' }
}

function Find-Games {
    $found = @()
    foreach ($root in Get-SteamRoots) {
        if (-not (Test-Path -LiteralPath (Join-Path $root 'steamapps'))) { continue }
        $libs = @($root)
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in Select-String -LiteralPath $vdf -Pattern '^\s*"path"\s*"(.*)"\s*$') { $libs += $m.Matches[0].Groups[1].Value -replace '\\\\', '\' }
        }
        foreach ($lib in $libs) {
            $manifest = Join-Path $lib "steamapps\appmanifest_$($conf.APPID).acf"
            if (-not (Test-Path -LiteralPath $manifest)) { continue }
            $folder = $conf.FOLDER
            $m = Select-String -LiteralPath $manifest -Pattern '^\s*"installdir"\s*"(.*)"\s*$' | Select-Object -First 1
            if ($m) { $folder = $m.Matches[0].Groups[1].Value }
            $found += Join-Path $lib "steamapps\common\$folder"
        }
    }
    # GOG
    foreach ($key in 'HKLM:\SOFTWARE\WOW6432Node\GOG.com\Games', 'HKLM:\SOFTWARE\GOG.com\Games') {
        try {
            foreach ($k in Get-ChildItem -Path $key -ErrorAction Stop) {
                $g = Get-ItemProperty -Path $k.PSPath
                if ($g.gameName -eq $conf.FOLDER -or $g.gameName -eq $name) { $found += $g.path }
            }
        } catch {}
    }
    $found | Where-Object { Test-Game $_ } | ForEach-Object { (Get-Item -LiteralPath $_).FullName } | Sort-Object -Unique
}

# The newest release; if that can't be had, the copy that came with this installer.
function Get-Mod($to) {
    if ($From) { Copy-Item -LiteralPath $From -Destination $to; return }
    Write-Host 'Looking for the newest version of the mod...'
    try {
        Invoke-WebRequest -Uri $modUrl -OutFile $to -UseBasicParsing
        Write-Host 'Downloaded it.'; return
    } catch {}
    # While the repository is private, only GitHub's own tool can get at it, for those who have access.
    if (Get-Command gh -ErrorAction SilentlyContinue) {
        $ErrorActionPreference = 'Continue'
        & gh release download -R $conf.REPO -p SplitScreen.dll -O $to --clobber 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $to)) { Write-Host 'Downloaded it (with your GitHub login).'; return }
        $ErrorActionPreference = 'Stop'
    }
    $bundled = Join-Path $PSScriptRoot 'SplitScreen.dll'
    if (Test-Path -LiteralPath $bundled) {
        Copy-Item -LiteralPath $bundled -Destination $to
        Write-Host "It can't be downloaded right now. Using the version that came with this installer."; return
    }
    Fail "The mod can't be downloaded. Check the internet connection."
}

function Install-BepInEx($dir, $tmp) {
    foreach ($six in 'BepInEx\core\BepInEx.Unity.Mono.dll', 'BepInEx\core\BepInEx.Core.dll') {
        if (Test-Path -LiteralPath (Join-Path $dir $six)) { Fail "BepInEx 6 is installed in $dir. This mod needs BepInEx 5: remove BepInEx 6 first." }
    }
    if ((Test-Path -LiteralPath (Join-Path $dir 'BepInEx\core\BepInEx.dll')) -and (Test-Path -LiteralPath (Join-Path $dir 'winhttp.dll'))) { Write-Host 'BepInEx is there already.'; return }
    Write-Host "Downloading BepInEx $bepinex (the mod loader)..."
    $zip = Join-Path $tmp 'bepinex.zip'
    if (-not (Test-Path -LiteralPath $zip)) {
        try { Invoke-WebRequest -Uri "$bepinexUrl/BepInEx_win_x64_$bepinex.zip" -OutFile $zip -UseBasicParsing }
        catch { Fail "BepInEx can't be downloaded. Check the internet connection." }
    }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $bepinexSha) { Fail 'The BepInEx download is damaged (wrong checksum). Run the installer again.' }
    # Only what was not there before is ours to remove later.
    $ours = -not (Test-Path -LiteralPath (Join-Path $dir 'BepInEx'))
    $unpacked = Join-Path $tmp 'bepinex'
    if (-not (Test-Path -LiteralPath $unpacked)) { Expand-Archive -LiteralPath $zip -DestinationPath $unpacked }
    Get-ChildItem -LiteralPath $unpacked -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $dir -Recurse -Force }
    if ($ours) { Set-Content -LiteralPath (Join-Path $dir $mark) -Value '' }
}

# Unity 6 removes the loader's object when the first scene comes, unless it is hidden.
function Set-BepInExConfig($dir) {
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\config') | Out-Null
    $cfg = Join-Path $dir 'BepInEx\config\BepInEx.cfg'
    if (-not (Test-Path -LiteralPath $cfg)) { Set-Content -LiteralPath $cfg -Value "[Chainloader]`r`n`r`nHideManagerGameObject = true"; return }
    $text = Get-Content -LiteralPath $cfg -Raw
    if ($text -match '(?m)^HideManagerGameObject') { $text = $text -replace '(?m)^HideManagerGameObject\s*=[^\r\n]*', 'HideManagerGameObject = true' }
    else { $text += "`r`n[Chainloader]`r`n`r`nHideManagerGameObject = true`r`n" }
    Set-Content -LiteralPath $cfg -Value $text -NoNewline
}

function Backup-Saves {
    if (-not $env:USERPROFILE) { return }
    $saves = Join-Path $env:USERPROFILE "AppData\LocalLow\Team Cherry\$($conf.SAVES)"
    $backup = "$saves-before-split-screen"
    if ((Test-Path -LiteralPath $saves) -and -not (Test-Path -LiteralPath $backup)) {
        Copy-Item -LiteralPath $saves -Destination $backup -Recurse
        Write-Host "Your saves are backed up in: $backup"
    }
}

Write-Host "Split Screen for $name"
if ($GameDir) {
    if (-not (Test-Game $GameDir)) { Fail "$name is not in $GameDir" }
    $games = @((Get-Item -LiteralPath $GameDir).FullName)
} else {
    $games = @(Find-Games)
    if (-not $games -and -not $Yes) {
        Write-Host "$name wasn't found. Drag the game's folder into this window (in Steam: Manage, Browse local files) and press Enter:"
        $typed = "$(Read-Host)".Trim().Trim('"')
        if (Test-Game $typed) { $games = @($typed) }
    }
    if (-not $games) { Fail "$name wasn't found. Run again with -GameDir followed by the game's folder." }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("splitscreen-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    if (-not $Uninstall) { $mod = Join-Path $tmp 'SplitScreen.dll'; Get-Mod $mod }
    foreach ($dir in $games) {
        Write-Host ""; Write-Host "== $dir"
        $plugin = Join-Path $dir 'BepInEx\plugins\SplitScreen.dll'
        if ($Uninstall) {
            try { if (Test-Path -LiteralPath $plugin) { Remove-Item -LiteralPath $plugin -Force } }
            catch { Fail "Can't remove the mod. Is the game still running?" }
            $others = Get-ChildItem -LiteralPath (Join-Path $dir 'BepInEx\plugins') -Filter *.dll -Recurse -ErrorAction SilentlyContinue
            if ((Test-Path -LiteralPath (Join-Path $dir $mark)) -and -not $others) {
                foreach ($f in 'BepInEx', 'winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt') {
                    $p = Join-Path $dir $f
                    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
                }
                Write-Host 'Removed the mod and BepInEx.'
            } else { Write-Host 'Removed the mod. BepInEx stays: it was there before, or other mods use it.' }
            continue
        }
        try {
            Backup-Saves
            Install-BepInEx $dir $tmp
            Set-BepInExConfig $dir
            New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\plugins') | Out-Null
            Copy-Item -LiteralPath $mod -Destination $plugin -Force
        } catch { Fail "Can't write to $dir. Close the game and try again; if it is under Program Files, right click install_windows.bat and Run as administrator.`n$($_.Exception.Message)" }
        Write-Host 'The mod is installed.'
    }
} finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host ""
if ($Uninstall) { Write-Host 'Done.' }
else { Write-Host 'Done. Start the game as usual; another player presses Start on their controller to join.' -ForegroundColor Green }
exit 0
