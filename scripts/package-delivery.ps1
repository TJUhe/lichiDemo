[CmdletBinding()]
param(
    [string]$OutputPath,
    [switch]$Overwrite
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path (Split-Path -Parent $repositoryRoot) 'SolidWorks_Busbar_Automation_V2.zip'
}
$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)

$reportPath = Join-Path $repositoryRoot '03_Evidence\V2\acceptance_report.json'
$report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
if ($report.status -ne 'PASS') {
    throw "The V2 acceptance report is not PASS: $reportPath"
}
if (-not $report.outputs.portableReopen.relocatedPackageAudit) {
    throw 'The V2 report does not prove a relocated-package reopen audit.'
}

$stagingBase = Join-Path $repositoryRoot 'work\release-staging'
$releaseName = 'SolidWorks_Busbar_Automation_V2'
$releaseRoot = Join-Path $stagingBase $releaseName
$expectedStagingPrefix = [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot 'work')) + [System.IO.Path]::DirectorySeparatorChar
$resolvedReleaseRoot = [System.IO.Path]::GetFullPath($releaseRoot)
if (-not $resolvedReleaseRoot.StartsWith($expectedStagingPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to use an unsafe staging path: $resolvedReleaseRoot"
}

if (Test-Path -LiteralPath $releaseRoot) {
    Remove-Item -LiteralPath $releaseRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $releaseRoot -Force | Out-Null

function Get-DeliveryRelativePath {
    param(
        [Parameter(Mandatory)] [string]$BasePath,
        [Parameter(Mandatory)] [string]$Path
    )

    $baseWithSeparator = [System.IO.Path]::GetFullPath($BasePath).TrimEnd('\', '/') + '\'
    $baseUri = New-Object System.Uri($baseWithSeparator)
    $pathUri = New-Object System.Uri([System.IO.Path]::GetFullPath($Path))
    return [System.Uri]::UnescapeDataString($baseUri.MakeRelativeUri($pathUri).ToString()).Replace('/', '\')
}

function Copy-DeliveryTree {
    param(
        [Parameter(Mandatory)] [string]$Source,
        [Parameter(Mandatory)] [string]$Destination
    )

    $sourceRoot = [System.IO.Path]::GetFullPath($Source)
    Get-ChildItem -LiteralPath $sourceRoot -Recurse -File |
        Where-Object {
            $_.FullName -notmatch '[\\/](bin|obj|work)[\\/]' -and
            $_.Extension -notin @('.dll', '.exe', '.pdb', '.zip', '.7z')
        } |
        ForEach-Object {
            $relativePath = Get-DeliveryRelativePath $sourceRoot $_.FullName
            $targetPath = Join-Path $Destination $relativePath
            New-Item -ItemType Directory -Path (Split-Path -Parent $targetPath) -Force | Out-Null
            Copy-Item -LiteralPath $_.FullName -Destination $targetPath -Force
        }
}

Copy-Item -LiteralPath (Join-Path $repositoryRoot 'README.md') -Destination $releaseRoot
Copy-Item -LiteralPath (Join-Path $repositoryRoot 'BusbarAutomation.sln') -Destination $releaseRoot
Copy-DeliveryTree (Join-Path $repositoryRoot '00_Readme') (Join-Path $releaseRoot '00_Readme')
Copy-DeliveryTree (Join-Path $repositoryRoot '01_Requirement') (Join-Path $releaseRoot '01_Requirement')
Copy-DeliveryTree (Join-Path $repositoryRoot '02_Model\V2_Portable_Package') (Join-Path $releaseRoot '02_Model\V2_Portable_Package')
Copy-DeliveryTree (Join-Path $repositoryRoot '03_Evidence\V2') (Join-Path $releaseRoot '03_Evidence\V2')
Copy-DeliveryTree (Join-Path $repositoryRoot 'src') (Join-Path $releaseRoot 'src')
Copy-DeliveryTree (Join-Path $repositoryRoot 'scripts') (Join-Path $releaseRoot 'scripts')

$manifestPath = Join-Path $releaseRoot 'SHA256SUMS.txt'
$manifestLines = Get-ChildItem -LiteralPath $releaseRoot -Recurse -File |
    Where-Object { $_.FullName -ne $manifestPath } |
    Sort-Object FullName |
    ForEach-Object {
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $relativePath = (Get-DeliveryRelativePath $releaseRoot $_.FullName).Replace('\', '/')
        "$hash  $relativePath"
    }
Set-Content -LiteralPath $manifestPath -Value $manifestLines -Encoding utf8
Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $repositoryRoot 'SHA256SUMS.txt') -Force

if (Test-Path -LiteralPath $OutputPath) {
    if (-not $Overwrite) {
        throw "Output ZIP already exists: $OutputPath. Pass -Overwrite to replace it."
    }
    Remove-Item -LiteralPath $OutputPath -Force
}
New-Item -ItemType Directory -Path (Split-Path -Parent $OutputPath) -Force | Out-Null
Compress-Archive -LiteralPath $releaseRoot -DestinationPath $OutputPath -CompressionLevel Optimal

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($OutputPath)
try {
    $forbidden = $archive.Entries | Where-Object {
        $_.FullName -match '(^|/)(bin|obj|work)(/|$)' -or
        $_.FullName -match '\.(dll|exe|pdb|7z)$' -or
        $_.FullName -match 'SolidWorks_Portable_Package|flat_patterns'
    }
    if ($forbidden) {
        throw "Forbidden ZIP entries: $($forbidden.FullName -join ', ')"
    }
    $entryCount = $archive.Entries.Count
}
finally {
    $archive.Dispose()
}

$zipHash = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output 'status=packaged'
Write-Output "zip=$OutputPath"
Write-Output "sha256=$zipHash"
Write-Output "entryCount=$entryCount"
