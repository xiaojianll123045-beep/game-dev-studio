param([string]$ver, [string]$cfg)
$c = Get-Content $cfg -Raw
$c = $c -replace '(?<=file_version=").*?(?=")', $ver
$c = $c -replace '(?<=product_version=").*?(?=")', $ver
Set-Content $cfg $c -NoNewLine
