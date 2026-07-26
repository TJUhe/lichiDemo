[CmdletBinding()]
param(
    [string]$RawDirectory = 'work\validation-raw',
    [string]$OutputDirectory = '03_Evidence\Final\validation_images',
    [string]$ContactSheet = '03_Evidence\Final\validation_contact_sheet.png',
    [string]$Manifest = '03_Evidence\Final\validation_manifest.json',
    [string]$Report = '03_Evidence\Final\acceptance_report.json',
    [string]$StepDirectory = '02_Model\STEP',
    [string]$Labels = 'scripts\validation-plate-labels.zh-CN.json',
    [switch]$Overwrite
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

function Get-DeliveryFullPath {
    param([Parameter(Mandatory = $true)] [string]$Path)

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot $Path))
}

function Format-ErrorValue {
    param([double]$Value, [string]$Unit)

    if ([math]::Abs($Value) -lt 0.000001 -and $Value -ne 0.0) {
        return $Value.ToString('0.###E+0', [Globalization.CultureInfo]::InvariantCulture) + ' ' + $Unit
    }

    return $Value.ToString('0.######', [Globalization.CultureInfo]::InvariantCulture) + ' ' + $Unit
}

function Format-PercentValue {
    param([double]$Value)

    if ([math]::Abs($Value) -lt 0.000001 -and $Value -ne 0.0) {
        return $Value.ToString('0.###E+0', [Globalization.CultureInfo]::InvariantCulture) + '%'
    }

    return $Value.ToString('0.######', [Globalization.CultureInfo]::InvariantCulture) + '%'
}

function Get-BendSequence {
    param($Route, $Text)

    $items = for ($index = 0; $index -lt $Route.bendKinds.Count; $index++) {
        $kind = switch ([string]$Route.bendKinds[$index]) {
            'Horizontal' { [string]$Text.bendKinds.Horizontal }
            'Vertical' { [string]$Text.bendKinds.Vertical }
            default { [string]$Route.bendKinds[$index] }
        }
        $radius = [double]$Route.bendCenterlineRadiiMm[$index]
        'B' + ($index + 1).ToString([Globalization.CultureInfo]::InvariantCulture) + ' ' + $kind + ' R' +
            $radius.ToString('0.###', [Globalization.CultureInfo]::InvariantCulture)
    }

    return $items -join ' | '
}

function Get-ClassificationText {
    param([string]$Classification, $Text)

    switch ($Classification) {
        'Horizontal' { return [string]$Text.classifications.Horizontal }
        'Vertical' { return [string]$Text.classifications.Vertical }
        'Mixed' { return [string]$Text.classifications.Mixed }
        default { return $Classification }
    }
}

function Draw-KeyValue {
    param(
        [System.Drawing.Graphics]$Graphics,
        [string]$Label,
        [string]$Value,
        [float]$X,
        [float]$Y,
        [System.Drawing.Font]$LabelFont,
        [System.Drawing.Font]$ValueFont,
        [System.Drawing.Brush]$MutedBrush,
        [System.Drawing.Brush]$InkBrush
    )

    $Graphics.DrawString($Label, $LabelFont, $MutedBrush, $X, $Y)
    $Graphics.DrawString($Value, $ValueFont, $InkBrush, $X + 152, $Y)
}

function Test-RawImageContent {
    param([Parameter(Mandatory = $true)] [string]$Path)

    $bitmap = [System.Drawing.Bitmap]::new($Path)
    try {
        if ($bitmap.Width -ne 1800 -or $bitmap.Height -ne 1200) {
            throw "Raw image must be 1800x1200: $Path"
        }

        $darkSamples = 0
        $distinctColors = [System.Collections.Generic.HashSet[int]]::new()
        for ($y = 0; $y -lt $bitmap.Height; $y += 30) {
            for ($x = 0; $x -lt $bitmap.Width; $x += 30) {
                $color = $bitmap.GetPixel($x, $y)
                $null = $distinctColors.Add($color.ToArgb())
                if (($color.R + $color.G + $color.B) -lt 600) {
                    $darkSamples++
                }
            }
        }

        if ($darkSamples -lt 25 -or $distinctColors.Count -lt 40) {
            throw "Raw image appears blank or lacks rendered geometry: $Path"
        }

        return [pscustomobject]@{
            DarkSamples = $darkSamples
            DistinctSampleColors = $distinctColors.Count
        }
    }
    finally {
        $bitmap.Dispose()
    }
}

