param([Parameter(Mandatory=$true)][string]$Godot)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'mod-content-' + [Guid]::NewGuid().ToString('N')
$dir = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $dir,(Join-Path $dir 'SteamLibs'),(Join-Path $dir 'mods')
foreach ($name in 'scripts','scenes','assets','minigames','locales','achievement_icons','encyclopedia','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $dir -Recurse
}
Copy-Item -LiteralPath (Join-Path $root 'mod_examples/06_studio_content') -Destination (Join-Path $dir 'mods') -Recurse
# A small mono / 8-bit / 11025 Hz WAV. SoundManager must use this loose file on the real click player.
$audio = New-Item -ItemType Directory -Path (Join-Path $dir 'mods/06_studio_content/assets/sounds')
$wave = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $audio.FullName 'switch6.wav')))
try {
    $wave.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $wave.Write([int]146)
    $wave.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt ')); $wave.Write([int]16); $wave.Write([int16]1); $wave.Write([int16]1)
    $wave.Write([int]11025); $wave.Write([int]11025); $wave.Write([int16]1); $wave.Write([int16]8)
    $wave.Write([Text.Encoding]::ASCII.GetBytes('data')); $wave.Write([int]110); $wave.Write([byte[]]::new(110))
} finally { $wave.Dispose() }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ContentSmoke.cs.txt') -Destination (Join-Path $dir 'ContentSmoke.cs')
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $dir 'SteamLibs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="'+$id+'"')
if (!$config.Contains(('config/name="'+$id+'"')) -or $config.Contains('config/use_custom_user_dir=true')) { throw 'Save isolation failed' }
[IO.File]::WriteAllText((Join-Path $dir 'project.godot'), $config.Replace('[autoload]', "[autoload]`n" + 'ContentSmoke="*res://ContentSmoke.cs"'))
[IO.File]::WriteAllLines((Join-Path $dir 'GameTycoon.csproj'), [string[]](Get-Content (Join-Path $root 'GameTycoon.csproj') | Where-Object { $_ -notmatch 'steam_api64.dll' }))
Write-Output $dir
& dotnet build (Join-Path $dir 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture build failed' }
& $Godot --headless --path $dir --import *> (Join-Path $dir 'import.log')
if ($LASTEXITCODE) { throw 'Fixture import failed' }
$log = Join-Path $dir 'content.log'
& $Godot --headless --path $dir --fixed-fps 60 --quit-after 1000 res://scenes/main.tscn *> $log
$exit = $LASTEXITCODE
Select-String -LiteralPath $log -Pattern '^MOD CONTENT|^ERROR:|^SCRIPT ERROR:' | ForEach-Object Line
if ($exit -or !(Select-String -LiteralPath $log -Pattern '^MOD CONTENT PASS' -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Test failed in $log" }
