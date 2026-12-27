[CmdletBinding(DefaultParameterSetName = 'Release')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Stage')]
    [string]$StageContent,
    [Parameter(ParameterSetName = 'Stage')]
    [ValidateSet('supporter_wardrobe', 'supporter_launch_night', 'developer_supporter_basic', 'developer_supporter_deluxe')]
    [string]$SupporterPack,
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

function Copy-ModKitFiles([string]$Source, [string]$Destination) {
    foreach ($file in Get-ChildItem -LiteralPath $Source -File -Recurse) {
        if ($file.Extension -in '.import', '.uid' -and $file.Name -notlike '*.gd.uid') { continue }
        if ($file.Name -match '(?i)\.(glb|gltf|fbx|blend|obj|dae|mesh|scn|pck|zip)(\.|$)' -or $file.Name -eq 'wardrobe.gd') {
            throw "Retired or packed asset in Mod kit: $($file.FullName)"
        }
        $target = Join-Path $Destination $file.FullName.Substring($Source.Length + 1)
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
}

function Copy-ModKitDocs([string]$SourceRoot, [string]$ContentRoot) {
    $parent = (New-Item -ItemType Directory -Path $ContentRoot -Force).FullName
    $target = Join-Path $parent 'mod_docs'
    $sourceDocs = (Resolve-Path -LiteralPath (Join-Path $SourceRoot 'mod_docs')).ProviderPath
    if ($target -eq $sourceDocs -or $parent -eq $sourceDocs -or $parent.StartsWith($sourceDocs + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Mod kit output overlaps source.' }
    $pending = (New-Item -ItemType Directory -Path (Join-Path $parent ('.modkit-' + [guid]::NewGuid().ToString('N')))).FullName
    Copy-ModKitFiles $sourceDocs $pending
    foreach ($name in '04_gameplay_toolkit', '05_total_conversion', '06_studio_content', '07_employee_portraits') {
        Copy-ModKitFiles (Join-Path $SourceRoot "mod_examples/$name") (Join-Path $pending "examples/$name")
    }
    Install-ContentDirectory $pending $target
}

function Install-ContentDirectory([string]$Pending, [string]$Target) {
    $backup = $null
    if (Test-Path -LiteralPath $Target) {
        $old = Get-Item -LiteralPath $Target
        if (!$old.PSIsContainer -or $old.FullName -ne $Target -or ($old.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected content path $Target" }
        $backupRoot = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '备份')).FullName
        $backup = Join-Path $backupRoot ($old.Name + '-' + [guid]::NewGuid().ToString('N'))
        [IO.Directory]::Move($old.FullName, $backup)
        Write-Host "Previous loose content preserved at $backup"
    }
    try { [IO.Directory]::Move($Pending, $Target) }
    catch { if ($backup -and !(Test-Path -LiteralPath $Target)) { [IO.Directory]::Move($backup, $Target) }; throw }
}

function Get-VisualPackFiles([string]$Directory) {
    foreach ($item in Get-ChildItem -Force -LiteralPath $Directory) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link in DLC: $($item.FullName)" }
        if ($item.PSIsContainer) { Get-VisualPackFiles $item.FullName }
        else { $item }
    }
}

function Copy-SupporterPack([string]$Pack, [string]$ContentRoot) {
    $source = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "DLC/$Pack")).ProviderPath
    $target = Join-Path $ContentRoot "DLC/$Pack"
    $target = [IO.Path]::GetFullPath($target)
    $sourcePrefix = $source.TrimEnd([char[]]@('\', '/')) + [IO.Path]::DirectorySeparatorChar
    if ($target -eq $source -or $target.StartsWith($sourcePrefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Output overlaps DLC source." }
    if ($Pack -in 'developer_supporter_basic', 'developer_supporter_deluxe') {
        $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $source 'dlc.json') | ConvertFrom-Json
        if ($manifest.id -cne $Pack -or $manifest.cosmetic_sku -cne $Pack -or $manifest.visual_only -ne $true -or $manifest.entry_script -cne 'scripts/entry.gd') {
            throw "Visual DLC manifest does not match the staged pack: $Pack"
        }
        foreach ($required in 'scripts/entry.gd', 'locales/en.json', 'locales/zh.json') {
            if (!(Test-Path -LiteralPath (Join-Path $source $required) -PathType Leaf)) { throw "Missing visual DLC file: $Pack/$required" }
        }
        $files = @(Get-VisualPackFiles $source)
        $pending = Join-Path ([IO.Path]::GetDirectoryName($target)) ('.' + $Pack + '-' + [guid]::NewGuid().ToString('N'))
        foreach ($file in $files) {
            $destination = Join-Path $pending $file.FullName.Substring($source.Length + 1)
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $destination
        }
        Install-ContentDirectory $pending $target
        return
    }
    $files = @(Get-ChildItem -File -LiteralPath $source -Filter 'dlc*.json')
    $catalog = Get-Item -LiteralPath (Join-Path $source 'catalog_v1.json')
    $files += $catalog
    foreach ($row in (Get-Content -Raw -Encoding UTF8 -LiteralPath $catalog.FullName | ConvertFrom-Json)) {
        if ($row.id -cnotmatch '^[PBD][0-9]{2}$') { throw "Invalid catalog ID $($row.id)" }
        $files += Get-Item -LiteralPath (Join-Path $source "icons/$($row.id).png")
    }
    $pending = Join-Path ([IO.Path]::GetDirectoryName($target)) ('.' + $Pack + '-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory((Join-Path $pending 'icons')) | Out-Null
    foreach ($file in $files) { Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $pending $file.FullName.Substring($source.Length + 1)) }
    Install-ContentDirectory $pending $target
}

. (Join-Path $PSScriptRoot 'packaging/base-data.ps1')

if ($PSCmdlet.ParameterSetName -eq 'Stage') {
    $destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($StageContent)
    if ($SupporterPack) { Copy-SupporterPack $SupporterPack $destination }
    else {
        Copy-BaseGameData $PSScriptRoot $destination
        Copy-ModKitDocs $PSScriptRoot $destination
    }
    return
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
        $version = [regex]::Match($projectText, '(?m)^config/version="([0-9]+(?:\.[0-9]+){0,3}|[0-9]+\.[0-9]+\.[0-9]+beta[0-9]+)"\s*$')
        if (-not $version.Success) { throw 'Set config/version to a numeric version with an optional beta number before releasing.' }
        & (Join-Path $PSScriptRoot 'set_version.ps1') -ver $version.Groups[1].Value -cfg (Join-Path $source 'export_presets.cfg')

        # Package authored sample files before the editor generates import metadata.
        Copy-ModKitDocs $source $content

        # The editor imports against the Debug assembly. Export publishes its own Release assembly.
        Invoke-Checked dotnet @('build', (Join-Path $source 'GameTycoon.csproj'), '--configuration', 'Debug')
        Invoke-Checked $GodotPath @('--headless', '--path', $source, '--editor', '--import')
        & (Join-Path $source 'package-loose.ps1') -SourceRoot $source -ContentRoot $content -GodotPath $GodotPath -Scratch $runPath
        Copy-BaseGameData $source $content
        Copy-Item -LiteralPath (Join-Path $source 'MUSIC-NOTICES.txt') -Destination $content
        foreach ($file in @('GameTycoon.exe', 'data\GameTycoon.exe', 'data\project.binary', 'data\steam_api64.dll', 'data\steam_appid.txt', 'data\data_GameTycoon_windows_x86_64\GameTycoon.dll')) {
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