$rawDirectoryPath = Get-DeliveryFullPath $RawDirectory
$outputDirectoryPath = Get-DeliveryFullPath $OutputDirectory
$contactSheetPath = Get-DeliveryFullPath $ContactSheet
$manifestPath = Get-DeliveryFullPath $Manifest
$reportPath = Get-DeliveryFullPath $Report
$stepDirectoryPath = Get-DeliveryFullPath $StepDirectory
$labelsPath = Get-DeliveryFullPath $Labels

if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
    throw "Acceptance report was not found: $reportPath"
}
if (-not (Test-Path -LiteralPath $rawDirectoryPath -PathType Container)) {
    throw "Raw image directory was not found: $rawDirectoryPath"
}
if (-not (Test-Path -LiteralPath $stepDirectoryPath -PathType Container)) {
    throw "STEP directory was not found: $stepDirectoryPath"
}
if (-not (Test-Path -LiteralPath $labelsPath -PathType Leaf)) {
    throw "Validation label file was not found: $labelsPath"
}

$reportData = Get-Content -LiteralPath $reportPath -Raw -Encoding UTF8 | ConvertFrom-Json
$text = Get-Content -LiteralPath $labelsPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($reportData.status -ne 'PASS') {
    throw "Acceptance report is not PASS: $reportPath"
}

$passedChecks = @($reportData.acceptanceChecks | Where-Object passed -eq $true).Count
$totalChecks = @($reportData.acceptanceChecks).Count
if ($passedChecks -ne $totalChecks) {
    throw "Acceptance checks are incomplete: $passedChecks/$totalChecks passed."
}

$scenarioDefinitions = @(
    [pscustomobject]@{
        Key = 'horizontal'
        Model = 'Busbar_01_Horizontal'
    },
    [pscustomobject]@{
        Key = 'vertical'
        Model = 'Busbar_02_Vertical'
    },
    [pscustomobject]@{
        Key = 'mixed'
        Model = 'Busbar_03_Mixed'
    },
    [pscustomobject]@{
        Key = 'obstacle'
        Model = 'Busbar_04_Obstacle_Detour'
    },
    [pscustomobject]@{
        Key = 'arbitrary'
        Model = 'Busbar_05_Arbitrary_Frame'
    }
)

$scenarios = foreach ($definition in $scenarioDefinitions) {
    $localized = @($text.scenarios | Where-Object key -eq $definition.Key)
    if ($localized.Count -ne 1) {
        throw "Expected one localized scenario label for $($definition.Key); found $($localized.Count)."
    }

    [pscustomobject]@{
        Key = $definition.Key
        Model = $definition.Model
        Title = [string]$localized[0].title
        ContactLabel = [string]$localized[0].contactLabel
        Requirement = [string]$localized[0].requirement
        EngineeringNote = [string]$localized[0].note
    }
}

$viewCodes = @{
    Isometric = 'ISO'
    Front = 'FRONT'
    Top = 'TOP'
    Right = 'RIGHT'
}
$views = foreach ($localizedView in $text.views) {
    if (-not $viewCodes.ContainsKey([string]$localizedView.name)) {
        throw "Unknown localized view name: $($localizedView.name)"
    }

    [pscustomobject]@{
        Name = [string]$localizedView.name
        ShortName = [string]$viewCodes[[string]$localizedView.name]
        Label = [string]$localizedView.label
        ContactLabel = [string]$localizedView.contactLabel
        Check = [string]$localizedView.check
    }
}

$expectedNames = @()
foreach ($scenario in $scenarios) {
    foreach ($view in $views) {
        $expectedNames += $scenario.Model + '_' + $view.Name + '.png'
    }
}

