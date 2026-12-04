#requires -Version 5.1
<#
.SYNOPSIS
    Fetches and verifies the upstream components used by Antigravity Suite.

.DESCRIPTION
    Downloads the latest antigravity2-cn main archive, the latest
    antigravity-proxy IDE release, a pinned obsidian-prism release, and the
    official Node.js Windows x64 runtime. All downloads are staged in a
    temporary directory, verified where checksums are published, and only then
    committed to OutputDir.

.PARAMETER OutputDir
    Destination directory. Defaults to .\upstream.

.PARAMETER PrismTag
    obsidian-prism release tag. Defaults to v1.0.8.

.PARAMETER NodeVersion
    Node.js version, for example v22.14.0. The values "latest" and "lts" are
    also accepted and resolved through nodejs.org/dist/index.json.

.PARAMETER PreserveLocalConfig
    Keeps an existing <OutputDir>\cn\proxy_config\config.json instead of
    replacing it with the upstream template. The upstream template is always
    written as config.template.json.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = 'upstream',
    [string]$PrismTag = 'v1.0.8',
    [string]$NodeVersion = 'v22.14.0',
    [switch]$PreserveLocalConfig
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Windows PowerShell 5.1 defaults to older TLS versions on some systems.
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

Add-Type -AssemblyName System.IO.Compression | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem | Out-Null

$script:DownloadHeaders = @{
    'User-Agent' = 'antigravity-suite-fetch/1.0'
}

$script:GitHubHeaders = @{
    'User-Agent' = 'antigravity-suite-fetch/1.0'
    'Accept' = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
}

$githubToken = $env:GITHUB_TOKEN
if ([string]::IsNullOrWhiteSpace($githubToken)) {
    $githubToken = $env:GH_TOKEN
}
if (-not [string]::IsNullOrWhiteSpace($githubToken)) {
    $script:GitHubHeaders['Authorization'] = 'Bearer ' + $githubToken.Trim()
}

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

function Get-Sha256 {
    param([Parameter(Mandatory = $true)][string]$Path)

    $hash = Get-FileHash -LiteralPath $Path -Algorithm SHA256
    return $hash.Hash.ToLowerInvariant()
}

function Invoke-Download {
    param(
        [Parameter(Mandatory = $true)][string]$Uri,
        [Parameter(Mandatory = $true)][string]$Destination,
        [int]$MaxAttempts = 3
    )

    $parent = Split-Path -Parent $Destination
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }

    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        try {
            if (Test-Path -LiteralPath $Destination) {
                Remove-Item -LiteralPath $Destination -Force
            }

            Write-Host ('    GET ' + $Uri)
            $request = @{
                Uri        = $Uri
                OutFile    = $Destination
                Headers    = $script:DownloadHeaders
                TimeoutSec = 600
            }
            if ($PSVersionTable.PSVersion.Major -lt 6) {
                $request['UseBasicParsing'] = $true
            }

            Invoke-WebRequest @request

            if (-not (Test-Path -LiteralPath $Destination)) {
                throw 'The download did not create a file.'
            }
            return
        }
        catch {
            if ($attempt -ge $MaxAttempts) {
                throw ('Failed to download {0}: {1}' -f $Uri, $_.Exception.Message)
            }

            $delay = [Math]::Min(10, 2 * $attempt)
            Write-Warning ('Download attempt {0}/{1} failed: {2}. Retrying in {3}s.' -f $attempt, $MaxAttempts, $_.Exception.Message, $delay)
            Start-Sleep -Seconds $delay
        }
    }
}

function Invoke-GitHubApi {
    param(
        [Parameter(Mandatory = $true)][string]$Uri,
        [int]$MaxAttempts = 3
    )

    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        try {
            return Invoke-RestMethod -Uri $Uri -Headers $script:GitHubHeaders -Method Get -TimeoutSec 60
        }
        catch {
            if ($attempt -ge $MaxAttempts) {
                throw ('GitHub API request failed for {0}: {1}' -f $Uri, $_.Exception.Message)
            }

            $delay = [Math]::Min(10, 2 * $attempt)
            Write-Warning ('GitHub API attempt {0}/{1} failed: {2}. Retrying in {3}s.' -f $attempt, $MaxAttempts, $_.Exception.Message, $delay)
            Start-Sleep -Seconds $delay
        }
    }
}

