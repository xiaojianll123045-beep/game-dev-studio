param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [switch]$AchievementMarket)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'game-sales-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs'),(Join-Path $fixture 'dev_tests') -Force
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -LiteralPath $PSScriptRoot -Destination (Join-Path $fixture 'dev_tests') -Recurse
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"'))) { throw 'Failed to isolate user data' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'),$config)
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'),[string[]](Get-Content (Join-Path $root 'GameTycoon.csproj') | Where-Object {$_ -notmatch 'steam_api64.dll'}))
$dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
if (!$dotnet) { $dotnet = Get-Item "$env:ProgramFiles/dotnet/dotnet.exe" }
& $dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
$engine = (Get-Command $Godot -CommandType Application).Source
& $engine --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $fixture" }
$checkArgs = if ($AchievementMarket) { @('--','--achievement-market') } else { @() }
$pass = if ($AchievementMarket) { '^MARKET WITNESS PASS' } else { '^SALES PASS' }
$log = Join-Path $fixture 'sales.log'
& $engine --headless --path $fixture --fixed-fps 60 --quit-after 1200 res://dev_tests/game_sales/GameSalesSmoke.tscn @checkArgs *> $log
Get-Content $log | Select-String 'SALES (CASE|PASS|FAIL)|^MARKET'
if ($LASTEXITCODE -or !(Select-String -LiteralPath $log -Pattern $pass -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Sales regression failed in $log" }
Write-Output $log
