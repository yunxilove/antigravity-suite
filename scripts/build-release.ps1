#requires -Version 5.1
<#
.SYNOPSIS
    Builds the Antigravity Suite release archive.

.DESCRIPTION
    Fetches (unless -SkipFetch), publishes the launcher as a self-contained
    win-x64 single file, assembles a clean AntigravitySuite staging folder,
    creates dist\AntigravitySuite-win-x64-v<Version>.zip and
    dist\SHA256SUMS.txt.

    -DeployLocal additionally copies the build to C:\AntigravitySuite and
    ensures %LOCALAPPDATA%\obsidian-prism is a junction to the suite's prism
    directory, migrating existing config.json and wallpapers safely.

.PARAMETER SelfContained
    Defaults to $true. Pass -SelfContained:$false for a framework-dependent
    build.

.PARAMETER ImportProxyConfig
    Optional path to a proxy config.json to install into
    C:\AntigravitySuite\cn\proxy_config\config.json. Requires -DeployLocal.
#>
[CmdletBinding()]
param(
    [string]$UpstreamDir = 'upstream',
    [string]$DistDir = 'dist',
    [string]$Version = '1.0.1',
    [switch]$SkipFetch,
    [bool]$SelfContained = $true,
    [switch]$DeployLocal,
    [string]$ImportProxyConfig,
    [string]$LocalDeployDir = 'C:\AntigravitySuite'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

Add-Type -AssemblyName System.IO.Compression | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem | Out-Null

function Write-Section {
    param([string]$Message)
    Write-Host ''
    Write-Host ('==> ' + $Message) -ForegroundColor Cyan
}

function Get-AbsolutePath {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$BasePath
    )

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $BasePath $Path))
}

function Get-NormalizedPath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $null
    }

    $value = $Path.Trim()
    if ($value.StartsWith('\\?\')) {
        $value = $value.Substring(4)
    }
    try {
        $value = [System.IO.Path]::GetFullPath($value)
    }
    catch {
        # Keep the original value for comparison if it cannot be normalized.
    }

    $trimChars = [char[]]@([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    return $value.TrimEnd($trimChars)
}

function Test-SamePath {
    param([string]$Left, [string]$Right)

    $leftPath = Get-NormalizedPath -Path $Left
    $rightPath = Get-NormalizedPath -Path $Right
    if ([string]::IsNullOrWhiteSpace($leftPath) -or [string]::IsNullOrWhiteSpace($rightPath)) {
        return $false
    }

    return ($leftPath -ieq $rightPath)
}

function Get-Sha256 {
    param([Parameter(Mandatory = $true)][string]$Path)

    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Write-Utf8NoBom {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Content
    )

    $parent = Split-Path -Parent $Path
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }

    $encoding = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Content, $encoding)
}

function Copy-Tree {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw ('Source directory does not exist: ' + $Source)
    }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null

    $items = @(Get-ChildItem -LiteralPath $Source -Force)
    foreach ($item in $items) {
        $target = Join-Path $Destination $item.Name
        if ($item.PSIsContainer) {
            Copy-Tree -Source $item.FullName -Destination $target
        }
        else {
            Copy-Item -LiteralPath $item.FullName -Destination $target -Force
        }
    }
}

