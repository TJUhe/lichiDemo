# SolidWorks adapter

This project is a .NET 9 Windows, x64 command-line adapter for
SolidWorks 2024. It connects to an already running SolidWorks process, creates
a single-body rectangular sweep from an orthogonal 3D centerline, saves an
editable `.SLDPRT`, and can export the active part as STEP.

The `plan` and `plan-demo` commands call `BusbarAutomation.Core` directly. They resolve
component-port frames, routing constraints, and obstacles into a JSON request
that the same executable consumes with `create`. Each corner carries its own
centerline radius: flat/horizontal bends use `inside radius + width / 2`, and
edge/vertical bends use `inside radius + thickness / 2`.

The implementation uses only the installed SolidWorks interop assemblies. A
local build copies them into the ignored `bin` directory so the CLI can run;
the DLLs are not tracked or redistributed by this repository.

## Build

Run from PowerShell with the .NET 9 SDK:

```powershell
dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj -c Release
```

The project reads the SolidWorks 2024 install folder from the registry. For a
non-standard registration, pass the directory explicitly:

```powershell
dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj -c Release `
  -p:SolidWorksInstallDir="D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"
```

## Run

Start SolidWorks 2024 and wait for its main window. Then verify the COM link:

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe probe
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe documents
```

Generate the complete acceptance assembly in one command. It creates five
routes, ten terminal-component instances, one real obstacle component, STEP
exports, an isometric preview, and a JSON acceptance report. The report proves
the interference detector with a temporary collision before checking the final
assembly has zero interferences. It also copies the package to a randomized
temporary path and reopens it there to audit portability:

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe create-demo-assembly `
  --output-dir .\work\final_v2
```

When repeating an overwrite while generated target documents are still open,
the adapter protects unsaved changes by default. Only after confirming those
changes may be discarded, add both `--overwrite` and
`--discard-open-target-changes`.

For arbitrary components, edit `samples/planning-request.json`. The additional
`samples/planning-request-arbitrary-frame.json` proves a routing frame rotated
about multiple global axes. Each file describes both ports in component-local
coordinates, each component's rigid assembly
transform, the section, process rules, optional AABB obstacles, and an optional
routing envelope. Plan and validate it without opening SolidWorks:

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe plan `
  --input .\src\BusbarAutomation.SolidWorks\samples\planning-request.json `
  --output .\work\planned-route.json `
  --overwrite

.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe validate `
  --input .\work\planned-route.json
```

Plan a mixed-bend route with Core, validate it without SolidWorks, and then
create the part and STEP file:

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe plan-demo `
  --scenario mixed `
  --output .\mixed-core.json `
  --overwrite

.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe validate `
  --input .\mixed-core.json

.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe create `
  --input .\mixed-core.json `
  --output .\work\Busbar_Mixed_Demo.SLDPRT `
  --step .\work\Busbar_Mixed_Demo.step `
  --preview .\work\Busbar_Mixed_Demo.bmp `
  --overwrite
```

The generated part or final assembly remains open in SolidWorks for inspection.

Valid `plan-demo` scenarios are `horizontal`, `vertical`, `mixed`, `obstacle`,
and `arbitrary`. The last scenario proves a common orthogonal routing frame
that is not aligned with global X/Y/Z. Planning and validation are offline;
only `probe`, `documents`, `create`, and `create-demo-assembly` require a
running SolidWorks process.

Generation fails unless SolidWorks reports exactly one solid body and its
measured volume is within 0.5% of `width × thickness × rounded path length`.
The adapter also measures the generated planar endpoint faces and requires
their port-position error and tangent-direction error to stay within 0.01 mm
and 0.01 degrees respectively.

## Input contract

The high-level planning contract is demonstrated by
`samples/planning-request.json`. `assemblyTransform.rowMajor` contains a 4x4
matrix in the Core library's column-vector convention: rotation in the upper
left 3x3, translation in the fourth column, and a final row of `0, 0, 0, 1`.
Positions and translations are millimetres; direction and normal vectors are
dimensionless.

All JSON coordinates and dimensions are millimetres. `widthMm` and
`thicknessMm` default to `30` and `5`; `centerlineRadiusMm` defaults to `20`.
Legacy hand-written JSON can continue to use that single uniform radius.
Core-generated JSON instead supplies `bendCenterlineRadiiMm`, with exactly one
entry for every retained corner; this array takes precedence over the uniform
radius. `startWideFaceNormal` is an optional `{ "x", "y", "z" }` unit direction
perpendicular to the first segment. Core-generated requests always include it,
and the builder uses it as the initial rectangular profile's wide-face normal.
Legacy JSON without this member retains the previous automatic orientation.

Every retained corner must be a 90-degree turn in one common orthogonal routing
frame, but that frame may be arbitrarily rotated relative to global X/Y/Z. Each
segment must have enough straight length for adjacent fillets. Collinear
forward points are collapsed; duplicate points and 180-degree reversals fail
with an explicit error.

`centerlineRadiusMm` is the fillet radius of the sweep path, not the inside bend
radius of a sheet-metal bend. The result is a true solid sweep with editable 3D
profile/path sketches, not a native sheet-metal feature or flat pattern.

The adapter fixes the initial profile orientation from `startWideFaceNormal`
and uses SolidWorks `FollowPath` transport through subsequent 3D arcs. The
current build does not independently measure and gate the terminal wide-face
rotation within the endpoint plane after a mixed bend. That orientation is not
currently acceptance-gated; doing so would require an assembly-level terminal
frame reference and measurement.
