[CmdletBinding()]
param(
    [string]$OutputDirectory = 'work\final_v2',
    [switch]$Overwrite,
    [switch]$DiscardOpenTargetChanges
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

Push-Location $repositoryRoot
try {
    dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj `
        -c Release -warnaserror
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $adapter = '.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe'
    & $adapter probe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $arguments = @(
        'create-demo-assembly',
        '--output-dir', $OutputDirectory
    )
    if ($Overwrite) {
        $arguments += '--overwrite'
    }
    if ($DiscardOpenTargetChanges) {
        $arguments += '--discard-open-target-changes'
    }

    & $adapter @arguments
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
