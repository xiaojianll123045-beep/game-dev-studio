param([string]$ver, [string]$cfg)

$cfgPath = (Resolve-Path -LiteralPath $cfg -ErrorAction Stop).ProviderPath
$windowsVersion = $ver
if ($ver -match '^([0-9]+\.[0-9]+\.[0-9]+)beta([0-9]+)$') {
    # Windows stores four numeric components. Preserve the display label in project.godot.
    $windowsVersion = "$($Matches[1]).$($Matches[2])"
}
$contents = [IO.File]::ReadAllText($cfgPath)
$contents = $contents -replace '(?<=file_version=").*?(?=")', $windowsVersion
$contents = $contents -replace '(?<=product_version=").*?(?=")', $windowsVersion
[IO.File]::WriteAllText($cfgPath, $contents)
