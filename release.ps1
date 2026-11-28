[CmdletBinding(DefaultParameterSetName = 'Release')]
param(
    [Parameter(Mandatory, ParameterSetName = 'BuildOnly')]
    [switch]$BuildOnly,
    [Parameter(Mandatory, ParameterSetName = 'GitHubOnly')]
    [switch]$GitHubOnly,
    [Parameter(ParameterSetName = 'Release')]
    [Parameter(ParameterSetName = 'GitHubOnly')]
    [string]$CommitMessage,
    [string]$GodotPath = $env:GDS_GODOT_PATH,
    [string]$SteamCmdPath = $env:GDS_STEAMCMD_PATH,
    [string]$SteamAccount = $env:GDS_STEAM_ACCOUNT
)

$ErrorActionPreference = 'Stop'
$branch = 'master'
$appId = '4960250'
$depotId = '4960251'
$releaseRoot = Join-Path $env:LOCALAPPDATA 'GameDeveloperStudio\Release'
$accountFile = Join-Path $releaseRoot 'steam-account.txt'

function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$([IO.Path]::GetFileName($Program)) failed (exit $LASTEXITCODE)."
    }
}

function Copy-ModKitDocs([string]$SourceRoot, [string]$ContentRoot) {
    Copy-Item -LiteralPath (Join-Path $SourceRoot 'mod_docs') -Destination $ContentRoot -Recurse
    $examples = New-Item -ItemType Directory -Path (Join-Path $ContentRoot 'mod_docs/examples') -Force
    foreach ($name in '04_gameplay_toolkit', '05_total_conversion', '06_studio_content') {
        Copy-Item -LiteralPath (Join-Path $SourceRoot "mod_examples/$name") -Destination $examples.FullName -Recurse
    }
}

function Find-Godot {
    $command = Get-Command 'godot-mono.exe' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Packages') `
        -Filter 'Godot_v4.7*_mono_win64_console.exe' -File -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}

