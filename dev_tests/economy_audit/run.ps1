# Run in a fresh pwsh 7 process. Compile selected production C# in memory only.
param([string] $Scripts = (Join-Path $PSScriptRoot '../../scripts'))
$ErrorActionPreference = 'Stop'
function Source($name) { Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $Scripts "$name.cs") }
function Section($source, $start, $end) {
    $a = $source.IndexOf($start, [StringComparison]::Ordinal)
    if ($a -lt 0) { throw "Missing $start" }
    $b = $source.IndexOf($end, $a + $start.Length, [StringComparison]::Ordinal)
    if ($b -lt 0) { throw "Missing $end" }
    $source.Substring($a, $b - $a)
}
function Method($source, $name) {
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
    $nodes = @($tree.GetRoot().Members.Members | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -and $_.Identifier.Text -ceq $name })
    if ($nodes.Count -ne 1) { throw "Expected one $name, found $($nodes.Count)" }
    $nodes[0].ToString()
}
$gm = Source GameManager
$ai = Source CompetitorAI
$resource = Source ResourceManager
$tech = Source TechManager
$dev = Source GameDevManager
$fixture = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'cases.cs.txt')
# Use the production catalogue enums and marketing lifetime when compiling the small project fixture.
$declarations = foreach ($source in @((Source GameData), $dev)) {
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
    $tree.GetRoot().Members | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.EnumDeclarationSyntax] -and
        $_.Identifier.Text -in 'PostReleaseType','GameGenre','GameTheme','Platform','PriceModel','AIStrategy' }
}
$fixture = $fixture.Replace('/*CATALOGUE_ENUMS*/', ($declarations -join "`n"))
$fixture = $fixture.Replace('/*MARKETING_LIFETIME*/', (Section $dev 'public int MarketingExtensionMonths' 'public float TotalLifetimeSales'))
# Execute the production phase order and settlement methods. Unrelated phases are empty
# or inject fixed transactions. This includes an empty AutoSave implementation.
$month = Method $gm CloseStudioMonth
$phases = [regex]::Matches($month, 'DoMonthPhase\(ModAPI.MonthlyPhase\.(\w+), MonthEndPhase_\1\)') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
$real = 'EngineMaintenance','EngineMonthlyTick','ResourceMonthEnd','ServerMonthlyTick','ProfitLogging'
$methods = foreach ($phase in $phases) {
    if ($phase -in $real) { Method $gm "MonthEndPhase_$phase" }
    else { ('private void MonthEndPhase_{0}() {{ Inject?.Invoke("{0}"); }}' -f $phase) }
}
$fixture = $fixture.Replace('/*PHASES*/', ($phases -join ',')).Replace('/*GAME*/', (($methods + $month + (Method $gm OnMonthEnd) + (Method $gm TickEnginesMonthly)) -join "`n"))
$solvency = Source StudioSolvency
$fixture = $fixture.Replace('/*CLOSE_ACCOUNT*/', (Section $solvency 'private const int DefaultLimit' '    private bool CloseSolvency()'))
$fixture = $fixture.Replace('/*LOAN*/', ((Source LoanSystem) -replace '(?m)^using [^;]+;', ''))
$fixture = $fixture.Replace('/*RESOURCE*/', ((Section $resource 'public partial class ResourceManager' '// ══════════════════ 保险订阅') + '}'))
$fixture = $fixture.Replace('/*SERVER_DATA*/', ((Source ServerData) -replace '(?m)^using [^;]+;', ''))
$fixture = $fixture.Replace('/*SERVER*/', ((Source ServerManager) -replace '(?m)^using [^;]+;', ''))
$fixture = $fixture.Replace('/*TECH*/', (Section $tech 'private GameEngine PrimaryEngine' '// ↑ 以上'))
$fixture = $fixture.Replace('/*AI_STUDIO*/', (Section $ai 'public partial class AIStudio' 'public partial class CompetitorAI'))
$fixture = $fixture.Replace('/*STUDIO_SHARES*/', (Section (Source StudioShares) 'internal static class StudioShares' 'public partial class CompetitorAI'))
$fixture = $fixture.Replace('/*MARKET_RISK*/', ((Source StudioMarketRisk) -replace '(?m)^using [^;]+;', ''))
$fixture = $fixture.Replace('/*PURCHASE*/', (Method $ai CheckEnginePurchase))
$fixture = $fixture.Replace('/*AI_MONTH_COST*/', (Section $ai 'float salary = studio.EmployeeCount' '// 资金耗尽'))
$fixture = $fixture.Replace('/*AI_RELEASE*/', (Section $ai 'float revenue = info.game.Sales' 'info.studio.Reputation ='))
$fixture = $fixture.Replace('/*AI_QUARTER*/', ((Section $ai 'float qRevenue = 0' 'studio.Money += miscellaneous;') + 'studio.Money += miscellaneous;'))
Add-Type -TypeDefinition $fixture
[Audit]::Run()
