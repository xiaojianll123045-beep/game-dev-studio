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
function DeclaredMethods($source) {
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
    $tree.GetRoot().Members.Members | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] }
}
function Method($declarations, $name, [switch]$PhaseStub) {
    $nodes = @($declarations.Where({ $_.Identifier.Text -ceq $name }))
    if ($nodes.Count -ne 1) { throw "Expected one $name, found $($nodes.Count)" }
    if ($PhaseStub) {
        return ('private void {0}{1} {{ }}' -f $name, $nodes[0].ParameterList)
    }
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
        $_.Identifier.Text -in 'PostReleaseType','GameGenre','GameTheme','Platform','PriceModel','AIStrategy','DevPhase','TeamTask' }
}
$fixture = $fixture.Replace('/*CATALOGUE_ENUMS*/', ($declarations -join "`n"))
$fixture = $fixture.Replace('/*MARKETING_LIFETIME*/', (Section $dev 'public int MarketingExtensionMonths' 'public float TotalLifetimeSales'))
# Copy phase signatures as well as their order. Some callbacks capture arguments in a lambda.
$gmMethods = @(DeclaredMethods $gm)
$aiMethods = @(DeclaredMethods $ai)
$month = Method $gmMethods CloseStudioMonth
$phases = [regex]::Matches($month, 'DoMonthPhase\(ModAPI.MonthlyPhase\.(\w+),') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
$real = 'EngineMaintenance','EngineMonthlyTick','ResourceMonthEnd','ServerMonthlyTick','ProfitLogging','CompetitorTick'
$methods = foreach ($phase in $phases) {
    Method $gmMethods "MonthEndPhase_$phase" -PhaseStub:($phase -notin $real)
}
$engineMethods = foreach ($name in 'TickEnginesMonthly','GetEngineTeam','IsEngineTeam') { Method $gmMethods $name }
$fixture = $fixture.Replace('/*PHASES*/', ($phases -join ',')).Replace('/*GAME*/', (($methods + $month + (Method $gmMethods OnMonthEnd) + $engineMethods) -join "`n"))
$fixture = $fixture.Replace('/*WORKING_THIS_MONTH*/', (Method (DeclaredMethods $dev) WorkingThisMonth))
$fixture += "`n" + ((Source StudioCalendar) -replace '(?m)^using [^;]+;', '')
$fixture = $fixture.Replace('/*LEGACY*/', ((Source StudioLegacy) -replace '(?m)^using [^;]+;', ''))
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
$marketMethods = foreach ($name in 'StudioFairPrice','QuarterlyQuote','PayStudioDividend','ApplyStudioTrade','SimulateInterCompanyTrading') {
    Method $aiMethods $name
}
$fixture = $fixture.Replace('/*AI_METHODS*/', ($marketMethods -join "`n"))
$fixture = $fixture.Replace('/*AI_SENTIMENT*/', (Section $ai 'public float MarketSentiment' 'public string MarketPhase'))
$fixture = $fixture.Replace('/*AI_MARKET_CLOSE*/', (Section $ai '// ── 季度财报 + 股市模拟' '// ── 挖角系统'))
$fixture = $fixture.Replace('/*AI_MONTH_COST*/', (Section $ai 'float salary = studio.EmployeeCount' 'if (ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) RenewEngineLicense'))
$fixture = $fixture.Replace('/*AI_RELEASE*/', (Section $ai 'float revenue = info.game.Sales' 'info.studio.Reputation ='))
$fixture = $fixture.Replace('/*AI_QUARTER*/', ((Section $ai 'float qRevenue = 0' 'studio.Money += miscellaneous;') + 'studio.Money += miscellaneous;'))
$fixture += "`n" + ((Source EngineLicense) -replace '(?m)^using [^;]+;', '')
$workMethods = foreach ($name in 'WorkPerMonth','AdvanceDevelopment') { Method (DeclaredMethods (Source GameData)) $name }
$fixture = $fixture.Replace('/*ENGINE_WORK*/', ($workMethods -join "`n")).Replace('/*ENERGY*/', (Method (DeclaredMethods (Source ProjectLeads)) Energy))
Add-Type -TypeDefinition $fixture
[Audit]::Run()
