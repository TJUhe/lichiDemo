[CmdletBinding()]
param(
    [string]$PortablePackage,
    [string]$StepDirectory,
    [string]$EvidenceDirectory
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($PortablePackage)) {
    $PortablePackage = Join-Path $repositoryRoot '02_Model\Portable_Package'
}
if ([string]::IsNullOrWhiteSpace($StepDirectory)) {
    $StepDirectory = Join-Path $repositoryRoot '02_Model\STEP'
}
if ([string]::IsNullOrWhiteSpace($EvidenceDirectory)) {
    $EvidenceDirectory = Join-Path $repositoryRoot '03_Evidence\Final'
}

$PortablePackage = [System.IO.Path]::GetFullPath($PortablePackage)
$StepDirectory = [System.IO.Path]::GetFullPath($StepDirectory)
$EvidenceDirectory = [System.IO.Path]::GetFullPath($EvidenceDirectory)

$modelNames = @(
    'Busbar_01_Horizontal',
    'Busbar_02_Vertical',
    'Busbar_03_Mixed',
    'Busbar_04_Obstacle_Detour',
    'Busbar_05_Arbitrary_Frame'
)

New-Item -ItemType Directory -Path $StepDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $EvidenceDirectory -Force | Out-Null

foreach ($modelName in $modelNames) {
    $source = Join-Path $PortablePackage ($modelName + '.step')
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Missing STEP model: $source"
    }
    Copy-Item -LiteralPath $source -Destination (Join-Path $StepDirectory ($modelName + '.stp')) -Force
}

$reportSource = Join-Path $PortablePackage 'acceptance_report.json'
if (-not (Test-Path -LiteralPath $reportSource -PathType Leaf)) {
    throw "Missing acceptance report: $reportSource"
}
Copy-Item -LiteralPath $reportSource -Destination (Join-Path $EvidenceDirectory 'acceptance_report.json') -Force

$previewSource = Join-Path $PortablePackage 'Busbar_Automation_Isometric.bmp'
if (-not (Test-Path -LiteralPath $previewSource -PathType Leaf)) {
    throw "Missing SolidWorks preview: $previewSource"
}

Add-Type -AssemblyName System.Drawing
$sourceImage = [System.Drawing.Image]::FromFile($previewSource)
try {
    $copy = New-Object System.Drawing.Bitmap($sourceImage)
}
finally {
    $sourceImage.Dispose()
}

$previewTarget = Join-Path $EvidenceDirectory 'final_iso.png'
try {
    $copy.Save($previewTarget, [System.Drawing.Imaging.ImageFormat]::Png)
}
finally {
    $copy.Dispose()
}

Write-Output 'status=prepared'
Write-Output "stepDirectory=$StepDirectory"
Write-Output "stepCount=$($modelNames.Count)"
Write-Output "evidenceDirectory=$EvidenceDirectory"
Write-Output "preview=$previewTarget"
