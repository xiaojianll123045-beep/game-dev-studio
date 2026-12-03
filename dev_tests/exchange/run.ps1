param()
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$tmp=Join-Path ([IO.Path]::GetTempPath()) ('exchange-model-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $tmp
Get-ChildItem (Join-Path $root 'scripts/Exchange*.cs') | Where-Object { $_.Name -notlike 'ExchangeDesk*' } | Copy-Item -Destination $tmp
Copy-Item -LiteralPath (Join-Path $root 'scripts/StudioCalendar.cs') -Destination $tmp
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ModelCases.cs.txt') -Destination (Join-Path $tmp 'Program.cs')
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net9.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>' | Set-Content (Join-Path $tmp 'Model.csproj')
& dotnet run --project (Join-Path $tmp 'Model.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE) {throw "Model regressions failed in $tmp"}