function Get-GitHubCommitSha {
    param(
        [Parameter(Mandatory = $true)][string]$Repository,
        [string]$Ref
    )

    if ([string]::IsNullOrWhiteSpace($Ref)) {
        return $null
    }
    if ($Ref -match '^[0-9a-fA-F]{40}$') {
        return $Ref.ToLowerInvariant()
    }

    try {
        $encodedRef = [System.Uri]::EscapeDataString($Ref)
        $commit = Invoke-GitHubApi -Uri ('https://api.github.com/repos/{0}/commits/{1}' -f $Repository, $encodedRef)
        if ($commit -and $commit.sha) {
            return [string]$commit.sha
        }
    }
    catch {
        Write-Warning ('Could not resolve commit for {0}@{1}: {2}' -f $Repository, $Ref, $_.Exception.Message)
    }

    return $null
}

function Get-ReleaseAsset {
    param(
        [Parameter(Mandatory = $true)]$Release,
        [Parameter(Mandatory = $true)][string]$Name
    )

    $assets = @($Release.assets)
    return ($assets | Where-Object { $_.name -ieq $Name } | Select-Object -First 1)
}

function Find-ReleaseAsset {
    param(
        [Parameter(Mandatory = $true)]$Release,
        [Parameter(Mandatory = $true)][string]$Pattern
    )

    $assets = @($Release.assets)
    return ($assets | Where-Object { $_.name -like $Pattern } | Select-Object -First 1)
}

function Get-AssetDigestSha256 {
    param($Asset)

    if (-not $Asset) {
        return $null
    }
    if (-not $Asset.PSObject.Properties['digest']) {
        return $null
    }
    if ($Asset.digest -match '^sha256:([0-9a-fA-F]{64})$') {
        return $Matches[1].ToLowerInvariant()
    }

    return $null
}

function Get-ChecksumEntry {
    param(
        [Parameter(Mandatory = $true)][string]$ChecksumFile,
        [Parameter(Mandatory = $true)][string]$FileName
    )

    if (-not (Test-Path -LiteralPath $ChecksumFile -PathType Leaf)) {
        return $null
    }

    $lines = Get-Content -LiteralPath $ChecksumFile -Encoding UTF8
    foreach ($line in $lines) {
        $text = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($text)) {
            continue
        }

        if ($text -match '^([0-9a-fA-F]{64})\s+\*?(.+?)\s*$') {
            $hash = $Matches[1].ToLowerInvariant()
            $entryName = $Matches[2].Trim()
            $entryName = $entryName -replace '^\.\/', ''
            $entryName = $entryName -replace '^\.\\', ''
            $entryName = $entryName -replace '\\', '/'
            if ([System.IO.Path]::GetFileName($entryName) -ieq $FileName) {
                return $hash
            }
        }
    }

    return $null
}

function Get-VerificationInfo {
    param(
        [Parameter(Mandatory = $true)]$Asset,
        [string]$ChecksumFile
    )

    $result = @{
        Hash   = $null
        Source = $null
    }

    if (-not [string]::IsNullOrWhiteSpace($ChecksumFile) -and (Test-Path -LiteralPath $ChecksumFile -PathType Leaf)) {
        $hash = Get-ChecksumEntry -ChecksumFile $ChecksumFile -FileName ([string]$Asset.name)
        if ([string]::IsNullOrWhiteSpace($hash)) {
            throw ('Checksum file was downloaded but has no entry for {0}.' -f $Asset.name)
        }
        $result.Hash = $hash
        $result.Source = 'SHA256SUMS.txt'
        return [pscustomobject]$result
    }

    $digest = Get-AssetDigestSha256 -Asset $Asset
    if (-not [string]::IsNullOrWhiteSpace($digest)) {
        $result.Hash = $digest
        $result.Source = 'GitHub release asset digest'
        return [pscustomobject]$result
    }

    return [pscustomobject]$result
}

