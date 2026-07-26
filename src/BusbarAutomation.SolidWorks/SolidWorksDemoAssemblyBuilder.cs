using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace BusbarAutomation.SolidWorks
{
    internal sealed class SolidWorksDemoAssemblyBuilder
    {
        private const double MillimetersToMeters = 0.001;
        private const double MetersToMillimeters = 1000.0;
        private readonly SolidWorksConnection _connection;

        public SolidWorksDemoAssemblyBuilder(SolidWorksConnection connection)
        {
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        }

        public DemoAssemblyBuildResult Build(
            string outputDirectory,
            string partTemplateOverride,
            string assemblyTemplateOverride,
            bool overwrite,
            bool discardOpenTargetChanges = false)
        {
            outputDirectory = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(outputDirectory);

            var assemblyPath = Path.Combine(outputDirectory, "Busbar_Automation_V2.SLDASM");
            var previewPath = Path.Combine(outputDirectory, "Busbar_Automation_V2_Isometric.bmp");
            var reportPath = Path.Combine(outputDirectory, "acceptance_report.json");
            var terminalPartPath = Path.Combine(outputDirectory, "Terminal_Component.SLDPRT");
            var obstaclePartPath = Path.Combine(outputDirectory, "Blocking_Component.SLDPRT");

            var generatedTargets = new List<string>
            {
                assemblyPath,
                previewPath,
                reportPath,
                terminalPartPath,
                obstaclePartPath
            };

            foreach (var placement in CreatePlacements())
            {
                generatedTargets.Add(Path.Combine(outputDirectory, placement.FileStem + ".json"));
                generatedTargets.Add(Path.Combine(outputDirectory, placement.FileStem + ".SLDPRT"));
                generatedTargets.Add(Path.Combine(outputDirectory, placement.FileStem + ".step"));
            }

            var application = _connection.Application;
            EnsureTargets(generatedTargets, overwrite);
            CloseGeneratedDocuments(
                application,
                generatedTargets,
                protectUnsavedChanges: !discardOpenTargetChanges);
            if (overwrite && File.Exists(reportPath))
            {
                File.Delete(reportPath);
            }

            var partTemplate = ResolveTemplate(
                application,
                partTemplateOverride,
                swUserPreferenceStringValue_e.swDefaultTemplatePart,
                "gb_part.prtdot");
            var assemblyTemplate = ResolveTemplate(
                application,
                assemblyTemplateOverride,
                swUserPreferenceStringValue_e.swDefaultTemplateAssembly,
                "gb_assembly.asmdot");

            var terminal = CreateCenteredBoxPart(
                application,
                partTemplate,
                terminalPartPath,
                60.0,
                60.0,
                25.0,
                "Terminal_Component_60x60x25",
                new[] { 0.20, 0.24, 0.28, 0.65, 0.65, 0.20, 0.20, 0.0, 0.0 });
            application.CloseDoc(Path.GetFileName(terminalPartPath));
            _ = CreateCenteredBoxPart(
                application,
                partTemplate,
                obstaclePartPath,
                30.0,
                60.0,
                50.0,
                "Blocking_Component_30x60x50",
                new[] { 0.76, 0.12, 0.08, 0.68, 0.65, 0.20, 0.20, 0.0, 0.0 });
            application.CloseDoc(Path.GetFileName(obstaclePartPath));

            var busbarBuilder = new SolidWorksBusbarBuilder(application);
            var routeBuilds = new List<RouteBuildContext>();
            foreach (var placement in CreatePlacements())
            {
                var request = DemoRoutePlanner.Plan(placement.Scenario);
                var requestPath = Path.Combine(outputDirectory, placement.FileStem + ".json");
                request.Save(requestPath);

                var prepared = OrthogonalPath.Prepare(request);
                var partPath = Path.Combine(outputDirectory, placement.FileStem + ".SLDPRT");
                var stepPath = Path.Combine(outputDirectory, placement.FileStem + ".step");
                var buildResult = busbarBuilder.Build(
                    request,
                    partPath,
                    stepPath,
                    null,
                    partTemplate);
                routeBuilds.Add(new RouteBuildContext(
                    placement,
                    request,
                    prepared,
                    requestPath,
                    buildResult));
                application.CloseDoc(Path.GetFileName(partPath));
            }

            var assemblyModel = application.INewDocument2(
                assemblyTemplate,
                (int)swDwgPaperSizes_e.swDwgPaperA4size,
                0.0,
                0.0);
            var assembly = assemblyModel as AssemblyDoc;
            if (assemblyModel == null || assembly == null)
            {
                throw new InvalidOperationException("SolidWorks failed to create the demo assembly document.");
            }

            SaveDocument(assemblyModel, assemblyPath);

            var insertedComponents = new List<Component2>();
            var routeReports = new List<RouteReport>();
            Component2 plannedObstacleComponent = null;
            RouteBuildContext obstacleRoute = null;

            foreach (var context in routeBuilds)
            {
                var placementTransform = CreateRigidTransformZ(
                    application,
                    DegreesToRadians(context.Placement.RotationAboutZDegrees),
                    context.Placement.TranslationMm.X * MillimetersToMeters,
                    context.Placement.TranslationMm.Y * MillimetersToMeters,
                    context.Placement.TranslationMm.Z * MillimetersToMeters);
                var busbarComponent = AddComponent(
                    application,
                    assemblyModel,
                    assembly,
                    context.BuildResult.PartPath,
                    placementTransform,
                    context.Placement.FileStem);
                insertedComponents.Add(busbarComponent);

                var startPointMeters = context.Prepared.Points[0];
                var endPointMeters = context.Prepared.Points[context.Prepared.Points.Count - 1];
                var startPointMm = startPointMeters * MetersToMillimeters;
                var endPointMm = endPointMeters * MetersToMillimeters;
                var startOutward = (context.Prepared.Points[1] - startPointMeters).Normalized();
                var endOutward = (context.Prepared.Points[context.Prepared.Points.Count - 2] - endPointMeters).Normalized();
                var startNormal = context.Prepared.StartWideFaceNormal;
                var endNormal = GetEndWideFaceNormal(context.Prepared);

                var startTerminalTransform = CreateTerminalTransform(
                    application,
                    context.Placement,
                    startPointMm,
                    startOutward,
                    startNormal,
                    terminal.DepthMm);
                var endTerminalTransform = CreateTerminalTransform(
                    application,
                    context.Placement,
                    endPointMm,
                    endOutward,
                    endNormal,
                    terminal.DepthMm);
                insertedComponents.Add(AddComponent(
                    application,
                    assemblyModel,
                    assembly,
                    terminalPartPath,
                    startTerminalTransform,
                    context.Placement.FileStem + "_Start_Component"));
                insertedComponents.Add(AddComponent(
                    application,
                    assemblyModel,
                    assembly,
                    terminalPartPath,
                    endTerminalTransform,
                    context.Placement.FileStem + "_End_Component"));

                routeReports.Add(CreateRouteReport(
                    context,
                    startOutward,
                    endOutward,
                    startNormal,
                    endNormal,
                    outputDirectory));

                if (string.Equals(context.Placement.Scenario, "obstacle", StringComparison.Ordinal))
                {
                    obstacleRoute = context;
                    var obstacleCenter = new Vector3(85.0, 0.0, 0.0);
                    var finalObstacleTransform = CreatePointTransform(
                        application,
                        context.Placement,
                        obstacleCenter);
                    plannedObstacleComponent = AddComponent(
                        application,
                        assemblyModel,
                        assembly,
                        obstaclePartPath,
                        finalObstacleTransform,
                        "Obstacle_Planner_Input");
                    insertedComponents.Add(plannedObstacleComponent);
                }
            }

            if (plannedObstacleComponent == null || obstacleRoute == null)
            {
                throw new InvalidOperationException("The obstacle scenario was not included in the demo assembly.");
            }

            assemblyModel.ForceRebuild3(false);
            var finalObstacleCenter = new Vector3(85.0, 0.0, 0.0);
            var firstPointMm = obstacleRoute.Prepared.Points[0] * MetersToMillimeters;
            var firstDirection = (obstacleRoute.Prepared.Points[1] - obstacleRoute.Prepared.Points[0]).Normalized();
            var probeCenter = firstPointMm + (firstDirection * 10.0);

            SetTransform(
                plannedObstacleComponent,
                CreatePointTransform(application, obstacleRoute.Placement, probeCenter),
                "intentional obstacle collision probe");
            assemblyModel.ForceRebuild3(false);
            var collisionProbe = DetectInterferences(assembly, "intentional_collision_probe");
            if (collisionProbe.Count < 1)
            {
                throw new InvalidOperationException(
                    "The intentional collision probe found no interference, so the validation chain is not proven.");
            }

            SetTransform(
                plannedObstacleComponent,
                CreatePointTransform(application, obstacleRoute.Placement, finalObstacleCenter),
                "planned obstacle position");
            assemblyModel.ForceRebuild3(false);
            var finalDetection = DetectInterferences(assembly, "final_planned_state");
            if (finalDetection.Count != 0)
            {
                var details = string.Join(
                    "; ",
                    finalDetection.Details.Select(detail =>
                        "[" + string.Join(",", detail.Components) + "] "
                        + detail.VolumeMm3.ToString("0.######", CultureInfo.InvariantCulture) + " mm3"));
                throw new InvalidOperationException(
                    "The final demo assembly contains " + finalDetection.Count.ToString(CultureInfo.InvariantCulture)
                    + " interference(s): " + details + ".");
            }

            SaveCurrentDocument(assemblyModel);
            assemblyModel.ShowNamedView2("*Isometric", (int)swStandardViews_e.swIsometricView);
            assemblyModel.ViewZoomtofit2();
            if (!assemblyModel.SaveBMP(previewPath, 1800, 1100))
            {
                throw new InvalidOperationException("SolidWorks failed to save the final assembly preview.");
            }

            var expectedComponentCount = assembly.GetComponentCount(false);
            CloseGeneratedDocuments(application, generatedTargets);
            var portableAudit = ReopenPortableAssembly(
                application,
                assemblyPath,
                previewPath,
                outputDirectory,
                expectedComponentCount);

            var checks = CreateAcceptanceChecks(
                routeReports,
                routeBuilds,
                collisionProbe,
                portableAudit.Interference,
                portableAudit.Report,
                insertedComponents.Count,
                portableAudit.Report.ResolvedComponentCount);
            var status = checks.All(check => check.Passed) ? "PASS" : "FAIL";
            var report = new DemoAssemblyReport
            {
                SchemaVersion = "2.2",
                GeneratedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                Status = status,
                SolidWorks = new SolidWorksRunReport
                {
                    Revision = _connection.Revision,
                    ProcessId = _connection.ProcessId,
                    AttachedToPreExistingProcess = true
                },
                Outputs = new DemoOutputReport
                {
                    Assembly = Path.GetFileName(assemblyPath),
                    Preview = Path.GetFileName(previewPath),
                    TerminalPart = Path.GetFileName(terminalPartPath),
                    ObstaclePart = Path.GetFileName(obstaclePartPath),
                    ResolvedComponentCount = portableAudit.Report.ResolvedComponentCount,
                    PortableReopen = portableAudit.Report
                },
                Manufacturing = new ManufacturingReport
                {
                    WidthMm = 30.0,
                    ThicknessMm = 5.0,
                    InsideBendRadiusMm = 8.0,
                    MinimumStraightLengthMm = 20.0,
                    ObstacleClearanceMm = 10.0,
                    HorizontalCenterlineRadiusFormula = "8 + 30 / 2 = 23 mm",
                    VerticalCenterlineRadiusFormula = "8 + 5 / 2 = 10.5 mm"
                },
                Routes = routeReports,
                Obstacle = new ObstacleReport
                {
                    Name = "blocking-component",
                    MinimumMm = Point(-15.0 + 85.0, -30.0, -25.0),
                    MaximumMm = Point(15.0 + 85.0, 30.0, 25.0),
                    PlannedClearanceMm = 10.0,
                    ConservativeSectionAllowanceMm = 0.5 * Math.Sqrt((30.0 * 30.0) + (5.0 * 5.0)),
                    RouteScenario = "obstacle"
                },
                InterferenceValidation = new InterferenceValidationReport
                {
                    ApiSequence = new[]
                    {
                        "IAssemblyDoc.ToolsCheckInterference()",
                        "IAssemblyDoc.InterferenceDetectionManager",
                        "IInterferenceDetectionMgr.GetInterferences()",
                        "IInterferenceDetectionMgr.GetInterferenceCount()",
                        "IInterferenceDetectionMgr.Done()"
                    },
                    CollisionProbe = collisionProbe,
                    FinalState = portableAudit.Interference,
                    Pass = collisionProbe.Count >= 1 && portableAudit.Interference.Count == 0
                },
                AcceptanceChecks = checks
            };

            var jsonOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, jsonOptions));
            if (!string.Equals(status, "PASS", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The generated assembly did not pass every acceptance check.");
            }

            return new DemoAssemblyBuildResult
            {
                AssemblyPath = assemblyPath,
                PreviewPath = previewPath,
                ReportPath = reportPath,
                ComponentCount = portableAudit.Report.ResolvedComponentCount,
                FinalInterferenceCount = portableAudit.Interference.Count,
                Busbars = routeBuilds.Select(context => context.BuildResult).ToArray()
            };
        }

        private static IReadOnlyList<ScenarioPlacement> CreatePlacements()
        {
            return new[]
            {
                new ScenarioPlacement("horizontal", "Busbar_01_Horizontal", 0.0, new Vector3(0.0, -190.0, 0.0)),
                new ScenarioPlacement("vertical", "Busbar_02_Vertical", 12.0, new Vector3(330.0, -190.0, 0.0)),
                new ScenarioPlacement("mixed", "Busbar_03_Mixed", 0.0, new Vector3(0.0, 180.0, 0.0)),
                new ScenarioPlacement("obstacle", "Busbar_04_Obstacle_Detour", 0.0, new Vector3(330.0, 180.0, 0.0)),
                new ScenarioPlacement("arbitrary", "Busbar_05_Arbitrary_Frame", 0.0, new Vector3(660.0, 0.0, 0.0))
            };
        }

        private static IReadOnlyList<AcceptanceCheckReport> CreateAcceptanceChecks(
            IReadOnlyList<RouteReport> routeReports,
            IReadOnlyList<RouteBuildContext> routes,
            InterferenceSnapshot collisionProbe,
            InterferenceSnapshot finalDetection,
            PortableReopenReport portableReopen,
            int insertedComponentCount,
            int resolvedComponentCount)
        {
            var classifications = new HashSet<string>(
                routeReports.Select(route => route.Classification),
                StringComparer.OrdinalIgnoreCase);
            return new[]
            {
                Check("route-count", routes.Count == 5, routes.Count + " planned and generated routes"),
                Check("horizontal-bend", classifications.Contains("Horizontal"), "Horizontal route is present"),
                Check("vertical-bend", classifications.Contains("Vertical"), "Vertical route is present"),
                Check("mixed-bend", classifications.Contains("Mixed"), "Mixed route is present"),
                Check("obstacle-route", routeReports.Any(route => route.Scenario == "obstacle" && route.PointsMm.Count >= 4), "Obstacle route contains a real detour"),
                Check(
                    "arbitrary-routing-frame",
                    routeReports.Any(route =>
                        route.Scenario == "arbitrary" &&
                        route.PointsMm.Count >= 2 &&
                        CountChangedCoordinates(route.PointsMm[0], route.PointsMm[1]) >= 2),
                    "A route generated from a non-global-axis installation frame is present"),
                Check("single-solid-bodies", routes.All(route => route.BuildResult.SolidBodyCount == 1), "Every busbar is one SolidWorks solid body"),
                Check("volume-gate", routes.All(route => route.BuildResult.VolumeErrorPercent < 0.5), "Every busbar is below the 0.5% volume-error gate"),
                Check(
                    "endpoint-face-geometry",
                    routes.All(route =>
                        route.BuildResult.MaximumEndpointPositionErrorMm <= 0.01
                        && route.BuildResult.MaximumEndpointDirectionErrorDegrees <= 0.01),
                    "Every swept endpoint face is within 0.01 mm and 0.01 degrees of its planned port"),
                Check("component-transforms", routeReports.Any(route => Math.Abs(route.AssemblyPlacement.RotationAboutZDegrees) > 0.1), "At least one route is rotated and translated in the assembly"),
                Check("interference-detector-probe", collisionProbe.Count >= 1, "Intentional collision was detected before final placement"),
                Check("final-zero-interference", finalDetection.Count == 0, "SolidWorks final interference count is zero"),
                Check("component-resolution", insertedComponentCount == resolvedComponentCount, resolvedComponentCount + " of " + insertedComponentCount + " components resolved"),
                Check("portable-reopen", portableReopen.Pass, "Reopened package has no missing or outside references and zero interference")
            };
        }

        private static AcceptanceCheckReport Check(string id, bool passed, string evidence)
        {
            return new AcceptanceCheckReport { Id = id, Passed = passed, Evidence = evidence };
        }

        private static int CountChangedCoordinates(PointReport start, PointReport end)
        {
            var count = 0;
            if (Math.Abs(end.X - start.X) > 1e-7) count++;
            if (Math.Abs(end.Y - start.Y) > 1e-7) count++;
            if (Math.Abs(end.Z - start.Z) > 1e-7) count++;
            return count;
        }

        private static RouteReport CreateRouteReport(
            RouteBuildContext context,
            Vector3 startOutward,
            Vector3 endOutward,
            Vector3 startNormal,
            Vector3 endNormal,
            string outputDirectory)
        {
            return new RouteReport
            {
                Scenario = context.Placement.Scenario,
                Name = context.Prepared.Name,
                Classification = context.Request.RouteClassification,
                BendKinds = context.Request.BendKinds == null
                    ? Array.Empty<string>()
                    : context.Request.BendKinds.ToArray(),
                BendCenterlineRadiiMm = context.BuildResult.BendCenterlineRadiiMm,
                PointsMm = context.Prepared.Points
                    .Select(point => Point(point * MetersToMillimeters))
                    .ToArray(),
                StartOutwardDirection = Point(startOutward),
                EndOutwardDirection = Point(endOutward),
                StartWideFaceNormal = Point(startNormal),
                EndWideFaceNormal = Point(endNormal),
                AssemblyPlacement = new PlacementReport
                {
                    RotationAboutZDegrees = context.Placement.RotationAboutZDegrees,
                    TranslationMm = Point(context.Placement.TranslationMm)
                },
                RequestJson = Relative(outputDirectory, context.RequestPath),
                Part = Relative(outputDirectory, context.BuildResult.PartPath),
                Step = Relative(outputDirectory, context.BuildResult.StepPath),
                SolidBodyCount = context.BuildResult.SolidBodyCount,
                ExpectedVolumeMm3 = context.BuildResult.ExpectedVolumeCubicMillimeters,
                ActualVolumeMm3 = context.BuildResult.VolumeCubicMillimeters,
                VolumeErrorPercent = context.BuildResult.VolumeErrorPercent,
                MaximumEndpointPositionErrorMm = context.BuildResult.MaximumEndpointPositionErrorMm,
                MaximumEndpointDirectionErrorDegrees = context.BuildResult.MaximumEndpointDirectionErrorDegrees
            };
        }

        private static PointReport Point(Vector3 value)
        {
            return Point(value.X, value.Y, value.Z);
        }

        private static PointReport Point(double x, double y, double z)
        {
            return new PointReport { X = x, Y = y, Z = z };
        }

        private static string Relative(string root, string path)
        {
            return Path.GetRelativePath(root, path).Replace('\\', '/');
        }

        private static Vector3 GetEndWideFaceNormal(PreparedBusbar prepared)
        {
            var normal = prepared.StartWideFaceNormal;
            for (var index = 1; index < prepared.Points.Count - 1; index++)
            {
                var incoming = (prepared.Points[index] - prepared.Points[index - 1]).Normalized();
                var outgoing = (prepared.Points[index + 1] - prepared.Points[index]).Normalized();
                var turnAxis = Vector3.Cross(incoming, outgoing).Normalized();
                normal = Vector3.Cross(turnAxis, normal) + (turnAxis * Vector3.Dot(turnAxis, normal));
            }

            return normal.Normalized();
        }

        private static MathTransform CreateTerminalTransform(
            SldWorks application,
            ScenarioPlacement placement,
            Vector3 portPositionMm,
            Vector3 outward,
            Vector3 wideFaceNormal,
            double terminalDepthMm)
        {
            var worldPort = placement.TransformPoint(portPositionMm);
            var worldOutward = placement.TransformDirection(outward).Normalized();
            var worldNormal = placement.TransformDirection(wideFaceNormal).Normalized();
            var localXAxis = worldNormal;
            var localZAxis = worldOutward;
            var localYAxis = Vector3.Cross(localZAxis, localXAxis).Normalized();
            var center = worldPort - (worldOutward * (terminalDepthMm / 2.0));
            return CreateTransformFromAxes(
                application,
                localXAxis,
                localYAxis,
                localZAxis,
                center * MillimetersToMeters);
        }

        private static MathTransform CreatePointTransform(
            SldWorks application,
            ScenarioPlacement placement,
            Vector3 pointMm)
        {
            var world = placement.TransformPoint(pointMm) * MillimetersToMeters;
            return CreateRigidTransformZ(
                application,
                DegreesToRadians(placement.RotationAboutZDegrees),
                world.X,
                world.Y,
                world.Z);
        }

        private static MathTransform CreateRigidTransformZ(
            SldWorks application,
            double rotationAboutZRadians,
            double xMeters,
            double yMeters,
            double zMeters)
        {
            var cosine = Math.Cos(rotationAboutZRadians);
            var sine = Math.Sin(rotationAboutZRadians);
            return CreateTransform(
                application,
                new[]
                {
                    cosine, sine, 0.0,
                    -sine, cosine, 0.0,
                    0.0, 0.0, 1.0,
                    xMeters, yMeters, zMeters,
                    1.0, 0.0, 0.0, 0.0
                });
        }

        private static MathTransform CreateTransformFromAxes(
            SldWorks application,
            Vector3 localXAxis,
            Vector3 localYAxis,
            Vector3 localZAxis,
            Vector3 translationMeters)
        {
            return CreateTransform(
                application,
                new[]
                {
                    localXAxis.X, localXAxis.Y, localXAxis.Z,
                    localYAxis.X, localYAxis.Y, localYAxis.Z,
                    localZAxis.X, localZAxis.Y, localZAxis.Z,
                    translationMeters.X, translationMeters.Y, translationMeters.Z,
                    1.0, 0.0, 0.0, 0.0
                });
        }

        private static MathTransform CreateTransform(SldWorks application, double[] values)
        {
            var utility = application.GetMathUtility() as MathUtility;
            var transform = utility == null ? null : utility.CreateTransform(values) as MathTransform;
            if (transform == null)
            {
                throw new InvalidOperationException("SolidWorks failed to create a component transform.");
            }

            return transform;
        }

        private static Component2 AddComponent(
            SldWorks application,
            ModelDoc2 assemblyModel,
            AssemblyDoc assembly,
            string partPath,
            MathTransform transform,
            string instanceName)
        {
            var opened = application.GetOpenDocumentByName(partPath) as ModelDoc2;
            var openErrors = 0;
            var openWarnings = 0;
            if (opened == null)
            {
                opened = application.OpenDoc6(
                    partPath,
                    (int)swDocumentTypes_e.swDocPART,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    string.Empty,
                    ref openErrors,
                    ref openWarnings);
            }

            if (opened == null || openErrors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks could not preload component " + partPath + ". Error "
                    + openErrors.ToString(CultureInfo.InvariantCulture) + ".");
            }

            Activate(application, assemblyModel);
            var component = assembly.AddComponent5(
                partPath,
                (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
                string.Empty,
                false,
                string.Empty,
                0.0,
                0.0,
                0.0);
            if (component == null)
            {
                throw new InvalidOperationException("SolidWorks failed to add component: " + partPath + ".");
            }

            SetTransform(component, transform, instanceName);
            component.Name2 = SanitizeComponentName(instanceName);
            assemblyModel.ClearSelection2(true);
            if (!component.Select4(false, null, false))
            {
                throw new InvalidOperationException("SolidWorks could not select component for fixing: " + instanceName + ".");
            }

            assembly.FixComponent();
            assemblyModel.ClearSelection2(true);
            if (!component.IsFixed())
            {
                throw new InvalidOperationException("SolidWorks did not fix component: " + instanceName + ".");
            }

            return component;
        }

        private static void SetTransform(Component2 component, MathTransform transform, string description)
        {
            if (!component.SetTransformAndSolve2(transform))
            {
                throw new InvalidOperationException("SolidWorks failed to position " + description + ".");
            }
        }

        private static string SanitizeComponentName(string value)
        {
            foreach (var invalid in new[] { '@', '/', '\\', ':', '*', '?', '"', '<', '>', '|' })
            {
                value = value.Replace(invalid, '_');
            }

            return value;
        }

        private static PortableAuditContext ReopenPortableAssembly(
            SldWorks application,
            string assemblyPath,
            string previewPath,
            string packageDirectory,
            int expectedComponentCount)
        {
            var auditDirectory = Path.Combine(
                Path.GetTempPath(),
                "BusbarAutomation.V2.PortableAudit." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(auditDirectory);
            foreach (var sourcePath in Directory.EnumerateFiles(packageDirectory))
            {
                File.Copy(
                    sourcePath,
                    Path.Combine(auditDirectory, Path.GetFileName(sourcePath)),
                    true);
            }

            var auditAssemblyPath = Path.Combine(auditDirectory, Path.GetFileName(assemblyPath));
            PortableAuditContext audit;
            try
            {
                audit = AuditPortableAssembly(
                    application,
                    auditAssemblyPath,
                    previewPath,
                    auditDirectory,
                    expectedComponentCount);
                audit.Report.RelocatedPackageAudit = true;
            }
            finally
            {
                var auditTargets = Directory.Exists(auditDirectory)
                    ? Directory.EnumerateFiles(auditDirectory).ToArray()
                    : Array.Empty<string>();
                CloseGeneratedDocuments(application, auditTargets);
                try
                {
                    if (Directory.Exists(auditDirectory))
                    {
                        Directory.Delete(auditDirectory, true);
                    }
                }
                catch (IOException)
                {
                    // A temporary audit copy may remain if SolidWorks has not released a file handle yet.
                }
                catch (UnauthorizedAccessException)
                {
                    // The audit result remains valid even if temporary cleanup is delayed by Windows.
                }
            }

            OpenAssemblyForReview(application, assemblyPath);
            return audit;
        }

        private static PortableAuditContext AuditPortableAssembly(
            SldWorks application,
            string assemblyPath,
            string previewPath,
            string packageDirectory,
            int expectedComponentCount)
        {
            var openErrors = 0;
            var openWarnings = 0;
            var model = application.OpenDoc6(
                assemblyPath,
                (int)swDocumentTypes_e.swDocASSEMBLY,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                string.Empty,
                ref openErrors,
                ref openWarnings);
            var assembly = model as AssemblyDoc;
            if (model == null || assembly == null || openErrors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks could not reopen the portable assembly. Error "
                    + openErrors.ToString(CultureInfo.InvariantCulture) + ", warning "
                    + openWarnings.ToString(CultureInfo.InvariantCulture) + ".");
            }

            Activate(application, model);
            var resolveStatus = assembly.ResolveAllLightWeightComponents(false);
            var firstOpenComponents = Enumerate(assembly.GetComponents(false))
                .OfType<Component2>()
                .ToArray();
            foreach (var component in firstOpenComponents)
            {
                var componentModel = component.GetModelDoc2() as ModelDoc2;
                var componentPath = component.GetPathName();
                if (componentModel == null || string.IsNullOrWhiteSpace(componentPath))
                {
                    continue;
                }

                componentModel.EditRebuild3();
                componentModel.ForceRebuild3(false);
                SaveCurrentDocument(componentModel);
            }

            var rebuildSucceeded = model.EditRebuild3();
            model.ForceRebuild3(false);
            SaveCurrentDocument(model);

            if (openWarnings != 0)
            {
                var firstOpenReferences = firstOpenComponents
                    .Select(component => component.GetPathName())
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Append(assemblyPath)
                    .ToArray();
                CloseGeneratedDocuments(application, firstOpenReferences);
                openErrors = 0;
                openWarnings = 0;
                model = application.OpenDoc6(
                    assemblyPath,
                    (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    string.Empty,
                    ref openErrors,
                    ref openWarnings);
                assembly = model as AssemblyDoc;
                if (model == null || assembly == null || openErrors != 0)
                {
                    throw new InvalidOperationException(
                        "SolidWorks could not reopen the rebuilt portable assembly. Error "
                        + openErrors.ToString(CultureInfo.InvariantCulture) + ", warning "
                        + openWarnings.ToString(CultureInfo.InvariantCulture) + ".");
                }

                Activate(application, model);
                resolveStatus = assembly.ResolveAllLightWeightComponents(false);
                rebuildSucceeded = model.EditRebuild3();
                model.ForceRebuild3(false);
                SaveCurrentDocument(model);
            }

            var components = Enumerate(assembly.GetComponents(false))
                .OfType<Component2>()
                .ToArray();
            var resolvedComponents = components
                .Where(component =>
                {
                    var path = component.GetPathName();
                    return component.GetModelDoc2() is ModelDoc2
                        && !string.IsNullOrWhiteSpace(path)
                        && File.Exists(path);
                })
                .ToArray();
            var references = components
                .Select(component => component.GetPathName())
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var missingCount = components.Count(component =>
            {
                var path = component.GetPathName();
                return string.IsNullOrWhiteSpace(path) || !File.Exists(path);
            });
            var outsideReferences = references
                .Where(path => !IsWithinDirectory(packageDirectory, path))
                .ToArray();
            var outsideCount = outsideReferences.Length;
            var interference = DetectInterferences(assembly, "portable_reopen_final_state");

            model.ShowNamedView2("*Isometric", (int)swStandardViews_e.swIsometricView);
            model.ViewZoomtofit2();
            if (!model.SaveBMP(previewPath, 1800, 1100))
            {
                throw new InvalidOperationException("SolidWorks failed to save the preview after portable-package reopen.");
            }
            SaveCurrentDocument(model);

            var componentCount = components.Length;
            var resolvedComponentCount = resolvedComponents.Length;
            var warningIsSupported = openWarnings == 0
                || openWarnings == (int)swFileLoadWarning_e.swFileLoadWarning_NeedsRegen;
            var report = new PortableReopenReport
            {
                OpenErrorCode = openErrors,
                OpenWarningCode = openWarnings,
                OpenWarningMeaning = openWarnings == 0
                    ? "None"
                    : "swFileLoadWarning_NeedsRegen",
                ResolveStatus = resolveStatus,
                PostOpenRebuildSucceeded = rebuildSucceeded,
                PostOpenSaveSucceeded = true,
                ComponentCount = componentCount,
                ResolvedComponentCount = resolvedComponentCount,
                UnresolvedComponentCount = componentCount - resolvedComponentCount,
                MissingReferenceCount = missingCount,
                OutsidePackageReferenceCount = outsideCount,
                ComponentReferences = references
                    .Select(path => Path.GetRelativePath(packageDirectory, path).Replace('\\', '/'))
                    .ToArray(),
                InterferenceCount = interference.Count,
                Pass = openErrors == 0
                    && warningIsSupported
                    && resolveStatus == 0
                    && rebuildSucceeded
                    && componentCount == expectedComponentCount
                    && resolvedComponentCount == expectedComponentCount
                    && missingCount == 0
                    && outsideCount == 0
                    && interference.Count == 0
            };
            if (!report.Pass)
            {
                throw new InvalidOperationException(
                    "Portable-package reopen failed: resolved components " + resolvedComponentCount + "/" + expectedComponentCount
                    + ", total components " + componentCount
                    + ", open warning " + openWarnings + ", missing references " + missingCount
                    + ", outside references " + outsideCount
                    + ", resolve status " + resolveStatus + ", rebuild " + rebuildSucceeded
                    + ", interferences " + interference.Count + ". Outside paths: "
                    + string.Join("; ", outsideReferences) + ".");
            }

            return new PortableAuditContext(report, interference);
        }

        private static void OpenAssemblyForReview(SldWorks application, string assemblyPath)
        {
            var openErrors = 0;
            var openWarnings = 0;
            var model = application.OpenDoc6(
                assemblyPath,
                (int)swDocumentTypes_e.swDocASSEMBLY,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                string.Empty,
                ref openErrors,
                ref openWarnings);
            var assembly = model as AssemblyDoc;
            if (model == null || assembly == null || openErrors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks could not open the final assembly for review. Error "
                    + openErrors.ToString(CultureInfo.InvariantCulture) + ", warning "
                    + openWarnings.ToString(CultureInfo.InvariantCulture) + ".");
            }

            Activate(application, model);
            assembly.ResolveAllLightWeightComponents(false);
            model.EditRebuild3();
            model.ForceRebuild3(false);
            foreach (var component in Enumerate(assembly.GetComponents(false)).OfType<Component2>())
            {
                if (component.GetModelDoc2() is ModelDoc2 componentModel)
                {
                    componentModel.EditRebuild3();
                    componentModel.ForceRebuild3(false);
                    SaveCurrentDocument(componentModel);
                }
            }

            model.ShowNamedView2("*Isometric", (int)swStandardViews_e.swIsometricView);
            model.ViewZoomtofit2();
            SaveCurrentDocument(model);
        }

        private static bool IsWithinDirectory(string directory, string path)
        {
            var root = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(path);
            return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static InterferenceSnapshot DetectInterferences(AssemblyDoc assembly, string label)
        {
            assembly.ToolsCheckInterference();
            var manager = assembly.InterferenceDetectionManager;
            if (manager == null)
            {
                throw new InvalidOperationException("SolidWorks did not provide InterferenceDetectionManager.");
            }

            try
            {
                manager.TreatCoincidenceAsInterference = false;
                manager.TreatSubAssembliesAsComponents = false;
                manager.IncludeMultibodyPartInterferences = true;
                manager.MakeInterferingPartsTransparent = false;
                manager.CreateFastenersFolder = false;
                manager.IgnoreHiddenBodies = false;
                manager.ShowIgnoredInterferences = false;
                manager.UseTransform = false;

                var raw = manager.GetInterferences();
                var details = new List<InterferenceDetailReport>();
                foreach (var item in Enumerate(raw))
                {
                    var interference = item as IInterference;
                    if (interference == null)
                    {
                        continue;
                    }

                    var componentNames = Enumerate(interference.Components)
                        .OfType<Component2>()
                        .Select(component => component.Name2)
                        .ToArray();
                    details.Add(new InterferenceDetailReport
                    {
                        ComponentCount = interference.GetComponentCount(),
                        Components = componentNames,
                        VolumeMm3 = interference.Volume * 1_000_000_000.0
                    });
                }

                return new InterferenceSnapshot
                {
                    Label = label,
                    Count = manager.GetInterferenceCount(),
                    Details = details
                };
            }
            finally
            {
                manager.Done();
            }
        }

        private static IEnumerable<object> Enumerate(object value)
        {
            if (value is not IEnumerable enumerable)
            {
                yield break;
            }

            foreach (var item in enumerable)
            {
                if (item != null)
                {
                    yield return item;
                }
            }
        }

        private static BoxBuildResult CreateCenteredBoxPart(
            SldWorks application,
            string templatePath,
            string outputPath,
            double widthMm,
            double lengthMm,
            double depthMm,
            string featureName,
            double[] material)
        {
            var model = application.INewDocument2(
                templatePath,
                (int)swDwgPaperSizes_e.swDwgPaperA4size,
                0.0,
                0.0);
            var part = model as PartDoc;
            if (model == null || part == null)
            {
                throw new InvalidOperationException("SolidWorks failed to create support component: " + featureName + ".");
            }

            var plane = FindFirstFeatureByType(model, "RefPlane");
            model.ClearSelection2(true);
            if (plane == null || !plane.Select2(false, 0))
            {
                throw new InvalidOperationException("SolidWorks could not select a reference plane for " + featureName + ".");
            }

            var width = widthMm * MillimetersToMeters;
            var length = lengthMm * MillimetersToMeters;
            var depth = depthMm * MillimetersToMeters;
            var sketchManager = model.SketchManager;
            sketchManager.InsertSketch(true);
            try
            {
                sketchManager.AddToDB = true;
                sketchManager.DisplayWhenAdded = false;
                var halfWidth = width / 2.0;
                var halfLength = length / 2.0;
                RequireSegment(sketchManager.CreateLine(-halfWidth, -halfLength, 0.0, halfWidth, -halfLength, 0.0));
                RequireSegment(sketchManager.CreateLine(halfWidth, -halfLength, 0.0, halfWidth, halfLength, 0.0));
                RequireSegment(sketchManager.CreateLine(halfWidth, halfLength, 0.0, -halfWidth, halfLength, 0.0));
                RequireSegment(sketchManager.CreateLine(-halfWidth, halfLength, 0.0, -halfWidth, -halfLength, 0.0));
            }
            finally
            {
                sketchManager.AddToDB = false;
                sketchManager.DisplayWhenAdded = true;
                if (sketchManager.ActiveSketch != null)
                {
                    sketchManager.InsertSketch(true);
                }
            }

            var sketch = model.IFeatureByPositionReverse(0);
            if (sketch == null)
            {
                throw new InvalidOperationException("SolidWorks did not return the box sketch for " + featureName + ".");
            }

            sketch.Name = featureName + "_Profile";
            model.ClearSelection2(true);
            if (!sketch.Select2(false, 0))
            {
                throw new InvalidOperationException("SolidWorks could not select the box sketch for extrusion.");
            }

            var feature = model.FeatureManager.FeatureExtrusion3(
                false,
                false,
                false,
                (int)swEndConditions_e.swEndCondBlind,
                (int)swEndConditions_e.swEndCondBlind,
                depth / 2.0,
                depth / 2.0,
                false,
                false,
                false,
                false,
                0.0,
                0.0,
                false,
                false,
                false,
                false,
                true,
                true,
                true,
                (int)swStartConditions_e.swStartSketchPlane,
                0.0,
                false);
            if (feature == null)
            {
                throw new InvalidOperationException("SolidWorks rejected the box extrusion for " + featureName + ".");
            }

            feature.Name = featureName;
            model.MaterialPropertyValues = material;
            model.ForceRebuild3(false);
            var bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false) as Array;
            var bodyCount = bodies == null ? 0 : bodies.Length;
            if (bodyCount != 1)
            {
                throw new InvalidOperationException(featureName + " must contain exactly one solid body.");
            }

            SaveDocument(model, outputPath);
            return new BoxBuildResult(outputPath, widthMm, lengthMm, depthMm, bodyCount);
        }

        private static Feature FindFirstFeatureByType(ModelDoc2 model, string typeName)
        {
            var feature = model.FirstFeature() as Feature;
            while (feature != null)
            {
                if (string.Equals(feature.GetTypeName2(), typeName, StringComparison.OrdinalIgnoreCase))
                {
                    return feature;
                }

                feature = feature.GetNextFeature() as Feature;
            }

            return null;
        }

        private static void RequireSegment(SketchSegment segment)
        {
            if (segment == null)
            {
                throw new InvalidOperationException("SolidWorks failed to create a box sketch segment.");
            }
        }

        private static string ResolveTemplate(
            SldWorks application,
            string overridePath,
            swUserPreferenceStringValue_e preference,
            string fallbackName)
        {
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                if (!File.Exists(overridePath))
                {
                    throw new FileNotFoundException("The specified SolidWorks template was not found.", overridePath);
                }

                return overridePath;
            }

            var configured = application.GetUserPreferenceStringValue((int)preference);
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            {
                return configured;
            }

            var fallback = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData),
                "SOLIDWORKS",
                "SOLIDWORKS 2024",
                "templates",
                fallbackName);
            if (!File.Exists(fallback))
            {
                throw new FileNotFoundException("No usable SolidWorks template was found.", fallback);
            }

            return fallback;
        }

        private static void Activate(SldWorks application, ModelDoc2 model)
        {
            var errors = 0;
            var activated = application.ActivateDoc3(
                model.GetTitle(),
                false,
                (int)swRebuildOnActivation_e.swDontRebuildActiveDoc,
                ref errors) as ModelDoc2;
            if (activated == null || errors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks could not activate the demo assembly. Error "
                    + errors.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        private static void SaveDocument(ModelDoc2 model, string outputPath)
        {
            var errors = 0;
            var warnings = 0;
            var saved = model.Extension.SaveAs3(
                outputPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null,
                null,
                ref errors,
                ref warnings);
            if (!saved || errors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks failed to save " + outputPath + ". Error "
                    + errors.ToString(CultureInfo.InvariantCulture) + ", warning "
                    + warnings.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        private static void SaveCurrentDocument(ModelDoc2 model)
        {
            var errors = 0;
            var warnings = 0;
            var saved = model.Save3(
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                ref errors,
                ref warnings);
            if (!saved || errors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks failed to save the current document " + model.GetTitle() + ". Error "
                    + errors.ToString(CultureInfo.InvariantCulture) + ", warning "
                    + warnings.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        private static void EnsureTargets(IEnumerable<string> targets, bool overwrite)
        {
            if (overwrite)
            {
                return;
            }

            var existing = targets.FirstOrDefault(File.Exists);
            if (existing != null)
            {
                throw new CommandLineException("Output already exists: " + existing + ". Pass --overwrite to replace it.");
            }
        }

        private static void CloseGeneratedDocuments(
            SldWorks application,
            IEnumerable<string> targets,
            bool protectUnsavedChanges = false)
        {
            var targetPaths = new HashSet<string>(targets
                .Where(path =>
                    string.Equals(Path.GetExtension(path), ".sldprt", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetExtension(path), ".sldasm", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFullPath)
                .Cast<string>(), StringComparer.OrdinalIgnoreCase);

            var unsavedChangesChecked = !protectUnsavedChanges;
            var maximumCloseAttempts = Math.Max(3, (targetPaths.Count * 3) + 3);
            for (var pass = 0; pass < maximumCloseAttempts; pass++)
            {
                var openTargets = Enumerate(application.GetDocuments())
                    .OfType<ModelDoc2>()
                    .Select(document =>
                    {
                        var path = document.GetPathName();
                        return new
                        {
                            Path = string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFullPath(path),
                            Title = document.GetTitle(),
                            Dirty = protectUnsavedChanges && document.GetSaveFlag()
                        };
                    })
                    .Where(document => targetPaths.Contains(document.Path))
                    .OrderBy(document =>
                        string.Equals(Path.GetExtension(document.Path), ".sldasm", StringComparison.OrdinalIgnoreCase)
                            ? 0
                            : 1)
                    .ToArray();
                if (openTargets.Length == 0)
                {
                    return;
                }

                if (!unsavedChangesChecked)
                {
                    var dirtyTarget = openTargets.FirstOrDefault(document => document.Dirty);
                    if (dirtyTarget != null)
                    {
                        throw new InvalidOperationException(
                            "Refusing to close a generated target with unsaved changes: "
                            + dirtyTarget.Path + ". Save or close it explicitly, then retry.");
                    }

                    unsavedChangesChecked = true;
                }

                var target = openTargets[0];
                application.CloseDoc(Path.GetFileName(target.Path));
            }

            throw new InvalidOperationException(
                "SolidWorks did not close every generated document after "
                + maximumCloseAttempts.ToString(CultureInfo.InvariantCulture) + " attempts.");
        }

        private static double DegreesToRadians(double degrees)
        {
            return degrees * Math.PI / 180.0;
        }

        private sealed class RouteBuildContext
        {
            public RouteBuildContext(
                ScenarioPlacement placement,
                BusbarRequest request,
                PreparedBusbar prepared,
                string requestPath,
                BuildResult buildResult)
            {
                Placement = placement;
                Request = request;
                Prepared = prepared;
                RequestPath = requestPath;
                BuildResult = buildResult;
            }

            public ScenarioPlacement Placement { get; }
            public BusbarRequest Request { get; }
            public PreparedBusbar Prepared { get; }
            public string RequestPath { get; }
            public BuildResult BuildResult { get; }
        }

        private sealed class ScenarioPlacement
        {
            public ScenarioPlacement(
                string scenario,
                string fileStem,
                double rotationAboutZDegrees,
                Vector3 translationMm)
            {
                Scenario = scenario;
                FileStem = fileStem;
                RotationAboutZDegrees = rotationAboutZDegrees;
                TranslationMm = translationMm;
            }

            public string Scenario { get; }
            public string FileStem { get; }
            public double RotationAboutZDegrees { get; }
            public Vector3 TranslationMm { get; }

            public Vector3 TransformPoint(Vector3 point)
            {
                return TransformDirection(point) + TranslationMm;
            }

            public Vector3 TransformDirection(Vector3 vector)
            {
                var radians = DegreesToRadians(RotationAboutZDegrees);
                var cosine = Math.Cos(radians);
                var sine = Math.Sin(radians);
                return new Vector3(
                    (cosine * vector.X) - (sine * vector.Y),
                    (sine * vector.X) + (cosine * vector.Y),
                    vector.Z);
            }
        }

        private sealed class BoxBuildResult
        {
            public BoxBuildResult(string partPath, double widthMm, double lengthMm, double depthMm, int solidBodyCount)
            {
                PartPath = partPath;
                WidthMm = widthMm;
                LengthMm = lengthMm;
                DepthMm = depthMm;
                SolidBodyCount = solidBodyCount;
            }

            public string PartPath { get; }
            public double WidthMm { get; }
            public double LengthMm { get; }
            public double DepthMm { get; }
            public int SolidBodyCount { get; }
        }

        private sealed class PortableAuditContext
        {
            public PortableAuditContext(PortableReopenReport report, InterferenceSnapshot interference)
            {
                Report = report;
                Interference = interference;
            }

            public PortableReopenReport Report { get; }
            public InterferenceSnapshot Interference { get; }
        }
    }
}
