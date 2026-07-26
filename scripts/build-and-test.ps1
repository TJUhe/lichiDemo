[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

Push-Location $repositoryRoot
try {
    dotnet build .\src\BusbarAutomation.SelfTest\BusbarAutomation.SelfTest.csproj -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet run --project .\src\BusbarAutomation.SelfTest\BusbarAutomation.SelfTest.csproj `
        -c Release --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj `
        -c Release -warnaserror
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    Pop-Location
}