New-Item -ItemType Directory -Path $outputDirectoryPath -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $contactSheetPath) -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $manifestPath) -Force | Out-Null

$unexpectedOutputs = @(Get-ChildItem -LiteralPath $outputDirectoryPath -File -Filter '*.png' |
    Where-Object { $expectedNames -notcontains $_.Name })
if ($unexpectedOutputs.Count -gt 0) {
    throw "Validation image directory contains an unexpected PNG: $($unexpectedOutputs[0].FullName)"
}

foreach ($name in $expectedNames) {
    $target = Join-Path $outputDirectoryPath $name
    if ((Test-Path -LiteralPath $target) -and -not $Overwrite) {
        throw "Validation plate already exists: $target. Pass -Overwrite to replace it."
    }
}
if ((Test-Path -LiteralPath $contactSheetPath) -and -not $Overwrite) {
    throw "Validation contact sheet already exists: $contactSheetPath. Pass -Overwrite to replace it."
}
if ((Test-Path -LiteralPath $manifestPath) -and -not $Overwrite) {
    throw "Validation manifest already exists: $manifestPath. Pass -Overwrite to replace it."
}

Add-Type -AssemblyName System.Drawing
$backgroundColor = [System.Drawing.Color]::White
$panelColor = [System.Drawing.Color]::White
$inkColor = [System.Drawing.ColorTranslator]::FromHtml('#202020')
$mutedColor = [System.Drawing.ColorTranslator]::FromHtml('#505050')
$borderColor = [System.Drawing.ColorTranslator]::FromHtml('#8C8C8C')
$copperColor = [System.Drawing.ColorTranslator]::FromHtml('#303030')
$passColor = [System.Drawing.ColorTranslator]::FromHtml('#202020')
$lightGreenColor = [System.Drawing.ColorTranslator]::FromHtml('#F2F2F2')
$lightCopperColor = [System.Drawing.ColorTranslator]::FromHtml('#E7E7E7')

$eyebrowFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 14, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$titleFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 28, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$subtitleFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 16, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$sectionFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 17, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$labelFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 14, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$valueFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 14, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$noteFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 15, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$smallFont = [System.Drawing.Font]::new('Consolas', 12, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$footerFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 12, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$passFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 17, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$contactLabelFont = [System.Drawing.Font]::new('Microsoft YaHei UI', 13, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)

$inkBrush = [System.Drawing.SolidBrush]::new($inkColor)
$mutedBrush = [System.Drawing.SolidBrush]::new($mutedColor)
$copperBrush = [System.Drawing.SolidBrush]::new($copperColor)
$passBrush = [System.Drawing.SolidBrush]::new($passColor)
$lightGreenBrush = [System.Drawing.SolidBrush]::new($lightGreenColor)
$lightCopperBrush = [System.Drawing.SolidBrush]::new($lightCopperColor)
$panelBrush = [System.Drawing.SolidBrush]::new($panelColor)
$borderPen = [System.Drawing.Pen]::new($borderColor, 1)
$copperPen = [System.Drawing.Pen]::new($copperColor, 2)
$pagePen = [System.Drawing.Pen]::new($inkColor, 1)

try {
    $created = @()
    $rawHashes = @()
    $manifestRecords = @()
    $reportHash = (Get-FileHash -LiteralPath $reportPath -Algorithm SHA256).Hash.ToLowerInvariant()

    for ($scenarioIndex = 0; $scenarioIndex -lt $scenarios.Count; $scenarioIndex++) {
        $scenario = $scenarios[$scenarioIndex]
        $routeMatches = @($reportData.routes | Where-Object scenario -eq $scenario.Key)
        if ($routeMatches.Count -ne 1) {
            throw "Expected exactly one report route for scenario $($scenario.Key); found $($routeMatches.Count)."
        }
        $route = $routeMatches[0]

        $stepPath = Join-Path $stepDirectoryPath ($scenario.Model + '.stp')
        if (-not (Test-Path -LiteralPath $stepPath -PathType Leaf)) {
            throw "STEP model was not found: $stepPath"
        }
        $stepHash = (Get-FileHash -LiteralPath $stepPath -Algorithm SHA256).Hash.ToLowerInvariant()

        for ($viewIndex = 0; $viewIndex -lt $views.Count; $viewIndex++) {
            $view = $views[$viewIndex]
            $fileName = $scenario.Model + '_' + $view.Name + '.png'
            $rawPath = Join-Path $rawDirectoryPath $fileName
            $outputPath = Join-Path $outputDirectoryPath $fileName
            if (-not (Test-Path -LiteralPath $rawPath -PathType Leaf)) {
                throw "Raw SolidWorks image was not found: $rawPath"
            }

            $rawQuality = Test-RawImageContent $rawPath
            $rawHash = (Get-FileHash -LiteralPath $rawPath -Algorithm SHA256).Hash.ToLowerInvariant()
            $rawHashes += $rawHash
            $sourceImage = [System.Drawing.Image]::FromFile($rawPath)
            $canvas = [System.Drawing.Bitmap]::new(1800, 1200)
            $graphics = [System.Drawing.Graphics]::FromImage($canvas)
            try {
                $graphics.Clear($backgroundColor)
                $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
                $graphics.DrawRectangle($pagePen, 15, 15, 1770, 1170)

                $evidenceNumber = ($scenarioIndex * 4) + $viewIndex + 1
                $evidenceId = 'SW-' + $evidenceNumber.ToString('00') + '-' + $view.ShortName
                $graphics.DrawLine($copperPen, 30, 132, 1770, 132)
                $graphics.DrawString([string]$text.page.record + '  |  ' + $evidenceId, $eyebrowFont, $mutedBrush, 30, 34)
                $graphics.DrawString($scenario.Title + '  |  ' + $view.Label, $titleFont, $inkBrush, 30, 61)
                $graphics.DrawString([string]$text.page.requirementPrefix + $scenario.Requirement, $subtitleFont, $mutedBrush, 32, 101)

                $graphics.DrawRectangle($pagePen, 1605, 48, 165, 45)
                $graphics.DrawString([string]$text.page.conclusion + [string]$text.page.pass, $passFont, $passBrush, 1624, 58)

                $imageFrame = [System.Drawing.Rectangle]::new(30, 145, 1225, 835)
                $graphics.FillRectangle($panelBrush, $imageFrame)
                $graphics.DrawRectangle($borderPen, $imageFrame)
                $graphics.DrawString([string]$text.page.actualCapture, $eyebrowFont, $mutedBrush, 52, 160)

                $availableWidth = 1185.0
                $availableHeight = 760.0
                $scale = [math]::Min($availableWidth / $sourceImage.Width, $availableHeight / $sourceImage.Height)
                $drawWidth = [int]($sourceImage.Width * $scale)
                $drawHeight = [int]($sourceImage.Height * $scale)
                $drawX = 50 + [int](($availableWidth - $drawWidth) / 2)
                $drawY = 195 + [int](($availableHeight - $drawHeight) / 2)
                $graphics.DrawImage($sourceImage, $drawX, $drawY, $drawWidth, $drawHeight)

                $panel = [System.Drawing.Rectangle]::new(1280, 145, 490, 835)
                $graphics.FillRectangle($panelBrush, $panel)
                $graphics.DrawRectangle($borderPen, $panel)

                $classification = Get-ClassificationText ([string]$route.classification) $text
                $bendSequence = Get-BendSequence $route $text
                $pointCount = @($route.pointsMm).Count
                $segmentCount = $pointCount - 1
                $bendCount = @($route.bendKinds).Count

                $graphics.FillRectangle($lightCopperBrush, 1305, 168, 440, 34)
                $graphics.DrawRectangle($borderPen, 1305, 168, 440, 34)
                $graphics.DrawString([string]$text.page.routeGeometry, $sectionFont, $inkBrush, 1318, 173)
                Draw-KeyValue $graphics ([string]$text.metrics.classification) $classification 1318 216 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.path) ($pointCount.ToString() + ' ' + [string]$text.metrics.points + ' / ' + $segmentCount.ToString() + ' ' + [string]$text.metrics.segments) 1318 245 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.bends) ($bendCount.ToString() + ' ' + [string]$text.metrics.count) 1318 274 $labelFont $valueFont $mutedBrush $inkBrush
                $graphics.DrawString([string]$text.metrics.bendSequence, $labelFont, $mutedBrush, 1318, 306)
                $graphics.DrawString(
                    $bendSequence,
                    $valueFont,
                    $inkBrush,
                    [System.Drawing.RectangleF]::new(1318, 331, 420, 66))

                $graphics.FillRectangle($lightCopperBrush, 1305, 405, 440, 34)
                $graphics.DrawRectangle($borderPen, 1305, 405, 440, 34)
                $graphics.DrawString([string]$text.page.measuredQuality, $sectionFont, $inkBrush, 1318, 410)
                Draw-KeyValue $graphics ([string]$text.metrics.solidBodies) ([string]$route.solidBodyCount + ' / ' + [string]$text.page.pass) 1318 452 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.volumeError) (Format-PercentValue ([double]$route.volumeErrorPercent)) 1318 481 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.endpointPosition) (Format-ErrorValue ([double]$route.maximumEndpointPositionErrorMm) 'mm') 1318 510 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.endpointDirection) (Format-ErrorValue ([double]$route.maximumEndpointDirectionErrorDegrees) 'deg') 1318 539 $labelFont $valueFont $mutedBrush $inkBrush

                $graphics.FillRectangle($lightGreenBrush, 1305, 581, 440, 34)
                $graphics.DrawRectangle($borderPen, 1305, 581, 440, 34)
                $graphics.DrawString([string]$text.page.assemblyAcceptance, $sectionFont, $inkBrush, 1318, 586)
                Draw-KeyValue $graphics ([string]$text.metrics.resolvedComponents) ([string]$reportData.outputs.portableReopen.resolvedComponentCount + '/' + [string]$reportData.outputs.portableReopen.componentCount) 1318 628 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.finalInterference) ([string]$reportData.interferenceValidation.finalState.count + ' ' + [string]$text.metrics.count) 1318 657 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.missingOutside) ([string]$reportData.outputs.portableReopen.missingReferenceCount + ' / ' + [string]$reportData.outputs.portableReopen.outsidePackageReferenceCount) 1318 686 $labelFont $valueFont $mutedBrush $inkBrush
                Draw-KeyValue $graphics ([string]$text.metrics.relocatedReopen) $(if ($reportData.outputs.portableReopen.relocatedPackageAudit) { [string]$text.page.pass } else { [string]$text.page.fail }) 1318 715 $labelFont $valueFont $mutedBrush $inkBrush

                $graphics.DrawString([string]$text.page.viewCheck, $sectionFont, $inkBrush, 1318, 764)
                $graphics.DrawString(
                    $view.Check,
                    $noteFont,
                    $inkBrush,
                    [System.Drawing.RectangleF]::new(1318, 793, 420, 62))
                $graphics.DrawString([string]$text.page.designNote, $sectionFont, $inkBrush, 1318, 868)
                $graphics.DrawString(
                    $scenario.EngineeringNote,
                    $noteFont,
                    $inkBrush,
                    [System.Drawing.RectangleF]::new(1318, 897, 420, 70))

                $graphics.DrawString([string]$text.page.traceability, $sectionFont, $inkBrush, 30, 1003)
                $graphics.DrawString('STEP  02_Model/STEP/' + $scenario.Model + '.stp', $smallFont, $inkBrush, 30, 1035)
                $graphics.DrawString('STEP SHA  ' + $stepHash.Substring(0, 16) + '   RAW SHA  ' + $rawHash.Substring(0, 16), $smallFont, $mutedBrush, 30, 1061)
                $graphics.DrawString('REPORT SHA  ' + $reportHash.Substring(0, 16) + '   ' + [string]$text.metrics.rawCheck + '  dark=' + $rawQuality.DarkSamples + ' colors=' + $rawQuality.DistinctSampleColors, $footerFont, $mutedBrush, 30, 1087)
                $graphics.DrawString(
                    'SolidWorks ' + $reportData.solidWorks.revision + '  |  ' + [string]$text.metrics.reportSchema + ' ' + $reportData.schemaVersion +
                    '  |  ' + [string]$text.metrics.checks + ' ' + $passedChecks + '/' + $totalChecks + '  |  ' + [string]$text.metrics.routes + ' 5  |  ' + [string]$text.metrics.finalInterference + ' 0',
                    $footerFont,
                    $mutedBrush,
                    30,
                    1134)

                if (Test-Path -LiteralPath $outputPath) {
                    Remove-Item -LiteralPath $outputPath -Force
                }
                $canvas.Save($outputPath, [System.Drawing.Imaging.ImageFormat]::Png)
                $created += $outputPath
                $plateHash = (Get-FileHash -LiteralPath $outputPath -Algorithm SHA256).Hash.ToLowerInvariant()
                $manifestRecords += [ordered]@{
                    evidenceId = $evidenceId
                    model = $scenario.Model
                    scenario = $scenario.Key
                    view = $view.Name
                    imageFile = '03_Evidence/Final/validation_images/' + $fileName
                    rawImageFile = 'work/validation-raw/' + $fileName
                    stepFile = '02_Model/STEP/' + $scenario.Model + '.stp'
                    stepSha256 = $stepHash
                    rawImageSha256 = $rawHash
                    imageSha256 = $plateHash
                    dimensions = [ordered]@{
                        width = 1800
                        height = 1200
                    }
                }
            }
            finally {
                $graphics.Dispose()
                $canvas.Dispose()
                $sourceImage.Dispose()
            }
        }
    }

    $outputFiles = @(Get-ChildItem -LiteralPath $outputDirectoryPath -File -Filter '*.png' | Sort-Object Name)
    $nameDifference = @(Compare-Object ($expectedNames | Sort-Object) ($outputFiles.Name | Sort-Object))
    if ($created.Count -ne 20 -or $outputFiles.Count -ne 20 -or $nameDifference.Count -ne 0) {
        throw "Expected exactly the 20 named validation plates; created $($created.Count), directory contains $($outputFiles.Count)."
    }

    $outputHashes = @($outputFiles | Get-FileHash -Algorithm SHA256)
    if (@($outputHashes.Hash | Select-Object -Unique).Count -ne 20) {
        throw 'Validation plate SHA256 hashes are not unique.'
    }
    if (@($rawHashes | Select-Object -Unique).Count -ne 20) {
        throw 'Raw SolidWorks image SHA256 hashes are not unique.'
    }

    foreach ($file in $outputFiles) {
        $image = [System.Drawing.Image]::FromFile($file.FullName)
        try {
            if ($image.Width -ne 1800 -or $image.Height -ne 1200 -or $file.Length -lt 100000) {
                throw "Validation plate failed image QA: $($file.FullName)"
            }
        }
        finally {
            $image.Dispose()
        }
    }

    $contactWidth = 1800
    $contactHeight = 1670
    $cellWidth = 450
    $cellHeight = 320
    $contact = [System.Drawing.Bitmap]::new($contactWidth, $contactHeight)
    $contactGraphics = [System.Drawing.Graphics]::FromImage($contact)
    try {
        $contactGraphics.Clear($backgroundColor)
        $contactGraphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $contactGraphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $contactGraphics.DrawRectangle($pagePen, 8, 8, $contactWidth - 17, $contactHeight - 17)
        $contactGraphics.DrawString([string]$text.page.contactSheetTitle, $sectionFont, $inkBrush, 20, 10)

        $plateIndex = 0
        for ($row = 0; $row -lt 5; $row++) {
            for ($column = 0; $column -lt 4; $column++) {
                $scenario = $scenarios[$row]
                $view = $views[$column]
                $platePath = Join-Path $outputDirectoryPath ($scenario.Model + '_' + $view.Name + '.png')
                $plate = [System.Drawing.Image]::FromFile($platePath)
                try {
                    $x = $column * $cellWidth + 5
                    $y = 50 + ($row * $cellHeight)
                    $contactGraphics.DrawImage($plate, $x, $y, 440, 293)
                    $label = ($plateIndex + 1).ToString('00') + '  ' + $scenario.ContactLabel + ' / ' + $view.ContactLabel
                    $contactGraphics.DrawString($label, $contactLabelFont, $inkBrush, $x + 5, $y + 294)
                }
                finally {
                    $plate.Dispose()
                }
                $plateIndex++
            }
        }

        if (Test-Path -LiteralPath $contactSheetPath) {
            Remove-Item -LiteralPath $contactSheetPath -Force
        }
        $contact.Save($contactSheetPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $contactGraphics.Dispose()
        $contact.Dispose()
    }

    $contactFile = Get-Item -LiteralPath $contactSheetPath
    $contactImage = [System.Drawing.Image]::FromFile($contactSheetPath)
    try {
        if ($contactImage.Width -ne $contactWidth -or $contactImage.Height -ne $contactHeight -or $contactFile.Length -lt 100000) {
            throw "Validation contact sheet failed image QA: $contactSheetPath"
        }
    }
    finally {
        $contactImage.Dispose()
    }

    if ($manifestRecords.Count -ne 20 -or
        @($manifestRecords.evidenceId | Select-Object -Unique).Count -ne 20 -or
        @($manifestRecords.imageSha256 | Select-Object -Unique).Count -ne 20) {
        throw 'Validation manifest records are incomplete or not unique.'
    }

    $manifestData = [ordered]@{
        schemaVersion = '1.0'
        source = [ordered]@{
            description = [string]$text.source.description
            rawCapture = [string]$text.source.rawCapture
            overlayData = '03_Evidence/Final/acceptance_report.json'
            acceptanceReportSha256 = $reportHash
        }
        imageCount = 20
        contactSheet = '03_Evidence/Final/validation_contact_sheet.png'
        records = $manifestRecords
    }
    if (Test-Path -LiteralPath $manifestPath) {
        Remove-Item -LiteralPath $manifestPath -Force
    }
    $manifestData | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
    $manifestReadback = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($manifestReadback.imageCount -ne 20 -or @($manifestReadback.records).Count -ne 20) {
        throw "Validation manifest failed readback verification: $manifestPath"
    }
    $manifestHash = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()

    Write-Output 'status=plated'
    Write-Output "rawDirectory=$rawDirectoryPath"
    Write-Output "outputDirectory=$outputDirectoryPath"
    Write-Output "contactSheet=$contactSheetPath"
    Write-Output "manifest=$manifestPath"
    Write-Output "manifestSha256=$manifestHash"
    Write-Output 'imageCount=20'
    Write-Output 'dimensions=1800x1200'
    Write-Output 'uniqueRawHashes=20'
    Write-Output 'uniquePlateHashes=20'
    foreach ($hash in $outputHashes) {
        Write-Output ('plate=' + (Split-Path -Leaf $hash.Path) + ';sha256=' + $hash.Hash.ToLowerInvariant())
    }
}
finally {
    $eyebrowFont.Dispose()
    $titleFont.Dispose()
    $subtitleFont.Dispose()
    $sectionFont.Dispose()
    $labelFont.Dispose()
    $valueFont.Dispose()
    $noteFont.Dispose()
    $smallFont.Dispose()
    $footerFont.Dispose()
    $passFont.Dispose()
    $contactLabelFont.Dispose()
    $inkBrush.Dispose()
    $mutedBrush.Dispose()
    $copperBrush.Dispose()
    $passBrush.Dispose()
    $lightGreenBrush.Dispose()
    $lightCopperBrush.Dispose()
    $panelBrush.Dispose()
    $borderPen.Dispose()
    $copperPen.Dispose()
    $pagePen.Dispose()
}
