param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'server-hosting-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ServerSmoke.cs.txt') -Destination (Join-Path $fixture 'ServerSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ServerSmoke.tscn.txt') -Destination (Join-Path $fixture 'ServerSmoke.tscn')
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
$null = New-Item -ItemType Directory -Path (Join-Path $fixture 'dev_tests/liveops') -Force
Copy-Item -Path (Join-Path $root 'dev_tests/liveops/DdosSmoke.*') -Destination (Join-Path $fixture 'dev_tests/liveops')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"'))) { throw 'Could not isolate user data' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'),$config)
$project = Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj') | Where-Object {$_ -notmatch 'steam_api64.dll'}
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'),[string[]]$project)
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
& $Godot --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $fixture" }
foreach ($lang in 'zh','en','ddos') {
    $log = Join-Path $fixture "$lang.log"
    $scene = if ($lang -eq 'ddos') { 'res://dev_tests/liveops/DdosSmoke.tscn' } else { 'res://ServerSmoke.tscn' }
    & $Godot --headless --path $fixture --max-fps 120 --quit-after 1500 $scene -- $lang *> $log
    if ($LASTEXITCODE -or !(Select-String -LiteralPath $log -Pattern '^(SERVER|DDOS) PASS' -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) {
        Get-Content -LiteralPath $log -Tail 35
        throw "Server smoke failed. See $log"
    }
    (Select-String -LiteralPath $log -Pattern '^SERVER (RELEASE|CONTROL|PASS)|^DDOS PASS|^EVENTS PASS').Line
}