function Assert-Sha256 {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$ExpectedHash,
        [Parameter(Mandatory = $true)][string]$Label
    )

    $actual = Get-Sha256 -Path $Path
    $verified = $false

    if (-not [string]::IsNullOrWhiteSpace($ExpectedHash)) {
        $expected = $ExpectedHash.Trim().ToLowerInvariant()
        if ($actual -ne $expected) {
            throw ('SHA-256 mismatch for {0}. Expected {1}, got {2}.' -f $Label, $expected, $actual)
        }
        $verified = $true
        Write-Host ('    Verified SHA-256: ' + $actual)
    }
    else {
        Write-Warning ('No published SHA-256 was available for {0}; recorded {1}.' -f $Label, $actual)
    }

    return [pscustomobject]@{
        Sha256   = $actual
        Verified = $verified
    }
}

function Expand-ArchiveToDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$ZipPath,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null

    Expand-Archive -LiteralPath $ZipPath -DestinationPath $Destination -Force
}

function Get-SingleRootDirectory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $items = @(Get-ChildItem -LiteralPath $Path -Force)
    if ($items.Count -eq 1 -and $items[0].PSIsContainer) {
        return $items[0].FullName
    }

    return $Path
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

function Remove-DevOnlyItems {
    param([Parameter(Mandatory = $true)][string]$Root)

    $removals = @(
        Get-ChildItem -LiteralPath $Root -Recurse -Force |
            Where-Object {
                $_.Name -ieq 'showimg' -or
                $_.Name -ieq 'tests' -or
                $_.Name -ieq '.github' -or
                $_.Name -like '.git*' -or
                (-not $_.PSIsContainer -and $_.Extension -in @('.command', '.sh'))
            } |
            Sort-Object { $_.FullName.Length } -Descending
    )

    foreach ($item in $removals) {
        if (Test-Path -LiteralPath $item.FullName) {
            Remove-Item -LiteralPath $item.FullName -Recurse -Force
        }
    }
}

function Assert-CnLayout {
    param([Parameter(Mandatory = $true)][string]$Root)

    $requiredFiles = @('localization_engine.js', 'package.json', 'README.md')
    foreach ($name in $requiredFiles) {
        $path = Join-Path $Root $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw ('The antigravity2-cn archive is missing required file: ' + $name)
        }
    }

    $requiredDirectories = @('src', 'dicts', 'dicts_tw')
    foreach ($name in $requiredDirectories) {
        $path = Join-Path $Root $name
        if (-not (Test-Path -LiteralPath $path -PathType Container)) {
            throw ('The antigravity2-cn archive is missing required directory: ' + $name)
        }
    }
}

function Find-FirstFileByName {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string]$Name
    )

    $matches = @(
        Get-ChildItem -LiteralPath $Root -Recurse -Force |
            Where-Object { -not $_.PSIsContainer -and $_.Name -ieq $Name } |
            Sort-Object { $_.FullName.Length }
    )

    if ($matches.Count -eq 0) {
        return $null
    }

    return $matches[0]
}

function Expand-ZipEntry {
    param(
        [Parameter(Mandatory = $true)][string]$ZipPath,
        [Parameter(Mandatory = $true)][string]$EntryFileName,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    $zip = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $entries = @(
            $zip.Entries |
                Where-Object {
                    $leaf = ($_.FullName -replace '\\', '/').Split('/')[-1]
                    $leaf -ieq $EntryFileName
                } |
                Sort-Object { $_.FullName.Length }
        )

        if ($entries.Count -eq 0) {
            throw ('Zip archive does not contain {0}: {1}' -f $EntryFileName, $ZipPath)
        }

        $parent = Split-Path -Parent $Destination
        if (-not [string]::IsNullOrWhiteSpace($parent)) {
            New-Item -ItemType Directory -Force -Path $parent | Out-Null
        }
        if (Test-Path -LiteralPath $Destination) {
            Remove-Item -LiteralPath $Destination -Force
        }

        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $Destination, $true)
    }
    finally {
        $zip.Dispose()
    }
}

