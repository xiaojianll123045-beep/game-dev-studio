param(
    [string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe',
    [ValidateSet('All','Restart','Smoke')][string]$Suite = 'All'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$engine = (Get-Command $Godot -CommandType Application).Source
$dotnet = (Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (!$dotnet) { $dotnet = (Resolve-Path "$env:ProgramFiles/dotnet/dotnet.exe").Path }
$id = 'contracts-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$run = Join-Path $root ".godot/parallel-032/contract/$id"
$project = Join-Path $run 'game'
$profile = Join-Path $run 'profile'
$temp = Join-Path $run 'tmp'
$null = New-Item -ItemType Directory -Path $project,$profile,$temp,(Join-Path $project 'SteamLibs')
Write-Host "Contract fixture $run"
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $project -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $project 'SteamLibs')
Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object Name -match '\.(cs|tscn)\.txt$' | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $project $_.BaseName)
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"') -replace '(?m)^SteamRuntime=.*$', ''
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match 'config/use_custom_user_dir=true') { throw 'Could not isolate the test profile' }
[IO.File]::WriteAllText((Join-Path $project 'project.godot'),$config)
$csproj = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $project 'GameTycoon.csproj'),[string[]]$csproj)
$feed = (Resolve-Path (Join-Path (Split-Path $engine) 'GodotSharp/Tools/nupkgs')).Path
[IO.File]::WriteAllText((Join-Path $project 'NuGet.Config'), ('<configuration><packageSources><clear/><add key="Godot" value="' + [Security.SecurityElement]::Escape($feed) + '"/></packageSources></configuration>'))

function Invoke-Case([string]$stage, [string]$group) {
    $caseProfile = Join-Path $profile $group
    $null = New-Item -ItemType Directory -Path $caseProfile -Force
    $env:APPDATA = $env:LOCALAPPDATA = $env:CONTRACT_PROFILE = $caseProfile
    $log = Join-Path $run "$stage.log"
    $out = Join-Path $run "$stage.out"
    $err = Join-Path $run "$stage.err"
    $scene = if ($stage -eq 'import') { '--import' } elseif ($stage -eq 'smoke') { '--fixed-fps 60 --quit-after 1800 res://ContractSmoke.tscn' } else { "--fixed-fps 60 --quit-after 1800 res://ContractRestart.tscn -- $stage" }
    $argsForEngine = "--headless --single-window --audio-driver Dummy --path `"$project`" --log-file `"$log`" $scene"
    $proc = Start-Process -FilePath $engine -WorkingDirectory $project -WindowStyle Hidden -PassThru -ArgumentList $argsForEngine -RedirectStandardOutput $out -RedirectStandardError $err
    if (!$proc.WaitForExit(180000)) { $proc.Kill(); throw "Timeout in $stage" }
    $proc.WaitForExit()
    $lines = @(Select-String -LiteralPath $log -Pattern '^CONTRACT ')
    $lines | ForEach-Object { Write-Host $_.Line }
    $marker = if ($stage -eq 'smoke') { 'CONTRACT PASS' } else { "CONTRACT PASS $stage" }
    $errors = Select-String -LiteralPath $log,$out,$err -Pattern '^\s*(ERROR:|SCRIPT ERROR:)|\[MonthPhase\] Error|ObjectDisposedException' -Quiet
    if ($proc.ExitCode -ne 0 -or $errors -or ($stage -ne 'import' -and $marker -notin $lines.Line)) { throw "Failed $stage. See $log" }
}
$vars = @{ APPDATA=$profile; LOCALAPPDATA=$profile; TEMP=$temp; TMP=$temp; DOTNET_CLI_HOME=$profile; NUGET_PACKAGES=(Join-Path $run 'packages'); DOTNET_CLI_TELEMETRY_OPTOUT='1'; DOTNET_NOLOGO='1'; DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'; DOTNET_GENERATE_ASPNET_CERTIFICATE='false'; CONTRACT_PROFILE=$profile }
$prior = @{}
Push-Location -LiteralPath $project
try {
    foreach ($key in $vars.Keys) { $prior[$key]=[Environment]::GetEnvironmentVariable($key); [Environment]::SetEnvironmentVariable($key,$vars[$key]) }
    & $dotnet build GameTycoon.csproj --disable-build-servers -p:NuGetAudit=false -v:q *> (Join-Path $run 'build.log')
    if ($LASTEXITCODE) { Get-Content (Join-Path $run 'build.log') -Tail 15; throw 'Contract fixture build failed' }
    Invoke-Case import build
    $failures = @()
    if ($Suite -ne 'Smoke') {
        Invoke-Case offers-save offers
        foreach ($stage in 'offers-warm','offers-cold') {
            try { Invoke-Case $stage offers } catch { $failures += $_.Exception.Message }
        }
        Invoke-Case jobs-save jobs
        Invoke-Case jobs-resume jobs
        Invoke-Case jobs-closed jobs
    }
    if ($Suite -ne 'Restart') { Invoke-Case smoke smoke }
    if ($failures) { throw ($failures -join "`n") }
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    Pop-Location
}
