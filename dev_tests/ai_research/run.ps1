param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$engine = (Get-Command $Godot -CommandType Application).Source
$dotnet = (Get-Command dotnet -CommandType Application).Source
$id = 'ai-' + [guid]::NewGuid().ToString('N').Substring(0,12)
$run = Join-Path $PSScriptRoot ".runs/$id"
$project = Join-Path $run 'project'
$fixtureProfile = Join-Path $run 'profile'
$temp = Join-Path $run 'tmp'
$null = New-Item -Type Directory -Path $project,$fixtureProfile,$temp,(Join-Path $project 'SteamLibs')
Write-Host "AI research fixture and logs: $run"
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $project -Recurse
}
foreach ($name in 'Steamworks.NET.dll','Steamworks.NET-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root "SteamLibs/$name") -Destination (Join-Path $project 'SteamLibs')
}
foreach ($file in Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.txt') {
    if ($file.Name -match '\.(cs|tscn)\.txt$') { Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $project $file.BaseName) }
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'User data isolation failed' }
[IO.File]::WriteAllText((Join-Path $project 'project.godot'), $config)
$csproj = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $project 'GameTycoon.csproj'), [string[]]$csproj)
# Restore only from the nupkgs supplied with this Godot Mono distribution.
$feed = (Resolve-Path (Join-Path (Split-Path $engine) 'GodotSharp/Tools/nupkgs')).Path
[IO.File]::WriteAllText((Join-Path $project 'NuGet.Config'), ('<configuration><packageSources><clear/><add key="Godot" value="' + [Security.SecurityElement]::Escape($feed) + '"/></packageSources></configuration>'))

function Invoke-Case([string]$case, [string]$options) {
    $log = Join-Path $run "$case.log"
    $out = Join-Path $run "$case.out"
    $err = Join-Path $run "$case.err"
    $p = Start-Process -FilePath $engine -WorkingDirectory $project -WindowStyle Hidden -Wait -PassThru -ArgumentList "--headless --single-window --path `"$project`" --log-file `"$log`" $options" -RedirectStandardOutput $out -RedirectStandardError $err
    if (!(Test-Path -LiteralPath $log)) { throw "Missing $log (exit $($p.ExitCode))" }
    Select-String -LiteralPath $log -Pattern '^AI RESEARCH ' | ForEach-Object { Write-Host $_.Line }
    if ($p.ExitCode -or (Select-String -LiteralPath $log,$out,$err -Pattern '^\s*(ERROR:|SCRIPT ERROR:)|ObjectDisposedException|^AI RESEARCH FAIL' -Quiet)) { return $false }
    return ($case -eq 'import' -or (Select-String -LiteralPath $log -Pattern "^AI RESEARCH PASS $case$" -Quiet))
}
# Keep user://, editor caches, build intermediates, and saves under this test folder.
$vars = @{ APPDATA=$fixtureProfile; LOCALAPPDATA=$fixtureProfile; TEMP=$temp; TMP=$temp; DOTNET_CLI_HOME=$fixtureProfile; NUGET_PACKAGES=(Join-Path $run 'packages'); DOTNET_CLI_TELEMETRY_OPTOUT='1'; DOTNET_NOLOGO='1' }
$prior = @{}
Push-Location -LiteralPath $project
try {
    foreach ($key in $vars.Keys) { $prior[$key] = [Environment]::GetEnvironmentVariable($key); [Environment]::SetEnvironmentVariable($key,$vars[$key]) }
    & $dotnet build GameTycoon.csproj --disable-build-servers -p:NuGetAudit=false -v:q 2>&1 | Tee-Object -FilePath (Join-Path $run 'build.log') | Out-Host
    if ($LASTEXITCODE) { throw "Build failed. See $run/build.log" }
    if (!(Invoke-Case import '--import')) { throw "Godot import failed. See $run/import.log" }
    $failed = @()
    foreach ($case in 'core','caps','slots-write','slots-read') {
        if ($case -eq 'slots-read' -and $failed -contains 'slots-write') { continue }
        if (!(Invoke-Case $case "--fixed-fps 60 --quit-after 1200 res://AiResearchSmoke.tscn -- $case")) { $failed += $case }
    }
    if ($failed.Count) { throw "AI research failed: $($failed -join ', '). Logs: $run" }
    Write-Host "All four AI research cases passed. Logs: $run"
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    Pop-Location
}