function Resolve-NodeVersion {
    param([Parameter(Mandatory = $true)][string]$Requested)

    $value = $Requested.Trim()
    if ($value -ieq 'latest' -or $value -ieq 'lts') {
        $indexUri = 'https://nodejs.org/dist/index.json'
        Write-Host ('    Resolving Node.js "{0}" from {1}' -f $value, $indexUri)
        $index = @(Invoke-RestMethod -Uri $indexUri -Headers $script:DownloadHeaders -Method Get -TimeoutSec 60)
        if ($index.Count -eq 0) {
            throw 'nodejs.org returned an empty release index.'
        }

        if ($value -ieq 'lts') {
            $entry = $index | Where-Object { $_.lts } | Select-Object -First 1
        }
        else {
            $entry = $index | Select-Object -First 1
        }

        if (-not $entry) {
            throw ('Could not resolve Node.js "{0}".' -f $value)
        }
        $value = [string]$entry.version
    }

    if ($value -notmatch '^[vV]') {
        $value = 'v' + $value
    }
    if ($value -notmatch '^v\d+\.\d+\.\d+$') {
        throw ('Invalid Node.js version "{0}". Expected a value such as v22.14.0.' -f $Requested)
    }

    return $value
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

$originalLocation = (Get-Location).Path
$outputRoot = Get-AbsolutePath -Path $OutputDir -BasePath $originalLocation
$workRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('antigravity-fetch-' + [Guid]::NewGuid().ToString('N'))
$downloadRoot = Join-Path $workRoot 'downloads'
$stagedRoot = Join-Path $workRoot 'staged'
$extractRoot = Join-Path $workRoot 'extract'

New-Item -ItemType Directory -Force -Path $downloadRoot | Out-Null
New-Item -ItemType Directory -Force -Path $stagedRoot | Out-Null
New-Item -ItemType Directory -Force -Path $extractRoot | Out-Null

$existingConfigPath = Join-Path $outputRoot 'cn\proxy_config\config.json'
$preservedConfigPath = $null

try {
    Write-Host ('Antigravity Suite upstream fetch')
    Write-Host ('Output: ' + $outputRoot)
    Write-Host ('Temp:   ' + $workRoot)

    if ($PreserveLocalConfig -and (Test-Path -LiteralPath $existingConfigPath -PathType Leaf)) {
        $preservedConfigPath = Join-Path $workRoot 'config.preserved.json'
        Copy-Item -LiteralPath $existingConfigPath -Destination $preservedConfigPath -Force
        Write-Host 'Existing proxy config.json will be preserved.'
    }
    elseif (Test-Path -LiteralPath $existingConfigPath -PathType Leaf) {
        Write-Host 'Existing proxy config.json will be replaced by config.template.json (use -PreserveLocalConfig to keep it).'
    }

    # ------------------------------------------------------------------
    # 1. antigravity2-cn (main branch archive)
    # ------------------------------------------------------------------
    Write-Section '1/4 antigravity2-cn (main)'
    $cnCommitInfo = Invoke-GitHubApi -Uri 'https://api.github.com/repos/qqxpee/antigravity2-cn/commits/main'
    $cnCommit = [string]$cnCommitInfo.sha
    $cnCommitDate = $null
    if ($cnCommitInfo.commit -and $cnCommitInfo.commit.committer) {
        $cnCommitDate = [string]$cnCommitInfo.commit.committer.date
    }
    Write-Host ('    Commit: ' + $cnCommit)

    $cnArchiveUrl = 'https://github.com/qqxpee/antigravity2-cn/archive/refs/heads/main.zip'
    $cnArchivePath = Join-Path $downloadRoot 'antigravity2-cn-main.zip'
    Invoke-Download -Uri $cnArchiveUrl -Destination $cnArchivePath
    $cnArchiveResult = Assert-Sha256 -Path $cnArchivePath -ExpectedHash $null -Label 'antigravity2-cn main archive'

    $cnExtractPath = Join-Path $extractRoot 'cn'
    Expand-ArchiveToDirectory -ZipPath $cnArchivePath -Destination $cnExtractPath
    $cnSourceRoot = Get-SingleRootDirectory -Path $cnExtractPath
    $cnStagePath = Join-Path $stagedRoot 'cn'
    Copy-Tree -Source $cnSourceRoot -Destination $cnStagePath
    Remove-DevOnlyItems -Root $cnStagePath
    Assert-CnLayout -Root $cnStagePath
    Write-Host ('    Staged CN files: ' + $cnStagePath)

    # ------------------------------------------------------------------
    # 2. antigravity-proxy (latest IDE x64 release)
    # ------------------------------------------------------------------
    Write-Section '2/4 antigravity-proxy (latest release)'
    $proxyRelease = Invoke-GitHubApi -Uri 'https://api.github.com/repos/yuaotian/antigravity-proxy/releases/latest'
    $proxyTag = [string]$proxyRelease.tag_name
    if ([string]::IsNullOrWhiteSpace($proxyTag)) {
        throw 'The antigravity-proxy latest release has no tag_name.'
    }
    Write-Host ('    Release: ' + $proxyTag)

    $proxyCommit = Get-GitHubCommitSha -Repository 'yuaotian/antigravity-proxy' -Ref ([string]$proxyRelease.target_commitish)
    if ($proxyCommit) {
        Write-Host ('    Commit:  ' + $proxyCommit)
    }

    $proxyZipAsset = Find-ReleaseAsset -Release $proxyRelease -Pattern '*-ide-win-x64.zip'
    if (-not $proxyZipAsset) {
        $assetNames = (@($proxyRelease.assets) | ForEach-Object { $_.name }) -join ', '
        throw ('Could not find an *-ide-win-x64.zip asset in {0}. Assets: {1}' -f $proxyTag, $assetNames)
    }

    $proxySumsAsset = Get-ReleaseAsset -Release $proxyRelease -Name 'SHA256SUMS.txt'
    $proxyZipPath = Join-Path $downloadRoot ([string]$proxyZipAsset.name)
    Invoke-Download -Uri ([string]$proxyZipAsset.browser_download_url) -Destination $proxyZipPath

    $proxySumsPath = $null
    if ($proxySumsAsset) {
        $proxySumsPath = Join-Path $downloadRoot 'proxy-SHA256SUMS.txt'
        Invoke-Download -Uri ([string]$proxySumsAsset.browser_download_url) -Destination $proxySumsPath
    }
    else {
        Write-Warning 'antigravity-proxy does not publish SHA256SUMS.txt for this release; trying the GitHub asset digest.'
    }

    $proxyVerification = Get-VerificationInfo -Asset $proxyZipAsset -ChecksumFile $proxySumsPath
    $proxyZipResult = Assert-Sha256 -Path $proxyZipPath -ExpectedHash $proxyVerification.Hash -Label ([string]$proxyZipAsset.name)

    $proxyExtractPath = Join-Path $extractRoot 'proxy'
    Expand-ArchiveToDirectory -ZipPath $proxyZipPath -Destination $proxyExtractPath

    $proxyVersionDll = Find-FirstFileByName -Root $proxyExtractPath -Name 'version.dll'
    $proxyVsix = Find-FirstFileByName -Root $proxyExtractPath -Name 'antigravity-proxy.vsix'
    $proxyConfig = Find-FirstFileByName -Root $proxyExtractPath -Name 'config.json'

    if (-not $proxyVersionDll) { throw 'The antigravity-proxy archive does not contain version.dll.' }
    if (-not $proxyVsix) { throw 'The antigravity-proxy archive does not contain antigravity-proxy.vsix.' }
    if (-not $proxyConfig) { throw 'The antigravity-proxy archive does not contain config.json.' }

    $proxyStagePath = Join-Path $stagedRoot 'cn\proxy_config'
    New-Item -ItemType Directory -Force -Path $proxyStagePath | Out-Null
    Copy-Item -LiteralPath $proxyVersionDll.FullName -Destination (Join-Path $proxyStagePath 'version.dll') -Force
    Copy-Item -LiteralPath $proxyVsix.FullName -Destination (Join-Path $proxyStagePath 'antigravity-proxy.vsix') -Force
    $proxyTemplatePath = Join-Path $proxyStagePath 'config.template.json'
    Copy-Item -LiteralPath $proxyConfig.FullName -Destination $proxyTemplatePath -Force

    try {
        Get-Content -LiteralPath $proxyTemplatePath -Raw | ConvertFrom-Json | Out-Null
    }
    catch {
        throw ('The upstream proxy config.json is not valid JSON: ' + $_.Exception.Message)
    }

    $proxyVersionDllHash = Get-Sha256 -Path (Join-Path $proxyStagePath 'version.dll')
    $proxyVsixHash = Get-Sha256 -Path (Join-Path $proxyStagePath 'antigravity-proxy.vsix')
    $proxyTemplateHash = Get-Sha256 -Path $proxyTemplatePath
    Write-Host ('    Staged proxy files: ' + $proxyStagePath)

    # ------------------------------------------------------------------
    # 3. obsidian-prism (pinned release)
    # ------------------------------------------------------------------
    Write-Section ('3/4 obsidian-prism (' + $PrismTag + ')')
    $encodedPrismTag = [System.Uri]::EscapeDataString($PrismTag)
    $prismRelease = Invoke-GitHubApi -Uri ('https://api.github.com/repos/RMvdesi/obsidian-prism/releases/tags/{0}' -f $encodedPrismTag)
    $prismResolvedTag = [string]$prismRelease.tag_name
    if ([string]::IsNullOrWhiteSpace($prismResolvedTag)) {
        $prismResolvedTag = $PrismTag
    }
    Write-Host ('    Release: ' + $prismResolvedTag)

    $prismCommit = Get-GitHubCommitSha -Repository 'RMvdesi/obsidian-prism' -Ref ([string]$prismRelease.target_commitish)
    if ($prismCommit) {
        Write-Host ('    Commit:  ' + $prismCommit)
    }

    $prismInstallerAsset = Get-ReleaseAsset -Release $prismRelease -Name 'obsidian-prism-installer.exe'
    if (-not $prismInstallerAsset) {
        $assetNames = (@($prismRelease.assets) | ForEach-Object { $_.name }) -join ', '
        throw ('Could not find obsidian-prism-installer.exe in {0}. Assets: {1}' -f $prismResolvedTag, $assetNames)
    }

    $prismSumsAsset = Get-ReleaseAsset -Release $prismRelease -Name 'SHA256SUMS.txt'
    $prismInstallerPath = Join-Path $downloadRoot 'obsidian-prism-installer.exe'
    Invoke-Download -Uri ([string]$prismInstallerAsset.browser_download_url) -Destination $prismInstallerPath

    $prismSumsPath = $null
    if ($prismSumsAsset) {
        $prismSumsPath = Join-Path $downloadRoot 'prism-SHA256SUMS.txt'
        Invoke-Download -Uri ([string]$prismSumsAsset.browser_download_url) -Destination $prismSumsPath
    }
    else {
        Write-Warning 'obsidian-prism does not publish SHA256SUMS.txt for this release; trying the GitHub asset digest.'
    }

    $prismVerification = Get-VerificationInfo -Asset $prismInstallerAsset -ChecksumFile $prismSumsPath
    $prismInstallerResult = Assert-Sha256 -Path $prismInstallerPath -ExpectedHash $prismVerification.Hash -Label 'obsidian-prism-installer.exe'

    $prismStagePath = Join-Path $stagedRoot 'prism'
    New-Item -ItemType Directory -Force -Path $prismStagePath | Out-Null
    Copy-Item -LiteralPath $prismInstallerPath -Destination (Join-Path $prismStagePath 'obsidian-prism-installer.exe') -Force
    Write-Host ('    Staged Prism installer: ' + (Join-Path $prismStagePath 'obsidian-prism-installer.exe'))

    # ------------------------------------------------------------------
    # 4. Node.js runtime (official win-x64 zip)
    # ------------------------------------------------------------------
    Write-Section '4/4 Node.js runtime'
    $resolvedNodeVersion = Resolve-NodeVersion -Requested $NodeVersion
    Write-Host ('    Version: ' + $resolvedNodeVersion)

    $nodeBaseUrl = 'https://nodejs.org/dist/{0}' -f $resolvedNodeVersion
    $nodeZipName = 'node-{0}-win-x64.zip' -f $resolvedNodeVersion
    $nodeSumsName = 'SHASUMS256.txt'
    $nodeZipUrl = '{0}/{1}' -f $nodeBaseUrl, $nodeZipName
    $nodeSumsUrl = '{0}/{1}' -f $nodeBaseUrl, $nodeSumsName

    $nodeZipPath = Join-Path $downloadRoot $nodeZipName
    $nodeSumsPath = Join-Path $downloadRoot 'node-SHASUMS256.txt'
    Invoke-Download -Uri $nodeSumsUrl -Destination $nodeSumsPath
    Invoke-Download -Uri $nodeZipUrl -Destination $nodeZipPath

    $nodeExpectedHash = Get-ChecksumEntry -ChecksumFile $nodeSumsPath -FileName $nodeZipName
    if ([string]::IsNullOrWhiteSpace($nodeExpectedHash)) {
        throw ('SHASUMS256.txt does not contain an entry for ' + $nodeZipName)
    }
    $nodeZipResult = Assert-Sha256 -Path $nodeZipPath -ExpectedHash $nodeExpectedHash -Label $nodeZipName

    $runtimeStagePath = Join-Path $stagedRoot 'runtime'
    New-Item -ItemType Directory -Force -Path $runtimeStagePath | Out-Null
    $nodeExePath = Join-Path $runtimeStagePath 'node.exe'
    Expand-ZipEntry -ZipPath $nodeZipPath -EntryFileName 'node.exe' -Destination $nodeExePath

    $nodeExe = Get-Item -LiteralPath $nodeExePath
    if ($nodeExe.Length -lt 1048576) {
        throw ('Extracted node.exe looks too small ({0} bytes).' -f $nodeExe.Length)
    }
    $nodeExeHash = Get-Sha256 -Path $nodeExePath
    Write-Host ('    Staged runtime: ' + $nodeExePath)

    # ------------------------------------------------------------------
    # Commit staged output only after every download and check succeeded.
    # ------------------------------------------------------------------
    Write-Section 'Writing output'
    New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null

    foreach ($name in @('cn', 'prism', 'runtime')) {
        $destination = Join-Path $outputRoot $name
        if (Test-Path -LiteralPath $destination) {
            Remove-Item -LiteralPath $destination -Recurse -Force
        }
        Copy-Tree -Source (Join-Path $stagedRoot $name) -Destination $destination
        Write-Host ('    Wrote ' + $destination)
    }

    $proxyConfigDirectory = Join-Path $outputRoot 'cn\proxy_config'
    if ($preservedConfigPath) {
        New-Item -ItemType Directory -Force -Path $proxyConfigDirectory | Out-Null
        Copy-Item -LiteralPath $preservedConfigPath -Destination (Join-Path $proxyConfigDirectory 'config.json') -Force
        Write-Host '    Restored preserved cn\proxy_config\config.json.'
    }

    $requiredOutputs = @(
        'cn\localization_engine.js',
        'cn\proxy_config\version.dll',
        'cn\proxy_config\antigravity-proxy.vsix',
        'cn\proxy_config\config.template.json',
        'prism\obsidian-prism-installer.exe',
        'runtime\node.exe'
    )
    foreach ($relativePath in $requiredOutputs) {
        $fullPath = Join-Path $outputRoot $relativePath
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            throw ('Output validation failed; missing ' + $relativePath)
        }
    }

    $cnFileCount = @(Get-ChildItem -LiteralPath (Join-Path $outputRoot 'cn') -Recurse -Force | Where-Object { -not $_.PSIsContainer }).Count
    $proxyFileCount = @(Get-ChildItem -LiteralPath $proxyConfigDirectory -Force | Where-Object { -not $_.PSIsContainer }).Count

    $versions = [ordered]@{
        schemaVersion = 1
        generatedAt   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        generator     = 'scripts/fetch-upstream.ps1'
        outputDir     = $OutputDir
        sources       = [ordered]@{
            'antigravity2-cn'    = [ordered]@{
                repository = 'qqxpee/antigravity2-cn'
                ref        = 'main'
                commit     = $cnCommit
                commitDate = $cnCommitDate
                archiveUrl = $cnArchiveUrl
                sha256     = $cnArchiveResult.Sha256
                verified   = $false
                note       = 'GitHub does not publish a checksum for branch archives; the downloaded archive hash is recorded.'
            }
            'antigravity-proxy'  = [ordered]@{
                repository      = 'yuaotian/antigravity-proxy'
                release         = $proxyTag
                tag             = $proxyTag
                targetCommitish = [string]$proxyRelease.target_commitish
                commit          = $proxyCommit
                publishedAt     = [string]$proxyRelease.published_at
                asset           = [string]$proxyZipAsset.name
                assetUrl        = [string]$proxyZipAsset.browser_download_url
                sha256          = $proxyZipResult.Sha256
                verified        = $proxyZipResult.Verified
                checksumSource  = $proxyVerification.Source
                files           = [ordered]@{
                    'version.dll'           = $proxyVersionDllHash
                    'antigravity-proxy.vsix' = $proxyVsixHash
                    'config.template.json'  = $proxyTemplateHash
                }
            }
            'obsidian-prism'     = [ordered]@{
                repository      = 'RMvdesi/obsidian-prism'
                release         = $prismResolvedTag
                tag             = $prismResolvedTag
                requestedTag    = $PrismTag
                targetCommitish = [string]$prismRelease.target_commitish
                commit          = $prismCommit
                publishedAt     = [string]$prismRelease.published_at
                asset           = [string]$prismInstallerAsset.name
                assetUrl        = [string]$prismInstallerAsset.browser_download_url
                sha256          = $prismInstallerResult.Sha256
                verified        = $prismInstallerResult.Verified
                checksumSource  = $prismVerification.Source
            }
            'node'               = [ordered]@{
                version       = $resolvedNodeVersion
                zipAsset      = $nodeZipName
                zipUrl        = $nodeZipUrl
                zipSha256     = $nodeZipResult.Sha256
                verified      = $nodeZipResult.Verified
                checksumSource = 'SHASUMS256.txt'
                nodeExeSha256 = $nodeExeHash
            }
        }
        artifacts     = [ordered]@{
            cn           = [ordered]@{
                path      = 'cn'
                fileCount = $cnFileCount
            }
            proxy_config = [ordered]@{
                path      = 'cn/proxy_config'
                fileCount = $proxyFileCount
            }
            prism        = [ordered]@{
                path   = 'prism'
                sha256 = $prismInstallerResult.Sha256
            }
            runtime      = [ordered]@{
                path   = 'runtime'
                sha256 = $nodeExeHash
            }
        }
    }

    $versionsPath = Join-Path $outputRoot 'upstream-versions.json'
    $versionsJson = $versions | ConvertTo-Json -Depth 12
    Write-Utf8NoBom -Path $versionsPath -Content ($versionsJson + [Environment]::NewLine)
    Write-Host ('    Wrote ' + $versionsPath)

    Write-Host ''
    Write-Host 'Upstream fetch complete.' -ForegroundColor Green
    Write-Host ('  CN:     ' + $cnCommit)
    Write-Host ('  Proxy:  ' + $proxyTag)
    Write-Host ('  Prism:  ' + $prismResolvedTag)
    Write-Host ('  Node:   ' + $resolvedNodeVersion)
}
finally {
    if (Test-Path -LiteralPath $workRoot) {
        Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
