using System;
using System.Collections.Generic;

namespace BusbarAutomation.SolidWorks
{
    internal sealed class DemoAssemblyBuildResult
    {
        public string AssemblyPath { get; set; }
        public string PreviewPath { get; set; }
        public string ReportPath { get; set; }
        public int ComponentCount { get; set; }
        public int FinalInterferenceCount { get; set; }
        public IReadOnlyList<BuildResult> Busbars { get; set; }
    }

    internal sealed class DemoAssemblyReport
    {
        public string SchemaVersion { get; set; }
        public string GeneratedAtUtc { get; set; }
        public string Status { get; set; }
        public SolidWorksRunReport SolidWorks { get; set; }
        public DemoOutputReport Outputs { get; set; }
        public ManufacturingReport Manufacturing { get; set; }
        public IReadOnlyList<RouteReport> Routes { get; set; }
        public ObstacleReport Obstacle { get; set; }
        public InterferenceValidationReport InterferenceValidation { get; set; }
        public IReadOnlyList<AcceptanceCheckReport> AcceptanceChecks { get; set; }
    }

    internal sealed class SolidWorksRunReport
    {
        public string Revision { get; set; }
        public int ProcessId { get; set; }
        public bool AttachedToPreExistingProcess { get; set; }
    }

    internal sealed class DemoOutputReport
    {
        public string Assembly { get; set; }
        public string Preview { get; set; }
        public string TerminalPart { get; set; }
        public string ObstaclePart { get; set; }
        public int ResolvedComponentCount { get; set; }
        public PortableReopenReport PortableReopen { get; set; }
    }

    internal sealed class PortableReopenReport
    {
        public int OpenErrorCode { get; set; }
        public int OpenWarningCode { get; set; }
        public string OpenWarningMeaning { get; set; }
        public bool RelocatedPackageAudit { get; set; }
        public int ResolveStatus { get; set; }
        public bool PostOpenRebuildSucceeded { get; set; }
        public bool PostOpenSaveSucceeded { get; set; }
        public int ComponentCount { get; set; }
        public int ResolvedComponentCount { get; set; }
        public int UnresolvedComponentCount { get; set; }
        public int MissingReferenceCount { get; set; }
        public int OutsidePackageReferenceCount { get; set; }
        public IReadOnlyList<string> ComponentReferences { get; set; }
        public int InterferenceCount { get; set; }
        public bool Pass { get; set; }
    }

    internal sealed class ManufacturingReport
    {
        public double WidthMm { get; set; }
        public double ThicknessMm { get; set; }
        public double InsideBendRadiusMm { get; set; }
        public double MinimumStraightLengthMm { get; set; }
        public double ObstacleClearanceMm { get; set; }
        public string HorizontalCenterlineRadiusFormula { get; set; }
        public string VerticalCenterlineRadiusFormula { get; set; }
    }

    internal sealed class RouteReport
    {
        public string Scenario { get; set; }
        public string Name { get; set; }
        public string Classification { get; set; }
        public IReadOnlyList<string> BendKinds { get; set; }
        public IReadOnlyList<double> BendCenterlineRadiiMm { get; set; }
        public IReadOnlyList<PointReport> PointsMm { get; set; }
        public PointReport StartOutwardDirection { get; set; }
        public PointReport EndOutwardDirection { get; set; }
        public PointReport StartWideFaceNormal { get; set; }
        public PointReport EndWideFaceNormal { get; set; }
        public PlacementReport AssemblyPlacement { get; set; }
        public string RequestJson { get; set; }
        public string Part { get; set; }
        public string Step { get; set; }
        public int SolidBodyCount { get; set; }
        public double ExpectedVolumeMm3 { get; set; }
        public double ActualVolumeMm3 { get; set; }
        public double VolumeErrorPercent { get; set; }
        public double MaximumEndpointPositionErrorMm { get; set; }
        public double MaximumEndpointDirectionErrorDegrees { get; set; }
    }

    internal sealed class PointReport
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    internal sealed class PlacementReport
    {
        public double RotationAboutZDegrees { get; set; }
        public PointReport TranslationMm { get; set; }
    }

    internal sealed class ObstacleReport
    {
        public string Name { get; set; }
        public PointReport MinimumMm { get; set; }
        public PointReport MaximumMm { get; set; }
        public double PlannedClearanceMm { get; set; }
        public double ConservativeSectionAllowanceMm { get; set; }
        public string RouteScenario { get; set; }
    }

    internal sealed class InterferenceValidationReport
    {
        public IReadOnlyList<string> ApiSequence { get; set; }
        public InterferenceSnapshot CollisionProbe { get; set; }
        public InterferenceSnapshot FinalState { get; set; }
        public bool Pass { get; set; }
    }

    internal sealed class InterferenceSnapshot
    {
        public string Label { get; set; }
        public int Count { get; set; }
        public IReadOnlyList<InterferenceDetailReport> Details { get; set; }
    }

    internal sealed class InterferenceDetailReport
    {
        public int ComponentCount { get; set; }
        public IReadOnlyList<string> Components { get; set; }
        public double VolumeMm3 { get; set; }
    }

    internal sealed class AcceptanceCheckReport
    {
        public string Id { get; set; }
        public bool Passed { get; set; }
        public string Evidence { get; set; }
    }
}
