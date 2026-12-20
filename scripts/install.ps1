<#
.SYNOPSIS
    Dotrack one-line installer for Windows (PowerShell 5.1+ and PowerShell 7+).

.EXAMPLE
    irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex

.EXAMPLE
    $env:DOTRACK_WITH = 'dotrack-plugin-mirror'; irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex

.EXAMPLE
    .\scripts\install.ps1 -Version 0.0.2 -With dotrack-plugin-mirror
#>
[CmdletBinding()]
param(
    [string]$Version = $env:DOTRACK_VERSION,
    [string]$InstallDir = $env:DOTRACK_INSTALL_DIR,
    [string]$BaseUrl = $env:DOTRACK_BASE_URL,
    [string]$Repo = $(if ($env:DOTRACK_REPO) { $env:DOTRACK_REPO } else { 'leoninew/dotrack' }),
    [string[]]$With = @(),
    [switch]$Force,
    [switch]$NoPathUpdate
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if (-not $Force -and $env:DOTRACK_FORCE -match '^(?i:1|true|yes)$') {
    $Force = $true
}

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
}
catch {
    # Ignore on runtimes where ServicePointManager TLS 1.2 is already default or unavailable.
}

function Get-DotrackRid {
    $osArch = $null
    try {
        $osArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    }
    catch {
        $osArch = $null
    }

    if (-not $osArch) {
        $osArch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    }

    switch ($osArch.ToUpperInvariant()) {
        'X64'   { return 'win-x64' }
        'AMD64' { return 'win-x64' }
        'ARM64' { return 'win-arm64' }
        default { throw "Unsupported Windows architecture '$osArch' (supported: win-x64, win-arm64)." }
    }
}

function Resolve-LatestVersion {
    param([string]$Repository)
    $apiUrl = "https://api.github.com/repos/$Repository/releases/latest"
    $headers = @{
        'Accept'     = 'application/vnd.github+json'
        'User-Agent' = 'dotrack-installer'
    }
    $release = Invoke-RestMethod -Uri $apiUrl -Headers $headers -UseBasicParsing
    if (-not $release -or -not $release.tag_name) {
        throw "Could not determine latest release tag from $apiUrl."
    }
    return ($release.tag_name -replace '^v', '')
}

function Get-InstalledDotrackVersion {
    param([string]$BinaryPath)
    try {
        $output = & $BinaryPath --version 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $output) {
            return $null
        }
        $firstLine = ($output | Select-Object -First 1).ToString().Trim()
        if ([string]::IsNullOrWhiteSpace($firstLine)) {
            return $null
        }
        $tokens = $firstLine -split '\s+'
        $ver = $tokens[$tokens.Length - 1]
        $ver = $ver -replace '^v', ''
        $ver = $ver -replace '\+.*$', ''
        if ([string]::IsNullOrWhiteSpace($ver)) {
            return $null
        }
        return $ver
    }
    catch {
        return $null
    }
}

function Test-DotrackPluginReady {
    param(
        [string]$BinaryPath,
        [string]$PluginId
    )
    try {
        $output = & $BinaryPath plugin list 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $output) {
            return $false
        }
        foreach ($lineObj in $output) {
            $line = $lineObj.ToString().Trim()
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            $tokens = $line -split '\s+'
            if ($tokens.Length -ge 2 -and ($tokens[0] -ieq $PluginId)) {
                if ($line -imatch '\[(enabled|bundled)\]') {
                    return $true
                }
            }
        }
        return $false
    }
    catch {
        return $false
    }
}

