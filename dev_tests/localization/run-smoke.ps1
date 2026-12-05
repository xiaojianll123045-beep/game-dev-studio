param([string] $Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [switch] $Russian, [switch] $Routing, [switch] $Catalogs, [switch] $Browser)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$engine = (Get-Command $Godot -CommandType Application).Source
$id = 'localization-' + [Guid]::NewGuid().ToString('N')
$runRoot = (New-Item -ItemType Directory -Force -Path (Join-Path $root ".godot/localization-tests/$id")).FullName
$fixture = (New-Item -ItemType Directory -Path (Join-Path $runRoot 'project')).FullName
$profile = (New-Item -ItemType Directory -Path (Join-Path $runRoot 'profile')).FullName
$tempDir = (New-Item -ItemType Directory -Path (Join-Path $runRoot 'temp')).FullName
$env:TEMP = $env:TMP = $tempDir
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Write-Host "Godot fixture and evidence: $fixture"
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
# The original odd-sized PCM chunks lack their final RIFF alignment byte. Pad the fixture copies for Godot's importer.
foreach ($cue in 'impact.wav','clear.wav') {
    $path = Join-Path $fixture "minigames/audio/$cue"
    $bytes = [IO.File]::ReadAllBytes($path)
    if ($bytes.Length % 2 -and [BitConverter]::ToUInt32($bytes, 40) -eq $bytes.Length - 44) {
        $padded = [byte[]]::new($bytes.Length + 1)
        $bytes.CopyTo($padded, 0)
        [BitConverter]::GetBytes([uint32]($padded.Length - 8)).CopyTo($padded, 4)
        [IO.File]::WriteAllBytes($path, $padded)
    }
}
$dlc = New-Item -ItemType Directory -Path (Join-Path $fixture 'DLC')
Copy-Item -LiteralPath (Join-Path $root 'DLC/serene_music') -Destination $dlc.FullName -Recurse
# The installed pack reads MP3 bytes directly through ModBridge.load_mp3.
[IO.File]::WriteAllText((Join-Path $dlc.FullName 'serene_music/assets/.gdignore'), '')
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
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'RoutingSmoke.cs.txt') -Destination (Join-Path $fixture 'RoutingSmoke.cs')
$project = (Get-Content -Encoding UTF8 -LiteralPath (Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture build failed' }
$env:APPDATA = $env:LOCALAPPDATA = $profile
# The all-catalog run renders every registered language plus two resized windows.
$frameBudget = if ($Catalogs) { 3200 } else { 1800 }
foreach ($step in 'import','smoke') {
    $log = Join-Path $fixture "$step.log"
    $stderr = Join-Path $fixture "$step-stderr.log"
    $flags = if ($step -eq 'import') { '--headless --import' } else { "--rendering-method gl_compatibility --audio-driver Dummy --locale zh_CN --fixed-fps 60 --quit-after $frameBudget" }
    $userArgs = if ($step -eq 'smoke' -and $Routing) { ' -- --routing' } elseif ($step -eq 'smoke' -and $Browser) { ' -- --browser' } elseif ($step -eq 'smoke' -and $Catalogs) { ' -- --catalogs' } elseif ($step -eq 'smoke' -and $Russian) { ' -- --russian' } else { '' }
    $proc = Start-Process -FilePath $engine -WindowStyle Hidden -Wait -PassThru -ArgumentList "$flags --path `"$fixture`" --log-file `"$log`"$userArgs" -RedirectStandardOutput (Join-Path $fixture "$step-stdout.log") -RedirectStandardError $stderr
    if ($step -eq 'smoke') { Get-Content -Encoding UTF8 -LiteralPath $log | Where-Object { $_ -match '^L10N ' } }
    if ($proc.ExitCode -or (Select-String -LiteralPath $log,$stderr -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException' -Quiet)) { throw "$step failed. See $log and $stderr" }
}
if (!(Select-String -LiteralPath $log -Pattern '^L10N PASS$' -Quiet)) { throw "Smoke did not finish. See $log" }
