param([string]$Godot='Godot_v4.7-stable_mono_win64_console.exe', [switch]$Player, [switch]$Cashbook)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id='exchange-ui-'+[guid]::NewGuid().ToString('N')
$tmp=Join-Path ([IO.Path]::GetTempPath()) $id
$null=New-Item -ItemType Directory -Path $tmp
if ($Player -and $Cashbook) { throw 'Select one exchange driver' }
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import','SteamLibs') {Copy-Item -LiteralPath (Join-Path $root $name) -Destination $tmp -Recurse}
$driver=if ($Cashbook) {"ExchangeCashbookSmoke"} elseif ($Player) {"ExchangePlayerUi"} else {"ExchangeUiSmoke"}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$driver.cs.txt") -Destination (Join-Path $tmp "$driver.cs")
$config=[IO.File]::ReadAllText((Join-Path $root 'project.godot')).Replace('config/name="Game Developer Tycoon"',('config/name="'+$id+'"'))
if (!$config.Contains('config/name="'+$id+'"')) {throw 'Failed to isolate user data'}
$config=$config.Replace('SteamRuntime="*res://scripts/SteamManager.cs"','SteamRuntime="*res://scripts/SteamManager.cs"'+"`n"+'ExchangeDriver="*res://'+$driver+'.cs"')
if ($Cashbook) { $config=$config.Replace('SteamRuntime="*res://scripts/SteamManager.cs"', '') }
[IO.File]::WriteAllText((Join-Path $tmp 'project.godot'),$config)
Copy-Item -LiteralPath (Join-Path $root 'GameTycoon.csproj') -Destination $tmp
& dotnet build (Join-Path $tmp 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) {throw "Game build failed in $tmp"}
$engine=(Get-Command $Godot -CommandType Application).Source
foreach ($step in 'import','play') {
  $opts=if ($step -eq 'import') {'--headless --import'} elseif ($Player) {'--single-window --audio-driver Dummy --locale en --fixed-fps 60 --quit-after 3600'} else {'--headless --fixed-fps 60 --quit-after 1200'}
  $log=Join-Path $tmp "$step.log"
  $p=Start-Process -FilePath $engine -WindowStyle Hidden -Wait -PassThru -ArgumentList "--path `"$tmp`" $opts --log-file `"$log`"" -RedirectStandardOutput (Join-Path $tmp "$step.out") -RedirectStandardError (Join-Path $tmp "$step.err")
  if ($p.ExitCode -or (Select-String -LiteralPath $log -Quiet -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException')) {throw "UI failed at $log"}
}
if (!(Select-String -LiteralPath $log -Quiet -Pattern '^EXCHANGE UI PASS$')) {throw "UI did not finish at $log"}
Write-Output "EXCHANGE UI PASS $log"
