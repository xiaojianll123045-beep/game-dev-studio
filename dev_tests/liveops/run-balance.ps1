param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$run = Join-Path $root ('.godot/liveops-balance/' + [Guid]::NewGuid().ToString('N'))
$fixture = Join-Path $run 'project'
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs'),(Join-Path $fixture 'dev_tests/liveops')
Write-Host "Live operations fixture $run"
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
$env:TEMP = $env:TMP = $env:APPDATA = $env:LOCALAPPDATA = $env:DOTNET_CLI_HOME = $run
$env:NUGET_PACKAGES = Join-Path $run 'packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:MSBUILDDISABLENODEREUSE = '1'
$null = New-Item -ItemType Directory $env:NUGET_PACKAGES
foreach ($package in 'godot.net.sdk','godot.sourcegenerators','godotsharp','godotsharpeditor') {
    if (Test-Path (Join-Path $cache $package)) { Copy-Item -LiteralPath (Join-Path $cache $package) -Destination $env:NUGET_PACKAGES -Recurse }
}
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import','project.godot') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
Copy-Item -Path (Join-Path $PSScriptRoot 'DdosSmoke.*') -Destination (Join-Path $fixture 'dev_tests/liveops')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'BalanceSmoke.cs.txt') -Destination (Join-Path $fixture 'BalanceSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'BalanceSmoke.tscn.txt') -Destination (Join-Path $fixture 'BalanceSmoke.tscn')
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
$config = [IO.File]::ReadAllText((Join-Path $fixture 'project.godot')).Replace('config/name="Game Developer Tycoon"','config/name="LiveOpsBalanceTest"')
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') --disable-build-servers -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($case in 'import','zh','en','ddos') {
    $log = Join-Path $run "$case.log"
    [string[]]$arguments = switch ($case) {
        'import' { '--import' }
        'ddos' { '--quit-after','2400','res://dev_tests/liveops/DdosSmoke.tscn' }
        default { '--quit-after','2400','res://BalanceSmoke.tscn','--',$case }
    }
    & $Godot --headless --path $fixture --audio-driver Dummy --max-fps 120 @arguments *> $log
    $exitCode = $LASTEXITCODE
    $errors = Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:|Unhandled exception'
    # Headless Godot 4.7's MP3 importer emits this seek diagnostic on the existing soundtrack.
    if ($case -eq 'import') { $errors = $errors | Where-Object { $_.Line -ne 'ERROR: Condition "p_position > length" is true.' } }
    if ($exitCode -or $errors -or
        ($case -ne 'import' -and !(Select-String -LiteralPath $log -Pattern '^(BALANCE|DDOS) PASS' -Quiet))) {
        Get-Content -LiteralPath $log -Tail 30
        throw "Failed $case. See $log"
    }
    Write-Host "Passed $case"
}
