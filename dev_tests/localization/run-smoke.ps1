param([string] $Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$engine = (Get-Command $Godot -CommandType Application).Source
$id = 'localization-' + [Guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) $id)).FullName
Write-Host "Godot fixture and evidence: $fixture"
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
$steam = New-Item -ItemType Directory -Path (Join-Path $fixture 'SteamLibs')
foreach ($name in 'Steamworks.NET.dll','Steamworks.NET-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root "SteamLibs/$name") -Destination $steam.FullName
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', "config/name=`"$id`""
if (!$config.Contains("config/name=`"$id`"") -or $config -match '(?m)^config/use_custom_user_dir=true' -or !$config.Contains('[autoload]')) {
    throw 'Could not isolate profile or install UI driver'
}
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config.Replace('[autoload]', "[autoload]`nLocaleSmoke=`"*res://LocalizationSmoke.cs`""))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LocalizationSmoke.cs.txt') -Destination (Join-Path $fixture 'LocalizationSmoke.cs')
$project = (Get-Content -Encoding UTF8 -LiteralPath (Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture build failed' }
foreach ($step in 'import','smoke') {
    $log = Join-Path $fixture "$step.log"
    $stderr = Join-Path $fixture "$step-stderr.log"
    $flags = if ($step -eq 'import') { '--headless --import' } else { '--rendering-method gl_compatibility --audio-driver Dummy --locale zh_CN --fixed-fps 60 --quit-after 1800' }
    $proc = Start-Process -FilePath $engine -WindowStyle Hidden -Wait -PassThru -ArgumentList "$flags --path `"$fixture`" --log-file `"$log`"" -RedirectStandardOutput (Join-Path $fixture "$step-stdout.log") -RedirectStandardError $stderr
    if ($step -eq 'smoke') { Get-Content -Encoding UTF8 -LiteralPath $log | Where-Object { $_ -match '^L10N ' } }
    if ($proc.ExitCode -or (Select-String -LiteralPath $log,$stderr -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException' -Quiet)) { throw "$step failed. See $log and $stderr" }
}
if (!(Select-String -LiteralPath $log -Pattern '^L10N PASS$' -Quiet)) { throw "Smoke did not finish. See $log" }
