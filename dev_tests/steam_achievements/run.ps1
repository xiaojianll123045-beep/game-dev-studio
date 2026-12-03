# PowerShell 7. Compile production sync against in-memory fakes only (no Steam DLL or Godot process).
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../../scripts'
$sync = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $scripts 'SteamAchievements.cs')
$fakes = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'sync.cs.txt')
$manager = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $scripts 'AchievementManager.cs')
$catalogue = [regex]::Matches($manager, 'new\(\) \{ Id = "([a-z0-9_]+)", Name = Loc\.Tr\("ach\.')
$ids = [string[]]@($catalogue | ForEach-Object { $_.Groups[1].Value })
$names = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot '4960250-api-names.txt'))
# Compile the game's ending catalogue and predicate so newly registered endings are exercised too.
$victory = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $scripts 'VictoryManager.cs')
$endingFields = [regex]::Match($victory, '(?s)internal const string .*?internal static readonly EndingDefinition\[\] Endings\s*=\s*\{.*?\};')
$isKnown = [regex]::Match($victory, 'internal static bool IsKnown\(string id\) => [^;]+;')
if (!$endingFields.Success -or !$isKnown.Success) { throw 'Could not load the VictoryManager ending catalogue for the offline test' }
$endingType = @"
internal sealed record EndingDefinition(string Id, bool Hidden = false);
internal static class VictoryManager {
$($endingFields.Value)
$($isKnown.Value)
}
"@
# Use the production DLC allowlists and simulate the exact schema names supplied with each DLC.
$corporate = [regex]::Match((Get-Content -Raw -Encoding utf8 (Join-Path $scripts 'CorporateDlcAchievements.cs')), '(?s)internal static readonly HashSet<string> CorporateAchievementIds\s*=.*?;')
$foundry = [regex]::Match((Get-Content -Raw -Encoding utf8 (Join-Path $scripts 'FoundryAchievements.cs')), '(?s)internal static readonly string\[\] FoundryAchievementIds\s*=.*?;')
if (!$corporate.Success -or !$foundry.Success) { throw 'Could not read the DLC achievement declarations' }
$dlcType = "internal static class AchievementManager { $($corporate.Value) $($foundry.Value) }"
$root = Join-Path $PSScriptRoot '../..'
$dlcNames = foreach ($path in 'DLC/company_governance/achievements.json','发行素材/造机时代DLC-Steamworks/achievements.json') {
    (Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $root $path) | ConvertFrom-Json).id
}
Add-Type -TypeDefinition ("using System.Linq;`n" + $sync + "`n" + $endingType + "`n" + $dlcType + "`n" + $fakes)
[SteamManager]::RunTests($ids, $names, [string[]]$dlcNames)
