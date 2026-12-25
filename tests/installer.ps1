# Tests installer\install_windows.ps1 against a stand-in for Steam and the game. Downloads the real BepInEx. It points the
# Steam entry of the registry at a temporary folder while it runs, so it is meant for a test machine.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$t = Join-Path ([IO.Path]::GetTempPath()) "installer test $([Guid]::NewGuid().ToString('N'))"
$conf = @{}
Get-Content (Join-Path $repo 'installer\game.conf') | ForEach-Object { if ($_ -match '^(\w+)=(.*)$') { $conf[$matches[1]] = $matches[2].Trim() } }
$failed = $false
function Check($what, $ok) { if ($ok) { Write-Host "  ok    $what" } else { Write-Host "  FAIL  $what"; $script:failed = $true } }

$steam = Join-Path $t 'Steam'; $lib = Join-Path $t 'My Library'; $game = Join-Path $lib "steamapps\common\$($conf.FOLDER)"
New-Item -ItemType Directory -Force -Path (Join-Path $steam 'steamapps'), $game, (Join-Path $t 'pkg') | Out-Null
Set-Content (Join-Path $steam 'steamapps\libraryfolders.vdf') "`"libraryfolders`"`n{`n`t`"1`"`n`t{`n`t`t`"path`"`t`t`"$($lib -replace '\\', '\\')`"`n`t}`n}"
Set-Content (Join-Path $lib "steamapps\appmanifest_$($conf.APPID).acf") "`"AppState`"`n{`n`t`"installdir`"`t`t`"$($conf.FOLDER)`"`n}"
Set-Content (Join-Path $game $conf.EXE_WIN) ''
Copy-Item (Join-Path $repo 'installer\*') (Join-Path $t 'pkg')
Set-Content (Join-Path $t 'pkg\SplitScreen.dll') 'the mod'
New-Item -Path 'HKCU:\Software\Valve\Steam' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -Value $steam

# Nothing to download from, and no GitHub login: the copy of the mod beside the installer is used.
$env:MOD_URL = 'http://127.0.0.1:9/nothing'; $env:GH_TOKEN = ''; $env:GH_CONFIG_DIR = Join-Path $t 'no-gh'
$plugin = Join-Path $game 'BepInEx\plugins\SplitScreen.dll'
try {
    Write-Host '== Windows, through install_windows.bat'
    & cmd /c "`"$(Join-Path $t 'pkg\install_windows.bat')`" -Yes"
    Check 'exit code' ($LASTEXITCODE -eq 0)
    Check 'finds the game and installs' ((Test-Path $plugin) -and (Get-Content $plugin) -eq 'the mod')
    Check 'loader' ((Test-Path (Join-Path $game 'winhttp.dll')) -and (Test-Path (Join-Path $game 'BepInEx\core\BepInEx.dll')))
    Check 'hidden manager object' ((Get-Content (Join-Path $game 'BepInEx\config\BepInEx.cfg') -Raw) -match 'HideManagerGameObject = true')
    & cmd /c "`"$(Join-Path $t 'pkg\install_windows.bat')`" -Yes"
    Check 'a second run works' ($LASTEXITCODE -eq 0)
    & cmd /c "`"$(Join-Path $t 'pkg\install_windows.bat')`" -Uninstall -Yes"
    Check 'uninstall' (($LASTEXITCODE -eq 0) -and -not (Test-Path (Join-Path $game 'BepInEx')) -and -not (Test-Path (Join-Path $game 'winhttp.dll')) -and (Test-Path (Join-Path $game $conf.EXE_WIN)))
} finally { Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue }
if ($failed) { Write-Host 'Something failed.'; exit 1 }
Write-Host 'All passed.'
