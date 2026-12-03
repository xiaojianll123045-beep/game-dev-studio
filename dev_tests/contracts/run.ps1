param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'contracts-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ContractSmoke.cs.txt') -Destination (Join-Path $fixture 'ContractSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ContractSmoke.tscn.txt') -Destination (Join-Path $fixture 'ContractSmoke.tscn')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match 'config/use_custom_user_dir=true') { throw 'Could not isolate the test profile' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'),$config)
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'),[string[]]$project)
Write-Host "Contract fixture $fixture"
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Contract fixture build failed' }
$engine = (Get-Command $Godot -CommandType Application).Source
& $engine --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $fixture" }
$log = Join-Path $fixture 'contracts.log'
& $engine --headless --path $fixture --fixed-fps 60 --quit-after 1500 res://ContractSmoke.tscn *> $log
Get-Content -LiteralPath $log | Select-String 'CONTRACT (CASE|PASS|FAIL)'
if ($LASTEXITCODE -or !(Select-String -LiteralPath $log -Pattern '^CONTRACT PASS' -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Contract regression failed in $log" }
