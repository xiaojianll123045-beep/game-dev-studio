param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [switch]$Visual)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'record-menu-' + [Guid]::NewGuid().ToString('N')
$project = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path (Join-Path $project 'SteamLibs') -Force
Write-Host "Record menu fixture: $project"
foreach ($entry in 'scripts','assets','locales','scenes','icon.svg','achievement_icons','encyclopedia') {
    Copy-Item -LiteralPath (Join-Path $root $entry) -Destination $project -Recurse
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'RecordMenuSmoke.cs.txt') -Destination (Join-Path $project 'RecordMenuSmoke.cs')
foreach ($name in 'Steamworks.NET.dll','Steamworks.NET-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root "SteamLibs/$name") -Destination (Join-Path $project 'SteamLibs')
}
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', "config/name=`"$id`""
if (!$config.Contains("config/name=`"$id`"") -or $config.Contains('config/use_custom_user_dir=true')) { throw 'Profile isolation failed' }
$config = $config.Replace('[autoload]', '[autoload]' + "`nRecordDriver=`"*res://RecordMenuSmoke.cs`"")
[IO.File]::WriteAllText((Join-Path $project 'project.godot'), $config)
[IO.File]::WriteAllLines((Join-Path $project 'GameTycoon.csproj'), [string[]]([IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }))
$engine = (Get-Command $Godot -CommandType Application).Source
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
$feed = Join-Path (Split-Path $engine) 'GodotSharp/Tools/nupkgs'
[IO.File]::WriteAllText((Join-Path $project 'NuGet.Config'), ('<configuration><packageSources><clear/><add key="Godot" value="' + [Security.SecurityElement]::Escape($feed) + '"/></packageSources></configuration>'))
Push-Location $project
try {
    & $dotnet build GameTycoon.csproj -p:NuGetAudit=false -v:q -clp:ErrorsOnly
    if ($LASTEXITCODE) { throw 'Record menu fixture build failed' }
    foreach ($case in 'import','write','read') {
        $flags = if ($case -eq 'import') { '--headless --import' } elseif ($Visual) { '--audio-driver Dummy --fixed-fps 60' } else { '--headless --fixed-fps 60' }
        $log = Join-Path $project "$case.log"
        $proc = Start-Process -FilePath $engine -Wait -PassThru -WindowStyle Hidden -WorkingDirectory $project -ArgumentList "$flags --path `"$project`" --log-file `"$log`" --quit-after 3200 -- $case" -RedirectStandardOutput "$case.out" -RedirectStandardError "$case.err"
        if ($proc.ExitCode -or (Select-String -Quiet -LiteralPath $log,"$case.err" -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException|^RECORD MENU FAIL') -or ($case -ne 'import' -and !(Select-String -Quiet -LiteralPath $log -Pattern "^RECORD MENU PASS $case$"))) { throw "Record menu $case failed. See $log" }
        Write-Host "PASS $case"
    }
} finally { Pop-Location }
