[CmdletBinding()]
param(
    [string]$OutputPath,
    [string]$ReleaseName = 'SolidWorks_Busbar_Automation',
    [switch]$Overwrite
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path (Split-Path -Parent $repositoryRoot) ($ReleaseName + '.zip')
}
$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)
if ([string]::IsNullOrWhiteSpace($ReleaseName) -or
    [System.IO.Path]::GetFileName($ReleaseName) -ne $ReleaseName -or
    $ReleaseName.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0) {
    throw "ReleaseName must be one safe directory name: $ReleaseName"
}

$reportPath = Join-Path $repositoryRoot '03_Evidence\Final\acceptance_report.json'
$report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
if ($report.status -ne 'PASS') {
    throw "The acceptance report is not PASS: $reportPath"
}
if (-not $report.outputs.portableReopen.relocatedPackageAudit) {
    throw 'The acceptance report does not prove a relocated-package reopen audit.'
}

$modelNames = @(
    'Busbar_01_Horizontal',
    'Busbar_02_Vertical',
    'Busbar_03_Mixed',
    'Busbar_04_Obstacle_Detour',
    'Busbar_05_Arbitrary_Frame'
)
$viewNames = @('Isometric', 'Front', 'Top', 'Right')
$stepDirectory = Join-Path $repositoryRoot '02_Model\STEP'
$validationImageDirectory = Join-Path $repositoryRoot '03_Evidence\Final\validation_images'

foreach ($modelName in $modelNames) {
    $stepPath = Join-Path $stepDirectory ($modelName + '.stp')
    if (-not (Test-Path -LiteralPath $stepPath -PathType Leaf)) {
        throw "Missing centralized STEP model: $stepPath"
    }
    foreach ($viewName in $viewNames) {
        $imagePath = Join-Path $validationImageDirectory ($modelName + '_' + $viewName + '.png')
        if (-not (Test-Path -LiteralPath $imagePath -PathType Leaf)) {
            throw "Missing model validation image: $imagePath"
        }
    }
}

$stepCount = @(Get-ChildItem -LiteralPath $stepDirectory -File -Filter '*.stp').Count
$validationImageCount = @(Get-ChildItem -LiteralPath $validationImageDirectory -File -Filter '*.png').Count
if ($stepCount -ne 5 -or $validationImageCount -ne 20) {
    throw "Expected exactly 5 STEP models and 20 validation images; found $stepCount and $validationImageCount."
}

$stagingBase = Join-Path $repositoryRoot 'work\release-staging'
$releaseRoot = Join-Path $stagingBase $ReleaseName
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
        [Parameter(Mandatory)] [string]$Destination,
        [string[]]$ExcludedExtensions = @()
    )

    $sourceRoot = [System.IO.Path]::GetFullPath($Source)
    Get-ChildItem -LiteralPath $sourceRoot -Recurse -File |
        Where-Object {
            $_.FullName -notmatch '[\\/](bin|obj|work)[\\/]' -and
            $_.Extension -notin @('.dll', '.exe', '.pdb', '.zip', '.7z') -and
            $_.Extension -notin $ExcludedExtensions
        } |
        ForEach-Object {
            $relativePath = Get-DeliveryRelativePath $sourceRoot $_.FullName
            $targetPath = Join-Path $Destination $relativePath
            New-Item -ItemType Directory -Path (Split-Path -Parent $targetPath) -Force | Out-Null
            Copy-Item -LiteralPath $_.FullName -Destination $targetPath -Force
        }
}

function Assert-ExactPathSet {
    param(
        [Parameter(Mandatory)] [string[]]$Expected,
        [Parameter(Mandatory)] [string[]]$Actual,
        [Parameter(Mandatory)] [string]$Label
    )

    $difference = @(Compare-Object -ReferenceObject $Expected -DifferenceObject $Actual)
    if ($Actual.Count -ne $Expected.Count -or $difference.Count -ne 0) {
        $expectedText = ($Expected | Sort-Object) -join ', '
        $actualText = ($Actual | Sort-Object) -join ', '
        throw "$Label does not match the required file set. Expected: $expectedText. Actual: $actualText"
    }
}

