[CmdletBinding(DefaultParameterSetName='Run')]
param(
    [Parameter(ParameterSetName='Run', Position=0, ValueFromRemainingArguments=$true)]
    [string[]] $CommandArgs = @('commands'),
    [Parameter(ParameterSetName='Run')] [int] $GamePid,
    [Parameter(ParameterSetName='List', Mandatory=$true)] [switch] $List
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8
$pipe = $reader = $writer = $null
$requestId = [Guid]::NewGuid().ToString('N')
try {
    if (!$GamePid) {
        $instances = @([IO.Directory]::GetFiles('\\.\pipe\') | ForEach-Object {
            if ($_ -match '\\GameTycoon\.Console\.(\d+)$') { [int]$Matches[1] }
        })
        if ($List) { ConvertTo-Json -Compress -InputObject @{instances=$instances}; exit 0 }
        if ($instances.Count -eq 0) { throw 'Open F10 and enter bridge on, or launch the game with -- --game-console.' }
        if ($instances.Count -gt 1) { throw 'Multiple games found. Use -List, then -GamePid <PID>.' }
        $GamePid = $instances[0]
    }
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "GameTycoon.Console.$GamePid", [IO.Pipes.PipeDirection]::InOut,
        [IO.Pipes.PipeOptions]::Asynchronous, [Security.Principal.TokenImpersonationLevel]::Identification)
    $pipe.Connect(3000)
    $writer = [IO.StreamWriter]::new($pipe, $utf8, 1024, $true)
    $reader = [IO.StreamReader]::new($pipe, $utf8, $false, 1024, $true)
    $line = ConvertTo-Json -Compress -InputObject @{v=1;id=$requestId;args=@($CommandArgs)}
    if ($utf8.GetByteCount($line) + 1 -gt 8192) { throw 'Request exceeds 8192 bytes.' }
    $writer.NewLine = "`n"
    $writer.WriteLine($line)
    $writer.Flush()
    $pending = $reader.ReadLineAsync()
    if (!$pending.Wait(16000)) { throw 'Timed out waiting for the game. Check its state before retrying a change.' }
    $line = $pending.GetAwaiter().GetResult()
    if (!$line) { throw 'Game disconnected before replying. Check its state before retrying a change.' }
    $reply = ConvertFrom-Json -InputObject $line
    if ($reply.id -cne $requestId -or $reply.v -ne 1) { throw 'Unexpected console response.' }
    Write-Output $line
    if (!$reply.ok) { exit 1 }
    exit 0
} catch {
    ConvertTo-Json -Compress -InputObject @{v=1;id=$requestId;ok=$false;code='transport_error';output=@($_.Exception.Message);data=$null}
    exit 2
} finally {
    if ($reader) { $reader.Dispose() }
    if ($writer) { $writer.Dispose() }
    if ($pipe) { $pipe.Dispose() }
}
