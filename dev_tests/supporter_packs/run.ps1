param([switch]$WithPhotos)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'supporter-test-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$runtime = Join-Path $fixture 'runtime'
$null = New-Item -ItemType Directory -Path $fixture,$runtime,(Join-Path $fixture 'SteamLibs'),(Join-Path $runtime 'DLC')
Write-Host "Test directory $fixture"
# Use the exported layout: loose DLCs beside the executable, outside res://DLC.
[IO.File]::WriteAllText((Join-Path $runtime '.gdignore'),'')
$engine = (Get-Command Godot_v4.7-stable_mono_win64_console.exe).Source
$engineDir = Split-Path $engine -Parent
Copy-Item -LiteralPath $engine,($engine.Replace('_console.exe','.exe')),(Join-Path $engineDir 'GodotSharp') -Destination $runtime -Recurse
foreach ($name in 'supporter_wardrobe','supporter_launch_night') { Copy-Item -LiteralPath (Join-Path $root "DLC/$name") -Destination (Join-Path $runtime 'DLC') -Recurse }
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') { Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse }
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SupporterSmoke.cs.txt') -Destination (Join-Path $fixture 'SupporterSmoke.cs')
$config=[IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="'+$id+'"')
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'),$config.Replace('[autoload]',"[autoload]`nPackTest=`"*res://SupporterSmoke.cs`""))
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'),[string[]]([IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }))
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture build failed' }
foreach ($case in 'import','play') {
    $options = if ($case -eq 'import') { '--headless --import' } elseif ($WithPhotos) { '--windowed --rendering-method gl_compatibility --audio-driver Dummy --fixed-fps 60 --quit-after 1500' } else { '--headless --fixed-fps 60 --quit-after 1500' }
    $log=Join-Path $fixture "$case.log"
    $proc=Start-Process -FilePath (Join-Path $runtime (Split-Path $engine -Leaf)) -WindowStyle Hidden -Wait -PassThru -ArgumentList "--path `"$fixture`" --log-file `"$log`" $options" -RedirectStandardOutput (Join-Path $fixture "$case.out") -RedirectStandardError (Join-Path $fixture "$case.err")
    if ($proc.ExitCode -or (Select-String -LiteralPath $log -Quiet -Pattern '^ERROR:|^SCRIPT ERROR:') -or ($case -eq 'play' -and !(Select-String -LiteralPath $log -Quiet -SimpleMatch 'SUPPORTER PACK PASS'))) { Get-Content -LiteralPath $log -Tail 22; throw "Failed $case in $fixture" }
}
Write-Host 'SUPPORTER PACK PASS'
