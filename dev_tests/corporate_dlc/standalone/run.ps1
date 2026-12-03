param([string]$Godot)
$ErrorActionPreference = 'Stop'
if (!$Godot) {
    foreach ($name in 'Godot_v4.7-stable_win64_console.exe','godot4','godot','Godot_v4.7-stable_mono_win64_console.exe') {
        $command = Get-Command $name -ErrorAction SilentlyContinue
        if ($command) { $Godot = $command.Source; break }
    }
}
if (!$Godot) { throw 'Pass the Godot 4 executable with -Godot.' }
$package = (Resolve-Path (Join-Path $PSScriptRoot '../../../DLC/company_governance')).Path
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('governance-standalone-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'empty project'
$install = Join-Path $scratch 'loose packages'
$null = New-Item -ItemType Directory -Path $project, $install
$original = Join-Path $install 'governance'
$tuned = Join-Path $install 'custom governance'
Copy-Item -LiteralPath $package -Destination $original -Recurse
Copy-Item -LiteralPath $package -Destination $tuned -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'scenarios.gd.txt') -Destination (Join-Path $project 'scenarios.gd')
[IO.File]::WriteAllText((Join-Path $project 'project.godot'), "config_version=5`n[application]`nconfig/name=`"Governance standalone`"`n[rendering]`nrenderer/rendering_method=`"gl_compatibility`"`n")
# A partial loose config proves the actual model reads from its own install directory.
[IO.File]::WriteAllText((Join-Path $tuned 'balance.json'), @"
{"limits":{"studios":1},"incorporation_fee":17111,"monthly_cost_per_employee":4111,
 "structures":{"group":{"authority":78901,"reserve":7}},"department_budgets":{"quality":2222},
 "release":{"base_score":55,"quality_points":10,"base_demand":2222,"cost_divisor":8,"reference_score":80,"score_exponent":2},
 "payout_percent":21,"board_threshold":345678,"projects":{"indie":{"cost":65432,"months":2,"price":49,"scale":0.42},"premium":{"months":0}}}
"@)
$log = Join-Path $scratch 'standalone.log'
& $Godot --headless --path $project --log-file $log --quit-after 180 --script res://scenarios.gd -- $original $tuned
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $log) -or
    (Select-String -LiteralPath $log -Quiet -Pattern '^SCRIPT ERROR:|^ERROR:') -or
    !(Select-String -LiteralPath $log -Quiet -SimpleMatch 'GOVERNANCE STANDALONE PASS')) {
    throw "Standalone scenarios failed. See $log"
}
