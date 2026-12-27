function Copy-BaseGameData([string]$SourceRoot, [string]$ContentRoot) {
    $baseFiles = @(
        'data\fix_f04_market.json'
        'data\fix_f12_os.json'
        'data\economy\atlas.json'
        'data\economy\source\06_历史市场.csv'
        'data\economy\source\01_经济体主表_56样本.csv'
        'data\economy\source\02_经济体用户规模与三阶层付费能力_1960-2030.csv'
        'data\economy\source\03_市场开放度与制度环境_1960-2030.csv'
        'data\economy\source\04_双边贸易政策与出口管制_1960-2030.csv'
        'data\economy\source\05_贸易集团成员时间表_1960-2030.csv'
    )
    foreach ($relative in $baseFiles) {
        $src = Join-Path $SourceRoot $relative
        $dst = Join-Path $ContentRoot $relative
        if (-not (Test-Path -LiteralPath $src -PathType Leaf) -or (Get-Item -LiteralPath $src).Length -eq 0) {
            throw "Missing or empty base game file: $src"
        }
        $expected = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst)) | Out-Null
        [IO.File]::Copy($src, $dst, $true)
        if ((Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash -ne $expected) {
            throw "Base game file verification failed: $dst"
        }
    }
}
