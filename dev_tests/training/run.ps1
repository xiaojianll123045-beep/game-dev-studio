param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
# Same scratch project, assets and managed-only Steam dependency as the UI isolation runner.
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'training-' + [guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs')
Write-Host "Training fixture $fixture"
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'),(Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $fixture 'SteamLibs')
foreach ($ext in 'cs','tscn') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "TrainingSmoke.$ext.txt") -Destination (Join-Path $fixture "TrainingSmoke.$ext")
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'Failed to isolate user data' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
& $dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
$engine = (Get-Command $Godot -CommandType Application).Source
function Run-Godot($name, $options) {
    $log = Join-Path $fixture "$name.log"
    $stderr = Join-Path $fixture "$name.err"
    $p = Start-Process -FilePath $engine -WindowStyle Hidden -Wait -PassThru -ArgumentList "--headless --single-window --path `"$fixture`" --log-file `"$log`" $options" -RedirectStandardOutput (Join-Path $fixture "$name.out") -RedirectStandardError $stderr
    (Select-String -LiteralPath $log -Pattern '^TRAINING ').Line | ForEach-Object { if ($_) { Write-Host $_ } }
    if ($p.ExitCode -or (Select-String -LiteralPath $log,$stderr -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException' -Quiet)) { return $false }
    return ($name -eq 'import' -or (Select-String -LiteralPath $log -Pattern "^TRAINING PASS $name$" -Quiet))
}
if (!(Run-Godot 'import' '--import')) { throw "Import failed in $fixture" }
$failed = @()
foreach ($case in 'member','captain','unassigned','team') {
    if (!(Run-Godot $case "--fixed-fps 60 --quit-after 1200 res://TrainingSmoke.tscn -- $case")) { $failed += $case }
}
if ($failed.Count) { throw "Training failed ($($failed -join ', ')). Logs in $fixture" }
Write-Host "All four training cases passed. Logs in $fixture"