$textExtensions = @('.cs', '.csproj', '.sln', '.md', '.json', '.ps1', '.txt', '.csv')
$versionToken = [string]::Concat('V', '2')
$forbiddenDeliveryMarkers = @(
    $versionToken,
    [string]::Concat('01', '_Requirement'),
    [string]::Concat('original', '_requirement'),
    [string]::Concat('SolidWorks', '_Portable_Package'),
    [string]::Concat('flat', '_patterns'),
    [string]::Concat('UBB', '_'),
    [string]::Concat('Universal', 'BusbarDemo')
)

$expectedStepPaths = @(
    $modelNames | ForEach-Object { '02_Model/STEP/' + $_ + '.stp' }
)
$expectedValidationImagePaths = @(
    foreach ($modelName in $modelNames) {
        foreach ($viewName in $viewNames) {
            '03_Evidence/Final/validation_images/' + $modelName + '_' + $viewName + '.png'
        }
    }
)
$expectedOverviewImagePaths = @(
    '03_Evidence/Final/final_iso.png',
    '03_Evidence/Final/validation_contact_sheet.png'
)

function Assert-DeliveryPathSet {
    param(
        [Parameter(Mandatory)] [string[]]$RelativePaths,
        [Parameter(Mandatory)] [string]$Context
    )

    $normalizedPaths = @($RelativePaths | ForEach-Object { $_.Replace('\', '/') })
    $duplicatePaths = @(
        $normalizedPaths |
            Group-Object { $_.ToLowerInvariant() } |
            Where-Object { $_.Count -gt 1 }
    )
    if ($duplicatePaths.Count -ne 0) {
        throw "$Context contains duplicate paths: $($duplicatePaths.Name -join ', ')"
    }

    $forbiddenPaths = @(
        foreach ($relativePath in $normalizedPaths) {
            $segments = @($relativePath -split '/')
            $containsForbiddenMarker = $false
            foreach ($marker in $forbiddenDeliveryMarkers) {
                if ($relativePath.IndexOf($marker, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    $containsForbiddenMarker = $true
                    break
                }
            }

            $extension = [System.IO.Path]::GetExtension($relativePath)
            if (
                [string]::IsNullOrWhiteSpace($relativePath) -or
                [System.IO.Path]::IsPathRooted($relativePath) -or
                $segments -contains '..' -or
                $relativePath -match '(^|/)(bin|obj|work)(/|$)' -or
                $extension -in @('.dll', '.exe', '.pdb', '.zip', '.7z', '.step') -or
                $containsForbiddenMarker
            ) {
                $relativePath
            }
        }
    )
    if ($forbiddenPaths.Count -ne 0) {
        throw "$Context contains forbidden paths: $($forbiddenPaths -join ', ')"
    }

    $actualStepPaths = @(
        $normalizedPaths | Where-Object { [System.IO.Path]::GetExtension($_) -ieq '.stp' }
    )
    Assert-ExactPathSet $expectedStepPaths $actualStepPaths "$Context STEP models"

    $actualValidationImagePaths = @(
        $normalizedPaths |
            Where-Object { $_ -like '03_Evidence/Final/validation_images/*.png' }
    )
    Assert-ExactPathSet `
        $expectedValidationImagePaths `
        $actualValidationImagePaths `
        "$Context detailed validation images"

    $actualOverviewImagePaths = @(
        $normalizedPaths | Where-Object { $_ -in $expectedOverviewImagePaths }
    )
    Assert-ExactPathSet `
        $expectedOverviewImagePaths `
        $actualOverviewImagePaths `
        "$Context overview images"

    $allPngPaths = @(
        $normalizedPaths | Where-Object { [System.IO.Path]::GetExtension($_) -ieq '.png' }
    )
    $expectedPngPaths = @($expectedValidationImagePaths + $expectedOverviewImagePaths)
    Assert-ExactPathSet $expectedPngPaths $allPngPaths "$Context PNG images"
}

function Assert-DeliveryTextContent {
    param(
        [Parameter(Mandatory)] [string]$Root
    )

    $textFiles = @(
        Get-ChildItem -LiteralPath $Root -Recurse -File |
            Where-Object { $_.Extension -in $textExtensions }
    )
    foreach ($marker in $forbiddenDeliveryMarkers) {
        $matches = @($textFiles | Select-String -SimpleMatch -Pattern $marker)
        if ($matches.Count -ne 0) {
            $markerPaths = @($matches.Path | Sort-Object -Unique)
            throw "Forbidden legacy marker '$marker' remains in delivery text: $($markerPaths -join ', ')"
        }
    }
}

function Read-DeliveryManifest {
    param(
        [Parameter(Mandatory)] [string[]]$Lines,
        [Parameter(Mandatory)] [string]$Context
    )

    $records = @(
        foreach ($line in $Lines) {
            if ($line -notmatch '^(?<Hash>[0-9a-fA-F]{64})  (?<Path>.+)$') {
                throw "$Context contains an invalid SHA-256 line: $line"
            }
            $relativePath = $Matches.Path.Replace('\', '/')
            if (
                [System.IO.Path]::IsPathRooted($relativePath) -or
                @($relativePath -split '/') -contains '..'
            ) {
                throw "$Context contains an unsafe path: $relativePath"
            }
            [pscustomobject]@{
                Hash = $Matches.Hash.ToLowerInvariant()
                Path = $relativePath
            }
        }
    )

    $duplicatePaths = @(
        $records |
            Group-Object { $_.Path.ToLowerInvariant() } |
            Where-Object { $_.Count -gt 1 }
    )
    if ($duplicatePaths.Count -ne 0) {
        throw "$Context contains duplicate paths: $($duplicatePaths.Name -join ', ')"
    }
    return $records
}

function Assert-StagingManifest {
    param(
        [Parameter(Mandatory)] [string]$Root,
        [Parameter(Mandatory)] [string]$ManifestPath
    )

    $files = @(
        Get-ChildItem -LiteralPath $Root -Recurse -File |
            Where-Object { $_.FullName -ne $ManifestPath }
    )
    $expectedPaths = @(
        $files | ForEach-Object {
            (Get-DeliveryRelativePath $Root $_.FullName).Replace('\', '/')
        }
    )
    $records = @(
        Read-DeliveryManifest `
            -Lines @(Get-Content -LiteralPath $ManifestPath) `
            -Context 'Staging manifest'
    )
    Assert-ExactPathSet $expectedPaths @($records.Path) 'Staging manifest paths'

    foreach ($record in $records) {
        $filePath = Join-Path $Root $record.Path.Replace('/', '\')
        $actualHash = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualHash -ne $record.Hash) {
            throw "Staging manifest hash mismatch: $($record.Path)"
        }
    }
}

Copy-Item -LiteralPath (Join-Path $repositoryRoot 'README.md') -Destination $releaseRoot
Copy-Item -LiteralPath (Join-Path $repositoryRoot 'BusbarAutomation.sln') -Destination $releaseRoot
Copy-DeliveryTree (Join-Path $repositoryRoot '00_Readme') (Join-Path $releaseRoot '00_Readme')
Copy-DeliveryTree `
    (Join-Path $repositoryRoot '02_Model\Portable_Package') `
    (Join-Path $releaseRoot '02_Model\Portable_Package') `
    -ExcludedExtensions @('.step', '.stp')
Copy-DeliveryTree (Join-Path $repositoryRoot '02_Model\STEP') (Join-Path $releaseRoot '02_Model\STEP')
Copy-DeliveryTree (Join-Path $repositoryRoot '03_Evidence\Final') (Join-Path $releaseRoot '03_Evidence\Final')
Copy-DeliveryTree (Join-Path $repositoryRoot 'src') (Join-Path $releaseRoot 'src')
Copy-DeliveryTree (Join-Path $repositoryRoot 'scripts') (Join-Path $releaseRoot 'scripts')

$stagingRelativePaths = @(
    Get-ChildItem -LiteralPath $releaseRoot -Recurse -File |
        ForEach-Object {
            (Get-DeliveryRelativePath $releaseRoot $_.FullName).Replace('\', '/')
        }
)
Assert-DeliveryPathSet $stagingRelativePaths 'Staging tree'
Assert-DeliveryTextContent $releaseRoot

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
Assert-StagingManifest $releaseRoot $manifestPath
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
    $archiveRootPrefix = $releaseName + '/'
    $fileEntries = @($archive.Entries | Where-Object { -not [string]::IsNullOrEmpty($_.Name) })
    $entriesOutsideRoot = @(
        $archive.Entries | Where-Object {
            -not $_.FullName.Replace('\', '/').StartsWith(
                $archiveRootPrefix,
                [System.StringComparison]::OrdinalIgnoreCase
            )
        }
    )
    if ($entriesOutsideRoot.Count -ne 0) {
        throw "ZIP entries exist outside the release root: $($entriesOutsideRoot.FullName -join ', ')"
    }

    $archiveRelativePaths = @(
        $fileEntries | ForEach-Object {
            $_.FullName.Replace('\', '/').Substring($archiveRootPrefix.Length)
        }
    )
    Assert-DeliveryPathSet $archiveRelativePaths 'ZIP archive'

    $manifestRelativePath = 'SHA256SUMS.txt'
    $manifestEntries = @(
        $fileEntries | Where-Object {
            $_.FullName.Replace('\', '/').Substring($archiveRootPrefix.Length) -ieq $manifestRelativePath
        }
    )
    if ($manifestEntries.Count -ne 1) {
        throw "ZIP archive must contain exactly one $manifestRelativePath file."
    }

    $manifestStream = $manifestEntries[0].Open()
    try {
        $manifestReader = New-Object System.IO.StreamReader($manifestStream, $true)
        try {
            $manifestText = $manifestReader.ReadToEnd().TrimEnd("`r", "`n")
        }
        finally {
            $manifestReader.Dispose()
        }
    }
    finally {
        $manifestStream.Dispose()
    }
    $archiveManifestRecords = @(
        Read-DeliveryManifest `
            -Lines @($manifestText -split '\r?\n') `
            -Context 'ZIP manifest'
    )

    $archiveDataEntries = @(
        $fileEntries | Where-Object {
            $_.FullName.Replace('\', '/').Substring($archiveRootPrefix.Length) -ine $manifestRelativePath
        }
    )
    $archiveDataPaths = @(
        $archiveDataEntries | ForEach-Object {
            $_.FullName.Replace('\', '/').Substring($archiveRootPrefix.Length)
        }
    )
    Assert-ExactPathSet @($archiveManifestRecords.Path) $archiveDataPaths 'ZIP manifest paths'

    $entriesByPath = New-Object `
        'System.Collections.Generic.Dictionary[string,System.IO.Compression.ZipArchiveEntry]' `
        ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $archiveDataEntries) {
        $relativePath = $entry.FullName.Replace('\', '/').Substring($archiveRootPrefix.Length)
        $entriesByPath.Add($relativePath, $entry)
    }
    foreach ($record in $archiveManifestRecords) {
        $entryStream = $entriesByPath[$record.Path].Open()
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $actualHash = [System.BitConverter]::ToString(
                $sha256.ComputeHash($entryStream)
            ).Replace('-', '').ToLowerInvariant()
        }
        finally {
            $sha256.Dispose()
            $entryStream.Dispose()
        }
        if ($actualHash -ne $record.Hash) {
            throw "ZIP manifest hash mismatch: $($record.Path)"
        }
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
