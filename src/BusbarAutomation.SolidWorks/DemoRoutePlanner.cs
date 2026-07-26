using System;
using System.Collections.Generic;
using BusbarAutomation.Core;

namespace BusbarAutomation.SolidWorks
{
    internal static class DemoRoutePlanner
    {
        private static readonly RectangularSection Section = new RectangularSection(30.0, 5.0);
        private static readonly RoutingRules Rules = new RoutingRules(
            minimumStraightLength: 20.0,
            innerBendRadius: 8.0,
            obstacleClearance: 10.0,
            gridMargin: 10.0);

        public static readonly string[] ScenarioNames =
        {
            "horizontal",
            "vertical",
            "mixed",
            "obstacle",
            "arbitrary"
        };

        public static BusbarRequest Plan(string scenario)
        {
            var normalized = (scenario ?? string.Empty).Trim().ToLowerInvariant();
            var planningRequest = CreatePlanningRequest(normalized);
            return Plan(planningRequest, "Busbar_" + ToTitle(normalized) + "_Demo");
        }

        public static BusbarRequest Plan(PlanningRequest planningRequest, string name)
        {
            if (planningRequest == null)
            {
                throw new ArgumentNullException(nameof(planningRequest));
            }

            var result = new RoutePlanner().Plan(planningRequest);
            if (!result.IsSuccess)
            {
                throw new InvalidOperationException(
                    "Core planner failed: "
                    + result.FailureCode + " - " + result.Message);
            }

            return ToAdapterRequest(
                string.IsNullOrWhiteSpace(name) ? "Busbar_Planned_Route" : name.Trim(),
                planningRequest,
                result.Route);
        }

        private static PlanningRequest CreatePlanningRequest(string scenario)
        {
            switch (scenario)
            {
                case "horizontal":
                    return Request(
                        Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
                        Port("end", new Vector3D(180, 100, 0), -Vector3D.UnitY, Vector3D.UnitZ));

                case "vertical":
                    return Request(
                        Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitY),
                        Port("end", new Vector3D(180, 100, 0), -Vector3D.UnitY, Vector3D.UnitX));

                case "mixed":
                    return Request(
                        Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
                        Port("end", new Vector3D(180, 100, 100), -Vector3D.UnitZ, Vector3D.UnitY));

                case "obstacle":
                    return Request(
                        Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
                        Port("end", new Vector3D(180, 0, 0), -Vector3D.UnitX, Vector3D.UnitZ),
                        new[]
                        {
                            new RoutingObstacle(
                                "blocking-component",
                                new AxisAlignedBox(
                                    new Vector3D(70, -30, -25),
                                    new Vector3D(100, 30, 25)))
                        },
                        new AxisAlignedBox(
                            new Vector3D(-30, -100, -100),
                            new Vector3D(210, 100, 100)));

                case "arbitrary":
                    var orientation = Transform4x4D.CreateRotationZ(Math.PI / 6) *
                                      Transform4x4D.CreateRotationY(Math.PI / 9);
                    var startTransform = Transform4x4D.CreateTranslation(25, -40, 15) * orientation;
                    var endPosition = startTransform.TransformPoint(new Vector3D(180, 100, 100));
                    var endTransform = Transform4x4D.CreateTranslation(
                        endPosition.X,
                        endPosition.Y,
                        endPosition.Z) * orientation;
                    return Request(
                        Port("start", Vector3D.Zero, Vector3D.UnitX, Vector3D.UnitZ, startTransform),
                        Port("end", Vector3D.Zero, -Vector3D.UnitZ, Vector3D.UnitY, endTransform));

                default:
                    throw new CommandLineException(
                        "Unknown demo scenario: " + scenario + ". Expected horizontal, vertical, mixed, obstacle, or arbitrary.");
            }
        }

        private static PlanningRequest Request(
            BusbarPort start,
            BusbarPort end,
            IReadOnlyList<RoutingObstacle> obstacles = null,
            AxisAlignedBox envelope = null)
        {
            return new PlanningRequest(
                start,
                end,
                Section,
                Rules,
                obstacles ?? Array.Empty<RoutingObstacle>(),
                envelope);
        }

        private static BusbarPort Port(
            string name,
            Vector3D position,
            Vector3D outwardDirection,
            Vector3D wideFaceNormal,
            Transform4x4D? assemblyTransform = null)
        {
            return new BusbarPort(
                name,
                position,
                outwardDirection,
                wideFaceNormal,
                assemblyTransform ?? Transform4x4D.Identity);
        }

        private static BusbarRequest ToAdapterRequest(
            string name,
            PlanningRequest planningRequest,
            PlannedRoute route)
        {
            var points = new List<PointRequest>(route.Points.Count);
            foreach (var point in route.Points)
            {
                points.Add(new PointRequest { X = point.X, Y = point.Y, Z = point.Z });
            }

            var radii = new List<double>(route.BendCenterlineRadii.Count);
            foreach (var radius in route.BendCenterlineRadii)
            {
                radii.Add(radius);
            }

            var bendKinds = new List<string>(route.BendKinds.Count);
            foreach (var kind in route.BendKinds)
            {
                bendKinds.Add(kind.ToString());
            }

            return new BusbarRequest
            {
                Name = name,
                WidthMm = planningRequest.Section.Width,
                ThicknessMm = planningRequest.Section.Thickness,
                BendCenterlineRadiiMm = radii,
                InnerBendRadiusMm = route.InnerBendRadius,
                RouteClassification = route.Classification.ToString(),
                BendKinds = bendKinds,
                StartWideFaceNormal = ToVectorRequest(planningRequest.StartPort.ToWorld().WideFaceNormal),
                PointsMm = points
            };
        }

        private static VectorRequest ToVectorRequest(Vector3D value)
        {
            return new VectorRequest { X = value.X, Y = value.Y, Z = value.Z };
        }

        private static string ToTitle(string value)
        {
            return char.ToUpperInvariant(value[0]) + value.Substring(1);
        }
    }
}
