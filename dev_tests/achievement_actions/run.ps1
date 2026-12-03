# PowerShell 7. No Godot project build, Steam client, user:// or filesystem save.
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../../scripts'
$actions = Get-Content -Raw -LiteralPath (Join-Path $scripts 'AchievementActions.cs')
$fixture = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'actions.cs.txt')
function Read-Section($file, $from, $to) {
    $source = Get-Content -Raw -LiteralPath (Join-Path $scripts $file)
    $a = $source.IndexOf($from, [StringComparison]::Ordinal)
    if ($a -lt 0) { throw "Missing $from in $file" }
    $b = $source.IndexOf($to, $a + $from.Length, [StringComparison]::Ordinal)
    if ($b -lt 0) { throw "Missing $to in $file" }
    $source.Substring($a, $b - $a)
}
$fixture = $fixture.Replace('/*DELAY*/', (Read-Section 'GameDevManager.cs' 'internal bool CanDelayRelease(' '/// <summary>更新信任度'))
$fixture = $fixture.Replace('/*REJECT*/', (Read-Section 'GameManager.cs' 'internal bool RejectOutsourceOffer(' 'private void RefreshOutsourcePool('))
$fixture = $fixture.Replace('/*CRUNCH*/', (Read-Section 'TechDebtManager.cs' 'public void MonthlyTick()' 'public void CheckThresholds()'))
$fixture = $fixture.Replace('/*CRUNCH_SWITCH*/', (Read-Section 'TechDebtManager.cs' 'private bool _crunchMode;' 'public bool LeverageUnlocked'))
$fixture = $fixture.Replace('/*RESTORED_STEAM*/', (Read-Section 'AchievementManager.cs' 'private void QueueRestoredSteamAchievements(' 'internal void UnlockExternalAchievement('))
$fixturePath = Join-Path ([IO.Path]::GetTempPath()) ("achievement-actions-$([guid]::NewGuid()).cs")
try {
    [IO.File]::WriteAllText($fixturePath, ($actions + "`n" + $fixture))
    Add-Type -Path $fixturePath,(Join-Path $scripts 'AchievementNames.cs')
} finally {
    Remove-Item -LiteralPath $fixturePath -ErrorAction SilentlyContinue
}
[ActionChecks]::Run()