function New-ZipFromDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDirectory,
        [Parameter(Mandatory = $true)][string]$DestinationPath,
        [Parameter(Mandatory = $true)][string]$EntryRoot
    )

    $sourceFull = [System.IO.Path]::GetFullPath($SourceDirectory).TrimEnd([char[]]@('\', '/'))
    if (Test-Path -LiteralPath $DestinationPath) {
        Remove-Item -LiteralPath $DestinationPath -Force
    }

    # ZipFile.CreateFromDirectory emits backslash separators on .NET Framework
    # (Windows PowerShell 5.1), which many unzip tools reject. Build the archive
    # manually so every entry uses forward slashes on all hosts.
    $fileStream = [System.IO.File]::Open($DestinationPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write)
    try {
        $archive = [System.IO.Compression.ZipArchive]::new($fileStream, [System.IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            $files = @(Get-ChildItem -LiteralPath $sourceFull -Recurse -Force | Where-Object { -not $_.PSIsContainer })
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($sourceFull.Length).TrimStart([char[]]@('\', '/')) -replace '\\', '/'
                $entryName = $EntryRoot.TrimEnd([char[]]@('/')) + '/' + $relative
                $entry = $archive.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
                $entryStream = $entry.Open()
                try {
                    $input = [System.IO.File]::OpenRead($file.FullName)
                    try {
                        $input.CopyTo($entryStream)
                    }
                    finally {
                        $input.Dispose()
                    }
                }
                finally {
                    $entryStream.Dispose()
                }
            }
        }
        finally {
            $archive.Dispose()
        }
    }
    finally {
        $fileStream.Dispose()
    }
}

function Normalize-Version {
    param([Parameter(Mandatory = $true)][string]$Value)

    $normalized = $Value.Trim()
    if ($normalized -match '^[vV]') {
        $normalized = $normalized.Substring(1)
    }
    if ($normalized -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
        throw ('Invalid version "{0}". Use a numeric version such as 1.0.0; a leading "v" is allowed.' -f $Value)
    }

    return $normalized
}

function Assert-File {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Description
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw ('Missing {0}: {1}' -f $Description, $Path)
    }
}

function Test-IsReparsePoint {
    param($Item)

    return (($Item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)
}

function Get-LinkTargetPath {
    param([Parameter(Mandatory = $true)][string]$LinkPath)

    $item = Get-Item -LiteralPath $LinkPath -Force
    $target = $null
    if ($item.PSObject.Properties['Target']) {
        $targetValue = $item.Target
        if ($targetValue -is [array]) {
            $targetValue = $targetValue[0]
        }
        if (-not [string]::IsNullOrWhiteSpace([string]$targetValue)) {
            $target = [string]$targetValue
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($target)) {
        if (-not [System.IO.Path]::IsPathRooted($target)) {
            $target = Join-Path (Split-Path -Parent $LinkPath) $target
        }
        return Get-NormalizedPath -Path $target
    }

    try {
        return Get-NormalizedPath -Path (Resolve-Path -LiteralPath $LinkPath).Path
    }
    catch {
        return $null
    }
}

function New-DirectoryJunction {
    param(
        [Parameter(Mandatory = $true)][string]$LinkPath,
        [Parameter(Mandatory = $true)][string]$TargetPath
    )

    $parent = Split-Path -Parent $LinkPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }

    $firstError = $null
    try {
        New-Item -ItemType Junction -Path $LinkPath -Target $TargetPath -ErrorAction Stop | Out-Null
    }
    catch {
        $firstError = $_
        $safeLink = $LinkPath.Replace('"', '""')
        $safeTarget = $TargetPath.Replace('"', '""')
        $commandLine = 'mklink /J "{0}" "{1}"' -f $safeLink, $safeTarget
        & cmd.exe /d /c $commandLine | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw ('Failed to create junction {0} -> {1}: {2}' -f $LinkPath, $TargetPath, $firstError.Exception.Message)
        }
    }

    $created = Get-Item -LiteralPath $LinkPath -Force
    if (-not (Test-IsReparsePoint -Item $created)) {
        throw ('A junction was not created at ' + $LinkPath)
    }
}

function Ensure-PrismJunction {
    param(
        [Parameter(Mandatory = $true)][string]$LinkPath,
        [Parameter(Mandatory = $true)][string]$TargetPath
    )

    $targetFull = [System.IO.Path]::GetFullPath($TargetPath)
    New-Item -ItemType Directory -Force -Path $targetFull | Out-Null

    if (Test-SamePath -Left $LinkPath -Right $targetFull) {
        return
    }

    if (Test-Path -LiteralPath $LinkPath) {
        $linkItem = Get-Item -LiteralPath $LinkPath -Force

        if (Test-IsReparsePoint -Item $linkItem) {
            $actualTarget = Get-LinkTargetPath -LinkPath $LinkPath
            if (Test-SamePath -Left $actualTarget -Right $targetFull) {
                Write-Host ('    Prism junction already points to ' + $targetFull)
                return
            }

            throw ('{0} is a reparse point to "{1}", not to "{2}". Refusing to repoint it automatically.' -f $LinkPath, $actualTarget, $targetFull)
        }

        if (-not $linkItem.PSIsContainer) {
            throw ($LinkPath + ' exists and is not a directory.')
        }

        Write-Host ('    Migrating ' + $LinkPath + ' into ' + $targetFull)
        Get-Process -Name 'obsidian-prism-watcher' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

        $stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
        $backupRoot = Join-Path $targetFull ('.migration-backup-' + $stamp)
        $sourceConfig = Join-Path $LinkPath 'config.json'
        $targetConfig = Join-Path $targetFull 'config.json'
        $sourceWallpapers = Join-Path $LinkPath 'wallpapers'
        $targetWallpapers = Join-Path $targetFull 'wallpapers'

        if ((Test-Path -LiteralPath $sourceConfig -PathType Leaf) -and (Test-Path -LiteralPath $targetConfig -PathType Leaf)) {
            New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
            Copy-Item -LiteralPath $targetConfig -Destination (Join-Path $backupRoot 'config.json') -Force
            Write-Host ('    Backed up existing target config.json to ' + $backupRoot)
        }

        if ((Test-Path -LiteralPath $sourceWallpapers -PathType Container) -and (Test-Path -LiteralPath $targetWallpapers -PathType Container)) {
            $backupWallpapers = Join-Path $backupRoot 'wallpapers'
            New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
            Copy-Tree -Source $targetWallpapers -Destination $backupWallpapers
            Write-Host ('    Backed up existing target wallpapers to ' + $backupRoot)
        }

        # Copy the live LocalAppData content over the freshly deployed prism
        # folder. Conflicting target config/wallpapers were backed up above.
        Copy-Tree -Source $LinkPath -Destination $targetFull

        if ((Test-Path -LiteralPath $sourceConfig -PathType Leaf) -and -not (Test-Path -LiteralPath $targetConfig -PathType Leaf)) {
            throw 'Migration verification failed: config.json was not copied to the prism target.'
        }
        if ((Test-Path -LiteralPath $sourceWallpapers -PathType Container) -and -not (Test-Path -LiteralPath $targetWallpapers -PathType Container)) {
            throw 'Migration verification failed: wallpapers were not copied to the prism target.'
        }

        Remove-Item -LiteralPath $LinkPath -Recurse -Force
    }

    New-DirectoryJunction -LinkPath $LinkPath -TargetPath $targetFull
    Write-Host ('    Linked ' + $LinkPath + ' -> ' + $targetFull)
}

$originalLocation = (Get-Location).Path
$scriptDirectory = $PSScriptRoot
$repoRoot = Split-Path -Parent $scriptDirectory
$projectPath = Join-Path $repoRoot 'src\AntigravityLauncher\AntigravityLauncher.csproj'
$importConfigFull = $null

$Version = Normalize-Version -Value $Version
if ($Version -notmatch '^\d') {
    throw 'Version normalization failed.'
}

if (-not [string]::IsNullOrWhiteSpace($ImportProxyConfig)) {
    if (-not $DeployLocal) {
        throw '-ImportProxyConfig requires -DeployLocal.'
    }
    $importConfigFull = Get-AbsolutePath -Path $ImportProxyConfig -BasePath $originalLocation
    Assert-File -Path $importConfigFull -Description 'proxy config to import'
    try {
        Get-Content -LiteralPath $importConfigFull -Raw | ConvertFrom-Json | Out-Null
    }
    catch {
        throw ('Imported proxy config is not valid JSON: ' + $_.Exception.Message)
    }
}

$workRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('antigravity-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $workRoot | Out-Null

Push-Location $repoRoot
try {
    Write-Host 'Antigravity Suite release build'
    Write-Host ('  Repo:    ' + $repoRoot)
    Write-Host ('  Version: ' + $Version)
    Write-Host ('  Mode:    ' + $(if ($SelfContained) { 'self-contained' } else { 'framework-dependent' }))

    if (-not $SkipFetch) {
        Write-Section 'Fetching upstream components'
        $fetchScript = Join-Path $scriptDirectory 'fetch-upstream.ps1'
        Assert-File -Path $fetchScript -Description 'fetch script'
        & $fetchScript -OutputDir $UpstreamDir
    }
    else {
        Write-Section 'Skipping upstream fetch (-SkipFetch)'
    }

    $upstreamRoot = Get-AbsolutePath -Path $UpstreamDir -BasePath $repoRoot
    $requiredUpstreamFiles = @(
        'upstream-versions.json',
        'runtime\node.exe',
        'cn\localization_engine.js',
        'cn\proxy_config\version.dll',
        'cn\proxy_config\antigravity-proxy.vsix',
        'cn\proxy_config\config.template.json',
        'prism\obsidian-prism-installer.exe'
    )
    foreach ($relativePath in $requiredUpstreamFiles) {
        Assert-File -Path (Join-Path $upstreamRoot $relativePath) -Description 'upstream file'
    }

    Assert-File -Path $projectPath -Description 'launcher project'

    Write-Section 'Verifying embedded launcher assets'
    $projectDirectory = Split-Path -Parent $projectPath
    $appIconPath = Join-Path $projectDirectory 'app.ico'
    Assert-File -Path $appIconPath -Description 'launcher application icon (app.ico)'

    $assetDirectory = Join-Path $projectDirectory 'Assets'
    $mascotAssets = @('mascot_working.png', 'mascot_done.png', 'mascot_alert.png')
    foreach ($assetName in $mascotAssets) {
        Assert-File -Path (Join-Path $assetDirectory $assetName) -Description ('launcher mascot asset (' + $assetName + ')')
    }

    # The csproj may not declare the mascot PNGs explicitly. Unless it already
    # embeds Assets/*.png, generate a targets file that adds them with the exact
    # logical names StatusMascotForm looks up:
    #   AntigravityLauncher.Assets.<file>.png
    $launcherPublishProperties = @()
    $projectText = Get-Content -LiteralPath $projectPath -Raw
    if ($projectText -notmatch '<EmbeddedResource[^>]+Include\s*=\s*"[^"]*Assets[\\/][^"]*\.png') {
        $embeddedAssetsTargets = Join-Path $workRoot 'EmbeddedLauncherAssets.targets'
        $assetPattern = [System.Security.SecurityElement]::Escape((Join-Path $assetDirectory '*.png'))
        $targetsContent = @"
<Project>
  <ItemGroup>
    <EmbeddedResource Include="$assetPattern" LogicalName="AntigravityLauncher.Assets.%(Filename)%(Extension)" />
  </ItemGroup>
</Project>
"@
        Write-Utf8NoBom -Path $embeddedAssetsTargets -Content $targetsContent
        $launcherPublishProperties += ('-p:CustomBeforeMicrosoftCommonTargets=' + $embeddedAssetsTargets)
        Write-Host '    Assets\*.png will be embedded via a generated targets file.'
    }
    else {
        Write-Host '    Assets\*.png are embedded by the project file.'
    }
    Write-Host ('    Application icon: ' + $appIconPath)

    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnet) {
        throw 'dotnet was not found on PATH. Install the .NET 10 SDK.'
    }

    Write-Section 'Publishing AntigravityLauncher'
    $publishDirectory = Join-Path $workRoot 'publish'
    $selfContainedValue = 'false'
    if ($SelfContained) {
        $selfContainedValue = 'true'
    }

    $publishArguments = @(
        'publish',
        $projectPath,
        '-c', 'Release',
        '-r', 'win-x64',
        ('--self-contained:' + $selfContainedValue),
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        ('-p:ApplicationIcon=' + $appIconPath),
        ('-p:Version=' + $Version),
        ('-p:InformationalVersion=' + $Version),
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        '-o', $publishDirectory,
        '--nologo'
    ) + $launcherPublishProperties

    Write-Host ('    dotnet ' + ($publishArguments -join ' '))
    & dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) {
        throw ('dotnet publish failed with exit code ' + $LASTEXITCODE)
    }

    $publishedExe = Join-Path $publishDirectory 'AntigravityLauncher.exe'
    Assert-File -Path $publishedExe -Description 'published launcher executable'

    Write-Section 'Assembling clean staging folder'
    $stagingRoot = Join-Path $workRoot 'AntigravitySuite'
    New-Item -ItemType Directory -Force -Path $stagingRoot | Out-Null
    Copy-Item -LiteralPath $publishedExe -Destination (Join-Path $stagingRoot 'AntigravityLauncher.exe') -Force

    Copy-Tree -Source (Join-Path $upstreamRoot 'runtime') -Destination (Join-Path $stagingRoot 'runtime')
    Copy-Tree -Source (Join-Path $upstreamRoot 'cn') -Destination (Join-Path $stagingRoot 'cn')
    Copy-Tree -Source (Join-Path $upstreamRoot 'prism') -Destination (Join-Path $stagingRoot 'prism')

    # Release packages must never contain a machine-local proxy config.
    $stagedLocalConfig = Join-Path $stagingRoot 'cn\proxy_config\config.json'
    if (Test-Path -LiteralPath $stagedLocalConfig) {
        Remove-Item -LiteralPath $stagedLocalConfig -Force
    }
    Assert-File -Path (Join-Path $stagingRoot 'cn\proxy_config\config.template.json') -Description 'proxy config template'

    foreach ($document in @('README.md', 'LICENSE', 'NOTICE')) {
        Copy-Item -LiteralPath (Join-Path $repoRoot $document) -Destination (Join-Path $stagingRoot $document) -Force
    }

    Write-Section 'Creating release archive'
    $distRoot = Get-AbsolutePath -Path $DistDir -BasePath $repoRoot
    New-Item -ItemType Directory -Force -Path $distRoot | Out-Null

    $zipName = 'AntigravitySuite-win-x64-v{0}.zip' -f $Version
    $zipPath = Join-Path $distRoot $zipName
    New-ZipFromDirectory -SourceDirectory $stagingRoot -DestinationPath $zipPath -EntryRoot 'AntigravitySuite'
    Assert-File -Path $zipPath -Description 'release archive'

    # Verify that the archive root is AntigravitySuite/.
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        foreach ($entry in $archive.Entries) {
            if (-not $entry.FullName.StartsWith('AntigravitySuite/', [System.StringComparison]::Ordinal)) {
                throw ('Unexpected zip entry outside AntigravitySuite/: ' + $entry.FullName)
            }
        }
    }
    finally {
        $archive.Dispose()
    }

    $zipHash = Get-Sha256 -Path $zipPath
    $checksumsPath = Join-Path $distRoot 'SHA256SUMS.txt'
    $checksumLine = '{0}  {1}' -f $zipHash, $zipName
    Write-Utf8NoBom -Path $checksumsPath -Content ($checksumLine + [Environment]::NewLine)

    Write-Host ''
    Write-Host 'Release build complete.' -ForegroundColor Green
    Write-Host ('  Archive:  ' + $zipPath)
    Write-Host ('  SHA-256:  ' + $zipHash)
    Write-Host ('  Sums:     ' + $checksumsPath)

    if ($DeployLocal) {
        Write-Section 'Deploying to local suite directory'
        if ($env:OS -ne 'Windows_NT') {
            throw '-DeployLocal is only supported on Windows.'
        }

        $deployRoot = [System.IO.Path]::GetFullPath($LocalDeployDir)
        New-Item -ItemType Directory -Force -Path $deployRoot | Out-Null

        $deployConfig = Join-Path $deployRoot 'cn\proxy_config\config.json'
        $hadExistingConfig = Test-Path -LiteralPath $deployConfig -PathType Leaf

        # Snapshot machine-local files that must survive a redeploy. Copy-Tree
        # only overwrites, but restoring from the snapshot also repairs damage
        # from a partial/crashed copy or a future staging change.
        $preservedDeployFiles = @(
            @{
                Path    = $deployConfig
                Label   = 'cn\proxy_config\config.json'
                Backup  = (Join-Path $workRoot 'preserve-proxy-config.json')
            },
            @{
                Path    = (Join-Path $deployRoot 'asar-cache.txt')
                Label   = 'asar-cache.txt'
                Backup  = (Join-Path $workRoot 'preserve-asar-cache.txt')
            }
        )
        foreach ($preserved in $preservedDeployFiles) {
            $preserved.Existed = Test-Path -LiteralPath $preserved.Path -PathType Leaf
            if ($preserved.Existed) {
                Copy-Item -LiteralPath $preserved.Path -Destination $preserved.Backup -Force
            }
        }

        Copy-Item -LiteralPath (Join-Path $stagingRoot 'AntigravityLauncher.exe') -Destination (Join-Path $deployRoot 'AntigravityLauncher.exe') -Force
        Copy-Tree -Source (Join-Path $stagingRoot 'runtime') -Destination (Join-Path $deployRoot 'runtime')
        Copy-Tree -Source (Join-Path $stagingRoot 'cn') -Destination (Join-Path $deployRoot 'cn')
        Copy-Tree -Source (Join-Path $stagingRoot 'prism') -Destination (Join-Path $deployRoot 'prism')
        Write-Host ('    Copied launcher, runtime, cn and prism to ' + $deployRoot)

        foreach ($preserved in $preservedDeployFiles) {
            if (-not $preserved.Existed) { continue }

            if (-not (Test-Path -LiteralPath $preserved.Path -PathType Leaf)) {
                Copy-Item -LiteralPath $preserved.Backup -Destination $preserved.Path -Force
                Write-Host ('    Restored existing ' + $preserved.Label + ' after deployment.')
                continue
            }

            if ((Get-Sha256 -Path $preserved.Path) -ne (Get-Sha256 -Path $preserved.Backup)) {
                Copy-Item -LiteralPath $preserved.Backup -Destination $preserved.Path -Force
                Write-Host ('    Restored existing ' + $preserved.Label + ' (content changed during deployment).')
                continue
            }

            Write-Host ('    Preserved existing ' + $preserved.Label + '.')
        }

        if ($hadExistingConfig) {
            if ($importConfigFull) {
                Write-Host '    Existing cn\proxy_config\config.json kept; -ImportProxyConfig was skipped to avoid overwriting it.'
            }
        }
        elseif ($importConfigFull) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $deployConfig) | Out-Null
            Copy-Item -LiteralPath $importConfigFull -Destination $deployConfig -Force
            Write-Host ('    Imported proxy config: ' + $importConfigFull)
        }
        else {
            Write-Host '    No local proxy config present; the launcher will create one on first run.'
        }

        $localAppData = [Environment]::GetFolderPath('LocalApplicationData')
        if ([string]::IsNullOrWhiteSpace($localAppData)) {
            $localAppData = $env:LOCALAPPDATA
        }
        if ([string]::IsNullOrWhiteSpace($localAppData)) {
            throw 'Could not resolve LOCALAPPDATA.'
        }

        $prismLink = Join-Path $localAppData 'obsidian-prism'
        $prismTarget = Join-Path $deployRoot 'prism'
        Ensure-PrismJunction -LinkPath $prismLink -TargetPath $prismTarget

        Write-Host ''
        Write-Host ('Local deployment complete: ' + $deployRoot) -ForegroundColor Green
    }
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $workRoot) {
        Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
