[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Assembly,

    [string]$OutputDirectory = 'work\capture-test',

    [switch]$Overwrite
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

function Get-TaskFullPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$BasePath
    )

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $BasePath $Path))
}

$assemblyPath = Get-TaskFullPath -Path $Assembly -BasePath $repositoryRoot
$outputPath = Get-TaskFullPath -Path $OutputDirectory -BasePath $repositoryRoot
$temporaryRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
$temporaryDirectory = Join-Path $temporaryRoot ('BusbarAutomation.Capture.' + [Guid]::NewGuid().ToString('N'))

$expectedNames = @()
$models = @(
    'Busbar_01_Horizontal',
    'Busbar_02_Vertical',
    'Busbar_03_Mixed',
    'Busbar_04_Obstacle_Detour',
    'Busbar_05_Arbitrary_Frame'
)
$views = @('Isometric', 'Front', 'Top', 'Right')
foreach ($model in $models) {
    foreach ($view in $views) {
        $expectedNames += ($model + '_' + $view)
    }
}

if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
    throw "SolidWorks assembly was not found: $assemblyPath"
}

New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
foreach ($name in $expectedNames) {
    $pngPath = Join-Path $outputPath ($name + '.png')
    if ((Test-Path -LiteralPath $pngPath) -and -not $Overwrite) {
        throw "Validation image already exists: $pngPath. Pass -Overwrite to replace it."
    }
}

New-Item -ItemType Directory -Path $temporaryDirectory | Out-Null
try {
    Push-Location $repositoryRoot
    try {
        dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj `
            -c Release -warnaserror
        if ($LASTEXITCODE -ne 0) {
            throw "SolidWorks adapter build failed with exit code $LASTEXITCODE."
        }

        $adapter = '.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe'
        $arguments = @(
            'capture-validation-images',
            '--assembly', $assemblyPath,
            '--output-dir', $temporaryDirectory,
            '--overwrite'
        )
        & $adapter @arguments
        if ($LASTEXITCODE -ne 0) {
            throw "SolidWorks validation capture failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    $bmpFiles = @(Get-ChildItem -LiteralPath $temporaryDirectory -File -Filter '*.bmp')
    if ($bmpFiles.Count -ne 20) {
        throw "Expected exactly 20 temporary BMP files, found $($bmpFiles.Count)."
    }

    Add-Type -AssemblyName System.Drawing
    foreach ($name in $expectedNames) {
        $bmpPath = Join-Path $temporaryDirectory ($name + '.bmp')
        $pngPath = Join-Path $outputPath ($name + '.png')
        if (-not (Test-Path -LiteralPath $bmpPath -PathType Leaf)) {
            throw "Expected temporary BMP was not generated: $bmpPath"
        }

        if ((Test-Path -LiteralPath $pngPath) -and $Overwrite) {
            Remove-Item -LiteralPath $pngPath -Force
        }

        $image = [System.Drawing.Image]::FromFile($bmpPath)
        try {
            $image.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $image.Dispose()
        }

        $pngFile = Get-Item -LiteralPath $pngPath
        if ($pngFile.Length -eq 0) {
            throw "PNG conversion produced an empty image: $pngPath"
        }
    }

    $pngFiles = @(Get-ChildItem -LiteralPath $outputPath -File -Filter '*.png' |
        Where-Object { $expectedNames -contains $_.BaseName })
    if ($pngFiles.Count -ne 20) {
        throw "Expected exactly 20 validation PNG files, found $($pngFiles.Count)."
    }

    Write-Output 'status=converted'
    Write-Output "assembly=$assemblyPath"
    Write-Output "outputDirectory=$outputPath"
    Write-Output 'imageCount=20'
    $pngFiles | Sort-Object Name | ForEach-Object {
        Write-Output ("image={0};bytes={1}" -f $_.FullName, $_.Length)
    }
}
finally {
    if (Test-Path -LiteralPath $temporaryDirectory) {
        $resolvedTemporary = [System.IO.Path]::GetFullPath($temporaryDirectory)
        if (-not $resolvedTemporary.StartsWith($temporaryRoot, [System.StringComparison]::OrdinalIgnoreCase) -or
            -not ([System.IO.Path]::GetFileName($resolvedTemporary)).StartsWith('BusbarAutomation.Capture.', [System.StringComparison]::Ordinal)) {
            throw "Refusing to clean unexpected temporary path: $resolvedTemporary"
        }

        Get-ChildItem -LiteralPath $resolvedTemporary -File | ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Force
        }
        Remove-Item -LiteralPath $resolvedTemporary -Force
    }
}