function Find-SteamCmd {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $installations = Get-ChildItem -LiteralPath $desktop -Directory -Filter 'steamworks_sdk*' |
        ForEach-Object { Join-Path $_.FullName 'sdk\tools\ContentBuilder\builder\steamcmd.exe' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
    $cached = $installations | ForEach-Object {
        Get-Item -LiteralPath (Join-Path (Split-Path -Parent $_) 'config\config.vdf') -ErrorAction SilentlyContinue
    } | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if ($cached) { return (Join-Path $cached.Directory.Parent.FullName 'steamcmd.exe') }
    $command = Get-Command 'steamcmd.exe' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $installations | Select-Object -First 1
}

Push-Location -LiteralPath $PSScriptRoot
try {
    if (-not $BuildOnly) {
        $currentBranch = Invoke-Checked git @('branch', '--show-current')
        if ($currentBranch -ne $branch) { throw "Switch to $branch before releasing." }

        $staged = Invoke-Checked git @('diff', '--cached', '--name-only')
        if ($staged) {
            Invoke-Checked git @('diff', '--cached', '--stat')
            if ([string]::IsNullOrWhiteSpace($CommitMessage)) {
                $CommitMessage = Read-Host 'Commit message for the staged files'
            }
            if ([string]::IsNullOrWhiteSpace($CommitMessage)) { throw 'A commit message is required.' }
            Invoke-Checked git @('commit', '-m', $CommitMessage)
        }
    }

    $commit = Invoke-Checked git @('rev-parse', '--verify', 'HEAD')
    $refspec = "${commit}:refs/heads/$branch"
    Write-Host "Source commit $commit"
    if ($GitHubOnly) {
        Invoke-Checked git @('push', 'origin', $refspec)
        return
    }
    if (-not $BuildOnly) {
        if (Invoke-Checked git @('diff', '--name-only', '--', '.', ':(exclude)发行素材')) {
            Write-Warning 'The export uses the commit shown above. Unstaged changes are excluded.'
        }
        Invoke-Checked git @('push', '--dry-run', 'origin', $refspec)
    }

    if (-not $GodotPath) { $GodotPath = Find-Godot }
    if (-not $GodotPath -or -not (Test-Path -LiteralPath $GodotPath -PathType Leaf)) {
        throw 'Godot 4.7 Mono console was not found. Use -GodotPath or GDS_GODOT_PATH.'
    }
    $GodotPath = (Resolve-Path -LiteralPath $GodotPath).ProviderPath
    if (-not $BuildOnly) {
        if (-not $SteamCmdPath) { $SteamCmdPath = Find-SteamCmd }
        if (-not $SteamCmdPath -or -not (Test-Path -LiteralPath $SteamCmdPath -PathType Leaf)) {
            throw 'SteamCMD was not found. Use -SteamCmdPath or GDS_STEAMCMD_PATH.'
        }
        $SteamCmdPath = (Resolve-Path -LiteralPath $SteamCmdPath).ProviderPath
        if (-not $SteamAccount -and (Test-Path -LiteralPath $accountFile -PathType Leaf)) {
            $SteamAccount = [IO.File]::ReadAllText($accountFile).Trim()
        }
        if (-not $SteamAccount) { $SteamAccount = (Read-Host 'Steam account login name (no password)').Trim() }
        if ($SteamAccount -notmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]*$') { throw 'Invalid Steam account name.' }
    }

    $shortCommit = $commit.Substring(0, 12)
    $runName = '{0}-{1:yyyyMMdd-HHmmss}-{2}' -f $shortCommit, (Get-Date), $PID
    $runPath = Join-Path $releaseRoot $runName
    $source = Join-Path $runPath 'source'
    $content = Join-Path $runPath 'content'
    $output = Join-Path $runPath 'output'
    $sourceArchive = Join-Path $runPath 'source.zip'
    New-Item -ItemType Directory -Path $source, $content, $output | Out-Null
    Write-Host "Release directory $runPath"

    try {
        # Export only the selected commit, excluding store screenshots and marketing assets.
        Invoke-Checked git @('archive', '--format=zip', "--output=$sourceArchive", $commit, '--', '.', ':(exclude)发行素材')
        Expand-Archive -LiteralPath $sourceArchive -DestinationPath $source
        Remove-Item -LiteralPath $sourceArchive

        $projectText = [IO.File]::ReadAllText((Join-Path $source 'project.godot'))
        $version = [regex]::Match($projectText, '(?m)^config/version="([0-9]+(?:\.[0-9]+){0,3})"\s*$')
        if (-not $version.Success) { throw 'Set a numeric config/version in project.godot before releasing.' }
        & (Join-Path $PSScriptRoot 'set_version.ps1') -ver $version.Groups[1].Value -cfg (Join-Path $source 'export_presets.cfg')

        # Package authored sample files before the editor generates import metadata.
        Copy-ModKitDocs $source $content

        # The editor imports against the Debug assembly. Export publishes its own Release assembly.
        Invoke-Checked dotnet @('build', (Join-Path $source 'GameTycoon.csproj'), '--configuration', 'Debug')
        Invoke-Checked $GodotPath @('--headless', '--path', $source, '--editor', '--import')
        Invoke-Checked $GodotPath @('--headless', '--path', $source, '--export-release', 'Windows Desktop', (Join-Path $content 'GameTycoon.exe'))

        Copy-Item -LiteralPath (Join-Path $source 'SteamLibs\steam_api64.dll'), (Join-Path $source 'MUSIC-NOTICES.txt') -Destination $content
        foreach ($file in @('GameTycoon.exe', 'GameTycoon.pck', 'data_GameTycoon_windows_x86_64\GameTycoon.dll')) {
            if (-not (Test-Path -LiteralPath (Join-Path $content $file) -PathType Leaf)) {
                throw "The export is missing $file."
            }
        }
    } finally {
        $resolvedRun = (Resolve-Path -LiteralPath $runPath).ProviderPath
        $resolvedSource = (Resolve-Path -LiteralPath $source).ProviderPath
        if ($resolvedSource -eq (Join-Path $resolvedRun 'source')) {
            Remove-Item -LiteralPath $resolvedSource -Recurse -Force
        }
    }

    $appVdf = Join-Path $runPath "app_$appId.vdf"
    $depotVdf = "depot_$depotId.vdf"
    $appBuild = @"
"AppBuild"
{
    "AppID" "$appId"
    "Desc" "Windows $shortCommit v$($version.Groups[1].Value)"
    "ContentRoot" "$content"
    "BuildOutput" "$output"
    "Depots" { "$depotId" "$depotVdf" }
}
"@
    $depotBuild = @"
"DepotBuild"
{
    "DepotID" "$depotId"
    "FileMapping" { "LocalPath" "*" "DepotPath" "." "Recursive" "1" }
}
"@
    [IO.File]::WriteAllText($appVdf, $appBuild)
    [IO.File]::WriteAllText((Join-Path $runPath $depotVdf), $depotBuild)

    if ($BuildOnly) {
        Write-Host "Windows package ready for inspection at $content"
        return
    }

    $uploadLog = Join-Path $runPath 'steam-upload.log'
    $uploadError = Join-Path $runPath 'steam-upload.err'
    $emptyInput = Join-Path $runPath 'empty.in'
    [IO.File]::WriteAllText($emptyInput, '')
    Write-Host "Uploading to SteamPipe. Progress log $uploadLog"
    $steamProcess = Start-Process -FilePath $SteamCmdPath -WorkingDirectory (Split-Path -Parent $SteamCmdPath) `
        -ArgumentList @('+login', $SteamAccount, '+run_app_build', ('"{0}"' -f $appVdf), '+quit') `
        -NoNewWindow -Wait -PassThru -RedirectStandardInput $emptyInput `
        -RedirectStandardOutput $uploadLog -RedirectStandardError $uploadError
    $success = Select-String -LiteralPath $uploadLog -Pattern "Successfully finished AppID $appId build \(BuildID (\d+)\)" | Select-Object -Last 1
    if ($steamProcess.ExitCode -ne 0 -or -not $success) {
        throw "SteamPipe upload was not confirmed. Inspect $uploadLog and $uploadError. If login failed, sign in interactively with the same SteamCMD, then retry."
    }

    $buildId = $success.Matches[0].Groups[1].Value
    @("Steam AppID $appId", "Steam DepotID $depotId", "Steam BuildID $buildId", "Git commit $commit") |
        Set-Content -LiteralPath (Join-Path $runPath 'release.txt') -Encoding Ascii
    [IO.File]::WriteAllText($accountFile, $SteamAccount)
    Write-Host "Steam upload complete. BuildID $buildId. Select this build in Steamworks when ready."
    Write-Host 'Pushing the source to GitHub. If the push fails, rerun with -GitHubOnly.'
    Invoke-Checked git @('push', 'origin', $refspec)
} finally {
    Pop-Location
}
