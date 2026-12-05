param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'derivatives-' + [Guid]::NewGuid().ToString('N')
$run = Join-Path $root ".godot/parallel-032/derivatives/$id"
$project = Join-Path $run 'game'
$profilePath = Join-Path $run 'profile'
$tempPath = Join-Path $run 'tmp'
$testPath = Join-Path $project 'dev_tests/development'
$null = New-Item -Type Directory -Force -Path $testPath,$profilePath,$tempPath,(Join-Path $project 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $project -Recurse
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DerivativeSmoke.cs.txt') -Destination (Join-Path $testPath 'DerivativeSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DerivativeSmoke.tscn') -Destination $testPath
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $project 'SteamLibs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
[IO.File]::WriteAllText((Join-Path $project 'project.godot'), $config)
$csproj = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $project 'GameTycoon.csproj'), [string[]]$csproj)
$engine = (Get-Command $Godot -CommandType Application).Source
$feed = [Security.SecurityElement]::Escape((Join-Path (Split-Path $engine) 'GodotSharp/Tools/nupkgs'))
[IO.File]::WriteAllText((Join-Path $project 'NuGet.Config'), "<configuration><packageSources><clear/><add key='Godot' value='$feed'/></packageSources></configuration>")
$dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
if (!$dotnet) { $dotnet = Get-Item "$env:ProgramFiles/dotnet/dotnet.exe" }
$vars = @{ APPDATA=$profilePath; LOCALAPPDATA=$profilePath; DOTNET_CLI_HOME=$profilePath; TMP=$tempPath; TEMP=$tempPath;
    NUGET_PACKAGES=(Join-Path $run 'packages'); DOTNET_NOLOGO='1'; DOTNET_CLI_TELEMETRY_OPTOUT='1';
    DOTNET_GENERATE_ASPNET_CERTIFICATE='false'; DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true' }
$prior = @{}
Push-Location -LiteralPath $project
try {
    foreach ($key in $vars.Keys) {
        $prior[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $vars[$key])
    }
    & $dotnet build GameTycoon.csproj --disable-build-servers -p:NuGetAudit=false -v:q *> (Join-Path $run 'build.log')
    if ($LASTEXITCODE) { throw "Build failed in $run/build.log" }
    & $engine --headless --path $project --import *> (Join-Path $run 'import.log')
    if ($LASTEXITCODE) { throw "Import failed in $run/import.log" }
    $log = Join-Path $run 'derivatives.log'
    & $engine --headless --path $project --fixed-fps 60 --quit-after 1200 res://dev_tests/development/DerivativeSmoke.tscn *> $log
    $exitCode = $LASTEXITCODE
    Select-String -LiteralPath $log -Pattern '^DERIVATIVE' | ForEach-Object Line
    if ($exitCode -or !(Select-String -LiteralPath $log -Pattern '^DERIVATIVE RESULT .* failures=0$' -Quiet) -or
        (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Derivative regression failed in $log" }
    Write-Output $log
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key, $prior[$key]) }
    Pop-Location
}
