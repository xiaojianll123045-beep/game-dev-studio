param([string]$SourceRoot=$PSScriptRoot,[string]$ContentRoot,[string]$GodotPath,[string]$Scratch)
 $ErrorActionPreference = "Stop"
if (!$ContentRoot -or !$GodotPath -or !$Scratch) {throw "Specify ContentRoot, GodotPath and Scratch"}
function Invoke-PackageTool([string]$tool,[string[]]$parameters) {
    & $tool @parameters
    if ($LASTEXITCODE -ne 0) {throw "$tool failed: $LASTEXITCODE"}
}
$data = Join-Path $ContentRoot 'data'
. (Join-Path $PSScriptRoot 'packaging/base-data.ps1')
$stage = Join-Path $Scratch 'loose-runtime'
if (Test-Path (Join-Path $data 'project.binary')) { throw 'Use a new output directory' }
New-Item -Type Directory -Path $stage | Out-Null
New-Item -Type Directory -Force -Path $data | Out-Null
$zip = Join-Path $stage 'resources.zip'
Invoke-PackageTool $GodotPath @('--headless','--path',$SourceRoot,'--export-release','Windows Desktop',(Join-Path $stage 'GameTycoon.exe'))
Invoke-PackageTool $GodotPath @('--headless','--path',$SourceRoot,'--export-pack','Windows Desktop',$zip)
Invoke-PackageTool tar.exe @('-xf',$zip,'-C',$data,'--exclude=*.import','--exclude=*.remap','--exclude=*.gdc','--exclude=.godot/imported/*','--exclude=.godot/exported/*','--exclude=*.translation')
function Copy-PackageSubset($src,$dest,[string[]]$patterns) {
    $options = @('/E','/XJ','/R:1','/W:1','/NFL','/NDL','/NJH')
    $before = (Get-ChildItem -LiteralPath $src -Recurse -File).Count
    & robocopy.exe $src $dest @patterns @options /L
    if ($LASTEXITCODE -ge 8) {throw "Preview failed: $src"}
    & robocopy.exe $src $dest @patterns @options
    if ($LASTEXITCODE -ge 8 -or (Get-ChildItem -LiteralPath $src -Recurse -File).Count -ne $before) {throw "Copy failed: $src"}
}
Copy-PackageSubset (Join-Path $SourceRoot 'assets') (Join-Path $data 'assets') @('*.png','*.svg','*.ico','*.ttf','*.mp3','*.wav','*.md','*.txt','*.tres','*.gdshader','*.json')
Copy-BaseGameData $SourceRoot $ContentRoot
Copy-PackageSubset (Join-Path $SourceRoot 'minigames') (Join-Path $data 'minigames') @('*.gd','*.wav')
Copy-PackageSubset (Join-Path $SourceRoot 'scenes') (Join-Path $data 'scenes') @('menu.tscn','main.tscn','steam_ownership.tscn')
$runtime='data_GameTycoon_windows_x86_64'
Copy-PackageSubset (Join-Path $stage $runtime) (Join-Path $data $runtime) @('*')
Copy-Item -LiteralPath (Join-Path $stage 'GameTycoon.exe'),(Join-Path $SourceRoot 'SteamLibs/steam_api64.dll') -Destination $data
Copy-Item -LiteralPath (Join-Path $SourceRoot 'steam_appid.txt') -Destination $data
Copy-Item -LiteralPath (Join-Path $SourceRoot 'packaging/launcher.c') -Destination $stage
Push-Location -LiteralPath $stage
try { Invoke-PackageTool gcc.exe @('-municode','-mwindows','-Os','-s','-o','launcher.exe','launcher.c') } finally { Pop-Location }
Copy-Item -LiteralPath (Join-Path $stage 'launcher.exe') -Destination (Join-Path $ContentRoot 'GameTycoon.exe')
if (Get-ChildItem -LiteralPath $ContentRoot -Recurse -Force -File -Filter '*.pck' -ErrorAction Stop) { throw 'Unexpected pack' }
if (Test-Path (Join-Path $ContentRoot 'steam_appid.txt')) { throw 'AppID must stay under data' }
if ([IO.File]::ReadAllText((Join-Path $data 'steam_appid.txt')).Trim() -cne '4960250') { throw 'Invalid Steam AppID' }
if (!(Test-Path (Join-Path $data 'project.binary'))) { throw 'No project metadata' }
$global:LASTEXITCODE=0
