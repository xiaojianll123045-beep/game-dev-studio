param([string]$Engine, [string]$Project, [string]$Client)
$ErrorActionPreference = 'Stop'
$log = Join-Path $Project 'console-session.log'
$game = Start-Process -FilePath $Engine -WindowStyle Hidden -PassThru -ArgumentList "--headless --path `"$Project`" --log-file `"$log`""
function Wait-ForLog($pattern) {
    $until = [DateTime]::UtcNow.AddSeconds(30)
    do {
        if (Test-Path -LiteralPath $log) {
            $match = Select-String -LiteralPath $log -Pattern $pattern | Select-Object -Last 1
            if ($match) { return $match }
        }
        if ($game.HasExited) { throw "Game exited early. See $log" }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $until)
    throw "Missing $pattern. See $log"
}
function Query([string[]]$Tokens, [string]$Expected='ok') {
    $line = & $Client -GamePid $gameId -CommandArgs $Tokens
    $reply = $line | ConvertFrom-Json
    if ($reply.code -ne $Expected -or $reply.ok -ne ($Expected -eq 'ok')) { throw "Unexpected reply to [$Tokens], expected [$Expected] : $line" }
    return $reply
}
try {
    $gameId = [int](Wait-ForLog '^CONSOLE READY (\d+)').Matches[0].Groups[1].Value
    if ((& $Client -List | ConvertFrom-Json).instances -notcontains $gameId) { throw 'Discovery failed' }
    # A client may close before sending a command. The following client must still connect.
    $shortClient = [IO.Pipes.NamedPipeClientStream]::new('.', "GameTycoon.Console.$gameId", [IO.Pipes.PipeDirection]::InOut)
    try { $shortClient.Connect(3000) } finally { $shortClient.Dispose() }
    $titleVersion = (Query version).data
    $catalog = (Query commands).data
    if ($catalog.name -notcontains 'errors' -or $catalog.name -notcontains 'modkit') { throw 'Incomplete catalog' }
    if ((Query @('errors','error','50')).data.message -notcontains 'console fixture error') { throw 'Engine error missing' }
    $warnings = (Query @('errors','warning','50')).data
    if ($warnings.message -notcontains 'console fixture warning' -or $warnings.level -contains 'error') { throw 'Invalid warning filter' }
    $null = Query @('bridge','off') local_only
    $null = Query fake_command unknown_command
    $null = Query money no_studio
    $null = New-Item -Type File -Path (Join-Path $Project 'start.fixture')
    $null = Wait-ForLog '^CONSOLE STUDIO'
    if ((Query version).output -ne 'fixture version') { throw 'Mod override unavailable in studio' }
    $projects = Query projects
    if ($projects.data.name -contains 'Completed fixture game' -or $projects.data.name -notcontains 'Active fixture game' -or ($projects.output -join ' ') -match 'Completed fixture game') { throw 'Active project list includes a released game or misses active work' }
    $null = Query @('money','oops') invalid_args
    if ((Query @('fixture_echo','hello world','测试')).output -ne 'hello world|测试') { throw 'Mod command arguments or Unicode output lost' }
    $null = Query @('money','123456')
    if ((Query status).data.money -ne 123456) { throw 'Money change failed' }
    if ((Query @('modkit','count','employee')).data -lt 1) { throw 'Model unavailable' }
    $null = Query @('modkit','set','employee','0','Satisfaction','101') write_rejected
    $null = Query @('modkit','set','employee','0','Satisfaction','77')
    if ((Query @('modkit','get','employee','0','Satisfaction')).data -ne 77) { throw 'Model read/write failed' }
    $null = Query @('save','0') invalid_args
    $null = Query @('load','4') load_failed
    $null = Query @('save','5')
    $null = Query @('money','98765')
    $null = Query @('load','5')
    if ((Query status).data.money -ne 123456) { throw 'Save/load failed' }
    $null = Query fixture_menu
    Start-Sleep -Milliseconds 300
    $null = Query status no_studio
    $null = Query fixture_echo unknown_command
    if ((Query version).data -ne $titleVersion) { throw 'Leaving the studio lost the built-in version command' }
    $null = New-Item -Type File -Path (Join-Path $Project 'stop.fixture')
    if (!$game.WaitForExit(10000) -or $game.ExitCode) { throw 'Game did not exit cleanly' }
    if ((& $Client -List | ConvertFrom-Json).instances -contains $gameId) { throw 'Leaked pipe' }
    $restartLog = Join-Path $Project 'sandbox-restart.log'
    $restart = Start-Process -FilePath $Engine -WindowStyle Hidden -PassThru `
        -ArgumentList "--headless --path `"$Project`" --log-file `"$restartLog`" --quit-after 180"
    try {
        if (!$restart.WaitForExit(10000) -or $restart.ExitCode -or !(Select-String -LiteralPath $restartLog -Quiet -Pattern '^SANDBOX RESTART PASS$')) {
            throw "Sandbox restart check failed. See $restartLog"
        }
    } finally { if (!$restart.HasExited) { $restart.Kill($true) } }
    Write-Host "CONSOLE PASS ($log)"
    Write-Host "SANDBOX RESTART PASS ($restartLog)"
} finally { if (!$game.HasExited) { $game.Kill($true) } }
