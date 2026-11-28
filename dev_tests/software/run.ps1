param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [ValidateSet('smoke','zh','en')][string]$Mode = 'smoke')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'software-regression-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs'),(Join-Path $fixture 'dev_tests/software') -Force
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -Path (Join-Path $PSScriptRoot 'SoftwareSmoke.*') -Destination (Join-Path $fixture 'dev_tests/software')
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"'))) { throw 'Failed to isolate user data' }
if ($Mode -ne 'smoke') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SoftwareWindow.cs.txt') -Destination (Join-Path $fixture 'dev_tests/software/SoftwareWindow.cs')
    $scene = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'SoftwareSmoke.tscn')).Replace('SoftwareSmoke','SoftwareWindow')
    [IO.File]::WriteAllText((Join-Path $fixture 'dev_tests/software/SoftwareWindow.tscn'),$scene)
}
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'),$config)
$project = Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj') | Where-Object {$_ -notmatch 'steam_api64.dll'}
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'),[string[]]$project)
$dotnet = (Get-Command dotnet.exe -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
& $dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Fixture build failed in $fixture" }
$engine = (Get-Command $Godot -CommandType Application).Source
& $engine --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $fixture" }
$log = Join-Path $fixture 'software.log'
if ($Mode -eq 'smoke') {
    & $engine --headless --path $fixture --fixed-fps 60 --quit-after 1800 res://dev_tests/software/SoftwareSmoke.tscn *> $log
} else {
    & $engine --windowed --path $fixture --audio-driver Dummy --fixed-fps 60 --quit-after 3600 res://dev_tests/software/SoftwareWindow.tscn -- $Mode *> $log
}
if ($LASTEXITCODE -or !(Select-String -LiteralPath $log -Pattern '^SOFTWARE PASS' -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) {
    Get-Content $log -Tail 20
    throw "Software regression failed in $fixture"
}
(Select-String -LiteralPath $log -Pattern '^SOFTWARE PASS').Line
Write-Output $log
