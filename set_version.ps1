param([string]$ver, [string]$cfg)

$cfgPath = (Resolve-Path -LiteralPath $cfg -ErrorAction Stop).ProviderPath
$contents = [IO.File]::ReadAllText($cfgPath)
$contents = $contents -replace '(?<=file_version=").*?(?=")', $ver
$contents = $contents -replace '(?<=product_version=").*?(?=")', $ver
[IO.File]::WriteAllText($cfgPath, $contents)
