param([string] $Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [switch] $Feedback, [switch] $Business, [switch] $Endings, [switch] $Tutorial, [string] $VisualOutput, [switch] $Office, [switch] $Solvency, [switch] $Display, [switch] $Console, [switch] $Career, [switch] $Desktop)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'ui-lifecycle-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $scratch
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'),(Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $scratch 'SteamLibs')
Write-Host "UI fixture: $scratch"
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $scratch -Recurse
}
# This autoload drives the real main scene and survives its menu -> game transition.
$driver = if ($Desktop) { '../desktop/DesktopSmoke.cs.txt' } elseif ($Console) { '../console/ConsoleSmoke.cs.txt' } elseif ($Feedback) { 'FeedbackSmoke.cs.txt' } elseif ($Solvency) { 'StudioSolvencySmoke.cs.txt' } elseif ($Office) { '../office/OfficeSmoke.cs.txt' } elseif ($VisualOutput) { '../business/BusinessVisual.cs.txt' } elseif ($Business) { '../business/BusinessSmoke.cs.txt' } elseif ($Endings) { 'EndingsSmoke.cs.txt' } elseif ($Tutorial) { 'TutorialSmoke.cs.txt' } elseif ($Career) { 'CareerSmoke.cs.txt' } else { 'UiLifecycleSmoke.cs.txt' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $driver) -Destination (Join-Path $scratch 'UiLifecycleSmoke.cs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', "config/name=`"$id`""
if (!$config.Contains("config/name=`"$id`"") -or $config -match '(?m)^config/use_custom_user_dir=true') {
    throw 'Could not isolate the fixture user directory'
}
[IO.File]::WriteAllText((Join-Path $scratch 'project.godot'), ($config.Replace('SteamRuntime="*res://scripts/SteamManager.cs"', 'SteamRuntime="*res://scripts/SteamManager.cs"' + "`nUiDriver=`"*res://UiLifecycleSmoke.cs`"")))
# No native Steam client, mods, DLC, player settings or slots in this copy.
$project = (Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj') -Encoding UTF8) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $scratch 'GameTycoon.csproj'), [string[]]$project)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
& $dotnet build (Join-Path $scratch 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'UI fixture build failed' }
$errors = '^ERROR:|^SCRIPT ERROR:|invalid UID|ObjectDisposedException'
$engine = (Get-Command $Godot -CommandType Application).Source
function Run-Godot([string] $name, [string] $options) {
    $log = Join-Path $scratch "$name.log"
    $stderr = Join-Path $scratch "$name-stderr.log"
    $display = if (($Desktop -or $Feedback -or $VisualOutput -or $Tutorial -or $Office -or $Display) -and $name -eq 'ui') { '--rendering-method gl_compatibility --audio-driver Dummy' } else { '--headless' }
    $process = Start-Process -FilePath $engine -WindowStyle Hidden -Wait -PassThru `
        -ArgumentList "$display --path `"$scratch`" --log-file `"$log`" $options" `
        -RedirectStandardOutput (Join-Path $scratch "$name-stdout.log") -RedirectStandardError $stderr
    if ($process.ExitCode -or (Select-String -LiteralPath $log,$stderr -Quiet -Pattern $errors)) {
        throw "UI fixture failed ($name). See $log and $stderr"
    }
}
Run-Godot 'import' '--import'
if ($Console) {
    & (Join-Path $PSScriptRoot '../console/TestClient.ps1') -Engine $engine -Project $scratch -Client (Join-Path $root 'mod_docs/game-console.ps1')
    return
}
if ($VisualOutput) {
    $output = (New-Item -ItemType Directory -Force -Path $VisualOutput).FullName
    [IO.File]::WriteAllText((Join-Path $scratch 'visual-output.txt'), $output)
}
if ($Display) { Run-Godot 'ui' '--fixed-fps 60 --quit-after 2400 -- --display-check' }
else { Run-Godot 'ui' '--fixed-fps 60 --quit-after 2400' }
$log = Join-Path $scratch 'ui.log'
$expected = if ($Desktop) { 'DESKTOP PASS' } elseif ($Display) { 'DISPLAY CONTROLS PASS' } elseif ($Feedback) { 'FEEDBACK PASS' } elseif ($Solvency) { 'SOLVENCY PASS' } elseif ($Office) { 'OFFICE PASS' } elseif ($VisualOutput) { 'BUSINESS VISUAL PASS' } elseif ($Business) { 'BUSINESS PASS' } elseif ($Endings) { 'ENDINGS PASS' } elseif ($Tutorial) { 'TUTORIAL PASS' } elseif ($Career) { 'CAREER PASS' } else { 'UI LIFECYCLE PASS' }
if (!(Select-String -LiteralPath $log -Quiet -Pattern ('^' + $expected + '$'))) { throw "UI fixture did not finish. See $log" }
Write-Host "$expected ($log)"
