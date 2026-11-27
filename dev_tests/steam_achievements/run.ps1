# PowerShell 7. Compile production sync against in-memory fakes only (no Steam DLL or Godot process).
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../../scripts'
$sync = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $scripts 'SteamAchievements.cs')
$fakes = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'sync.cs.txt')
$manager = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $scripts 'AchievementManager.cs')
$catalogue = [regex]::Matches($manager, 'new\(\) \{ Id = "([a-z0-9_]+)", Name = Loc\.Tr\("ach\.')
$ids = [string[]]@($catalogue | ForEach-Object { $_.Groups[1].Value })
$names = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot '4960250-api-names.txt'))
Add-Type -TypeDefinition ($sync + "`n" + $fakes)
[SteamManager]::RunTests($ids, $names)