function Add-ToUserPathIdempotent {
    param([string]$Directory)

    $normalizedTarget = $Directory.Trim().TrimEnd('\')
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    $entries = @()
    if ($userPath) {
        $entries = $userPath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    }

    $alreadyInUser = $false
    foreach ($entry in $entries) {
        if ($entry.Trim().TrimEnd('\') -ieq $normalizedTarget) {
            $alreadyInUser = $true
            break
        }
    }

    if (-not $alreadyInUser) {
        $newUserPath = if ($entries.Count -gt 0) { ($entries + $Directory) -join ';' } else { $Directory }
        [Environment]::SetEnvironmentVariable('Path', $newUserPath, 'User')
        Write-Host "==> Added '$Directory' to user PATH."
    }

    $sessionEntries = @()
    if ($env:PATH) {
        $sessionEntries = $env:PATH -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    }
    $alreadyInSession = $false
    foreach ($entry in $sessionEntries) {
        if ($entry.Trim().TrimEnd('\') -ieq $normalizedTarget) {
            $alreadyInSession = $true
            break
        }
    }
    if (-not $alreadyInSession) {
        $env:PATH = if ($env:PATH) { "$Directory;$env:PATH" } else { $Directory }
    }
}

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    if ([string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        throw 'LOCALAPPDATA environment variable is not set; specify -InstallDir explicitly.'
    }
    $InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Dotrack\bin'
}

$mergedWith = New-Object 'System.Collections.Generic.List[string]'
$seenWith = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

if (-not [string]::IsNullOrWhiteSpace($env:DOTRACK_WITH)) {
    foreach ($item in ($env:DOTRACK_WITH -split ',')) {
        $trimmed = $item.Trim()
        if ($trimmed -ne '' -and $seenWith.Add($trimmed)) {
            [void]$mergedWith.Add($trimmed)
        }
    }
}

foreach ($item in $With) {
    if ([string]::IsNullOrWhiteSpace($item)) { continue }
    $trimmed = $item.Trim()
    if ($seenWith.Add($trimmed)) {
        [void]$mergedWith.Add($trimmed)
    }
}

$With = $mergedWith.ToArray()

$rid = Get-DotrackRid

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Resolve-LatestVersion -Repository $Repo
}
$Version = ($Version.Trim() -replace '^v', '')
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw 'Failed to resolve Dotrack release version.'
}

$targetBin = Join-Path $InstallDir 'dotrack.exe'
$skipHostInstall = $false
if (-not $Force -and (Test-Path -LiteralPath $targetBin -PathType Leaf)) {
    $installedVersion = Get-InstalledDotrackVersion -BinaryPath $targetBin
    if ($installedVersion -and ($installedVersion -eq $Version)) {
        Write-Host "==> dotrack v$Version is already installed at $targetBin; skipping download (use -Force to reinstall)."
        $skipHostInstall = $true
    }
}

$tmpDir = $null
$stagedBin = $null

try {
    if (-not $skipHostInstall) {
        if ([string]::IsNullOrWhiteSpace($BaseUrl)) {
            $BaseUrl = "https://github.com/$Repo/releases/download/v$Version"
        }
        $BaseUrl = $BaseUrl.Trim().TrimEnd('/')

        $asset = "dotrack-$Version-$rid.zip"
        $archiveUrl = "$BaseUrl/$asset"
        $checksumsUrl = "$BaseUrl/checksums.txt"

        $tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("dotrack-install-" + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null
        $checksumsPath = Join-Path $tmpDir 'checksums.txt'
        $archivePath = Join-Path $tmpDir $asset
        $extractDir = Join-Path $tmpDir 'extract'

        Write-Host "==> Installing dotrack v$Version ($rid) into $InstallDir..."
        Invoke-WebRequest -Uri $checksumsUrl -OutFile $checksumsPath -UseBasicParsing
        Invoke-WebRequest -Uri $archiveUrl -OutFile $archivePath -UseBasicParsing

        $expectedHash = $null
        foreach ($line in (Get-Content -LiteralPath $checksumsPath)) {
            if ($line -match '^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$') {
                if ($Matches[2] -eq $asset) {
                    $expectedHash = $Matches[1].ToLowerInvariant()
                    break
                }
            }
        }

        if (-not $expectedHash) {
            throw "Checksum entry for '$asset' was not found in checksums.txt."
        }

        $actualHash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualHash -ne $expectedHash) {
            throw "SHA-256 checksum mismatch for '$asset': expected $expectedHash, got $actualHash."
        }
        Write-Host "==> SHA-256 verified ($actualHash)"

        Expand-Archive -LiteralPath $archivePath -DestinationPath $extractDir -Force
        $extractedBin = Join-Path $extractDir 'dotrack.exe'
        if (-not (Test-Path -LiteralPath $extractedBin -PathType Leaf)) {
            throw "Extracted archive '$asset' does not contain 'dotrack.exe'."
        }

        New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
        $stagedBin = Join-Path $InstallDir ("dotrack.exe." + [Guid]::NewGuid().ToString('N') + '.tmp')

        Copy-Item -LiteralPath $extractedBin -Destination $stagedBin -Force
        Move-Item -LiteralPath $stagedBin -Destination $targetBin -Force
        $stagedBin = $null

        Write-Host "==> Installed $targetBin"
    }

    if (-not $NoPathUpdate) {
        Add-ToUserPathIdempotent -Directory $InstallDir
    }

    foreach ($pluginId in $With) {
        if ([string]::IsNullOrWhiteSpace($pluginId)) { continue }
        if (-not $Force -and (Test-DotrackPluginReady -BinaryPath $targetBin -PluginId $pluginId)) {
            Write-Host "==> Plugin '$pluginId' is already installed/bundled; skipping (use -Force to reinstall)."
            continue
        }
        Write-Host "==> Installing plugin '$pluginId'..."
        & $targetBin plugin install $pluginId
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to install plugin '$pluginId' (exit code $LASTEXITCODE)."
        }
    }
}
finally {
    if ($stagedBin -and (Test-Path -LiteralPath $stagedBin)) {
        Remove-Item -LiteralPath $stagedBin -Force -ErrorAction SilentlyContinue
    }
    if ($tmpDir -and (Test-Path -LiteralPath $tmpDir)) {
        Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
