param([switch] $AlsoTestExternal)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'corporate-dlc-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $scratch, (Join-Path $scratch 'SteamLibs'), (Join-Path $scratch 'DLC')
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'), (Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $scratch 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $scratch -Recurse
}
Copy-Item -LiteralPath (Join-Path $root 'DLC/company_governance') -Destination (Join-Path $scratch 'DLC') -Recurse
foreach ($source in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs.txt') {
    Copy-Item -LiteralPath $source.FullName -Destination (Join-Path $scratch $source.BaseName)
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', "config/name=`"$id`""
if (!$config.Contains("config/name=`"$id`"") -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'Could not isolate the fixture user directory' }
[IO.File]::WriteAllText((Join-Path $scratch 'project.godot'), $config.Replace('SteamRuntime="*res://scripts/SteamManager.cs"', 'SteamRuntime="*res://scripts/SteamManager.cs"' + "`nDlcDriver=`"*res://CorporateDlcSmoke.cs`""))
$project = Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj') | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $scratch 'GameTycoon.csproj'), [string[]]$project)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
Write-Host "Corporate DLC test profile $scratch"
& $dotnet build (Join-Path $scratch 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture C# build failed' }
$engine = (Get-Command Godot_v4.7-stable_mono_win64_console.exe).Source
function Invoke-Godot([string] $name, [string] $options) {
    $log = Join-Path $scratch "$name.log"
    $stderr = Join-Path $scratch "$name-stderr.log"
    $run = Start-Process -FilePath $engine -WindowStyle Hidden -Wait -PassThru `
        -ArgumentList "--headless --path `"$scratch`" --log-file `"$log`" $options" `
        -RedirectStandardOutput (Join-Path $scratch "$name-stdout.log") -RedirectStandardError $stderr
    if ($run.ExitCode -or (Select-String -LiteralPath $log,$stderr -Quiet -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException')) {
        Get-Content -LiteralPath $log -Tail 40
        throw "Fixture failed ($name). See $log and $stderr"
    }
}
Invoke-Godot 'import' '--import'
Invoke-Godot 'play' '--fixed-fps 60 --quit-after 2400'
if (!(Select-String -LiteralPath (Join-Path $scratch 'play.log') -Quiet -SimpleMatch 'CORPORATE DLC PASS')) { throw 'Scenario did not complete' }
Write-Host 'CORPORATE DLC PASS'

if ($AlsoTestExternal) {
    # Use the same fixture and a private engine copy to exercise the install layout used by Steam.
    $runtime = Join-Path ([IO.Path]::GetTempPath()) ($id + '-runtime')
    $null = New-Item -ItemType Directory -Path $runtime
    $engineDir = Split-Path -Parent $engine
    $consoleName = Split-Path -Leaf $engine
    Copy-Item -LiteralPath $engine,(Join-Path $engineDir ($consoleName.Replace('_console.exe','.exe'))),(Join-Path $engineDir 'GodotSharp') -Destination $runtime -Recurse
    $sourceDlc = (Resolve-Path -LiteralPath (Join-Path $scratch 'DLC')).Path
    $externalDlc = [IO.Path]::GetFullPath((Join-Path $runtime 'DLC'))
    if ((Split-Path -Parent $sourceDlc) -ne (Resolve-Path $scratch).Path -or (Split-Path -Parent $externalDlc) -ne (Resolve-Path $runtime).Path) { throw 'Unexpected DLC fixture path' }
    Move-Item -LiteralPath $sourceDlc -Destination $externalDlc
    $engine = Join-Path $runtime $consoleName
    Invoke-Godot 'external' '--fixed-fps 60 --quit-after 2400'
    if (!(Select-String -LiteralPath (Join-Path $scratch 'external.log') -Quiet -SimpleMatch 'CORPORATE DLC PASS')) { throw 'External install did not complete' }
    Write-Host 'EXTERNAL DLC PASS'
}
