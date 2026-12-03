param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'money-map-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs'),(Join-Path $fixture 'DLC')
Write-Host "Money map fixture: $fixture"
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
foreach ($driver in 'MoneyMapSmoke','TitleLinks') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$driver.cs.txt") -Destination (Join-Path $fixture "$driver.cs")
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot'))
$config = $config -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
$config = $config.Replace('[autoload]', '[autoload]' + [Environment]::NewLine + 'MapTestDriver="*res://MoneyMapSmoke.cs"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match 'config/use_custom_user_dir=true') { throw 'Failed to isolate profile' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
$engine = (Get-Command $Godot -CommandType Application).Source
foreach ($case in 'import','base','import-dlc','installed','dlc') {
    $importing = $case.StartsWith('import')
    if ($case -eq 'import-dlc') {
        foreach ($name in 'franchise_legacy','console_foundry','company_governance') {
            Copy-Item -LiteralPath (Join-Path $root "DLC/$name") -Destination (Join-Path $fixture 'DLC') -Recurse
        }
    }
    $log = Join-Path $fixture "$case.log"
    $flags = if ($importing) { '--headless --import' } else { "--windowed --rendering-method gl_compatibility --audio-driver Dummy --fixed-fps 60 --quit-after 3600 -- $case" }
    $proc = Start-Process -FilePath $engine -WindowStyle Hidden -PassThru -Wait -ArgumentList "--path `"$fixture`" --log-file `"$log`" $flags" -RedirectStandardOutput (Join-Path $fixture "$case.out") -RedirectStandardError (Join-Path $fixture "$case.err")
    if ($proc.ExitCode -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException' -Quiet) -or (!$importing -and !(Select-String -LiteralPath $log -Pattern "^MONEY MAP PASS $case$" -Quiet))) {
        Get-Content -LiteralPath $log -Tail 20
        throw "Money map $case failed in $fixture"
    }
    Write-Host "Money map $case passed."
}
