param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$engine = (Get-Command $Godot -CommandType Application).Source
$dotnet = (Get-Command dotnet -CommandType Application).Source
$id = 'records-' + [guid]::NewGuid().ToString('N').Substring(0,8)
$run = Join-Path $PSScriptRoot ".runs/$id"
$project = Join-Path $run 'project'
$temp = Join-Path $run 'tmp'
$buildProfile = Join-Path $run 'build-profile'
$null = New-Item -ItemType Directory -Path $project,$temp,$buildProfile,(Join-Path $project 'SteamLibs')
Write-Host "Record shop fixture: $run"
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $project -Recurse
}
foreach ($name in 'Steamworks.NET.dll','Steamworks.NET-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root "SteamLibs/$name") -Destination (Join-Path $project 'SteamLibs')
}
Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.txt' -File | Where-Object { $_.Name -match '\.(cs|tscn)\.txt$' } | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $project $_.BaseName)
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"') -replace '(?m)^SteamRuntime=.*$', ''
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match 'config/use_custom_user_dir=true') { throw 'Profile isolation failed' }
[IO.File]::WriteAllText((Join-Path $project 'project.godot'), $config)
$csproj = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $project 'GameTycoon.csproj'), [string[]]$csproj)
$feed = (Resolve-Path (Join-Path (Split-Path $engine) 'GodotSharp/Tools/nupkgs')).Path
[IO.File]::WriteAllText((Join-Path $project 'NuGet.Config'), ('<configuration><packageSources><clear/><add key="Godot" value="' + [Security.SecurityElement]::Escape($feed) + '"/></packageSources></configuration>'))

function Invoke-Scene([string]$case, [string]$profileGroup) {
    $profile = Join-Path $run $profileGroup
    $null = New-Item -ItemType Directory -Path $profile -Force
    $env:APPDATA = $env:LOCALAPPDATA = $env:RECORD_TEST_PROFILE = $profile
    $log = Join-Path $run "$case.log"
    $out = Join-Path $run "$case.out"
    $err = Join-Path $run "$case.err"
    $options = if ($case -eq 'import') { '--import' } else { "--fixed-fps 60 --quit-after 2400 res://RecordShopSmoke.tscn -- $case" }
    $p = Start-Process -FilePath $engine -WorkingDirectory $project -WindowStyle Hidden -PassThru -ArgumentList "--headless --single-window --audio-driver Dummy --path `"$project`" --log-file `"$log`" $options" -RedirectStandardOutput $out -RedirectStandardError $err
    if (!$p.WaitForExit(180000)) { $p.Kill(); throw "Timed out: $case" }
    $p.WaitForExit()
    $lines = @(Select-String -LiteralPath $log -Pattern '^RECORD SHOP ')
    $lines | ForEach-Object { Write-Host $_.Line }
    if ($p.ExitCode -ne 0 -or (Select-String -LiteralPath $log,$out,$err -Pattern '^\s*(ERROR:|SCRIPT ERROR:)|ObjectDisposedException' -Quiet) -or
        ($case -ne 'import' -and !($lines.Line -contains "RECORD SHOP PASS $case"))) { throw "Failed $case. See $log" }
}
$vars = @{ APPDATA=$buildProfile; LOCALAPPDATA=$buildProfile; TEMP=$temp; TMP=$temp; DOTNET_CLI_HOME=$buildProfile; NUGET_PACKAGES=(Join-Path $run 'packages'); DOTNET_CLI_TELEMETRY_OPTOUT='1'; DOTNET_NOLOGO='1'; RECORD_TEST_PROFILE=$buildProfile }
$prior = @{}
Push-Location -LiteralPath $project
try {
    foreach ($key in $vars.Keys) { $prior[$key]=[Environment]::GetEnvironmentVariable($key); [Environment]::SetEnvironmentVariable($key,$vars[$key]) }
    & $dotnet build GameTycoon.csproj --disable-build-servers -p:NuGetAudit=false -v:q 2>&1 | Out-File -LiteralPath (Join-Path $run 'build.log') -Encoding utf8
    if ($LASTEXITCODE) { Get-Content (Join-Path $run 'build.log') -Tail 12; throw 'Build failed' }
    Invoke-Scene import build-profile
    Invoke-Scene buttons buttons-profile
    Invoke-Scene collection collection-profile
    foreach ($case in 'slots-write','album-select','cold-menu','cold-slots','album-both','cold-menu-both') { Invoke-Scene $case slots-profile }
    foreach ($case in 'six-write','six-migrate','mixed-migrate') { Invoke-Scene $case six-song-profile }
    Write-Host "All 11 record shop cases passed. Logs: $run"
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    Pop-Location
}
