using BusbarAutomation.Core;

namespace BusbarAutomation.SelfTest;

internal static class Program
{
    private static readonly RectangularSection Section = new(width: 10, thickness: 2);
    private static readonly RoutingRules Rules = new(
        minimumStraightLength: 5,
        innerBendRadius: 5,
        obstacleClearance: 2,
        gridMargin: 2);

    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("Horizontal bend classification", HorizontalRoute),
            ("Vertical bend classification", VerticalRoute),
            ("Mixed bend classification", MixedRoute),
            ("Inflated AABB obstacle detour", ObstacleDetour),
            ("Rotated and translated assembly transform", AssemblyTransform),
            ("Arbitrarily rotated common routing frame", ArbitraryCommonRoutingFrame),
            ("Insufficient routing space failure", InsufficientSpace),
            ("Short straight route bypasses fixed leads", ShortStraightRoute),
            ("Rounded arc obstacle collision", RoundedArcObstacleCollision),
            ("Self-overlapping rounded path rejection", SelfOverlappingPath),
            ("Rounded centerline length", RoundedCenterlineLength),
            ("Search state limit", SearchStateLimit),
        };

        var failures = new List<string>();
        foreach (var test in tests)
        {
            try
            {
                test.Run();
                Console.WriteLine($"PASS  {test.Name}");
            }
            catch (Exception exception)
            {
                failures.Add($"{test.Name}: {exception.Message}");
                Console.WriteLine($"FAIL  {test.Name}");
                Console.WriteLine($"      {exception.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Result: {tests.Length - failures.Count}/{tests.Length} passed");
        if (failures.Count == 0)
        {
            return 0;
        }

        Console.WriteLine("Failures:");
        foreach (var failure in failures)
        {
            Console.WriteLine($"- {failure}");
        }

        return 1;
    }

    private static void HorizontalRoute()
    {
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(80, 50, 0), -Vector3D.UnitY, Vector3D.UnitZ));

        var route = RequireSuccess(request);
        Equal(RouteClassification.Horizontal, route.Classification, "route classification");
        Equal(1, route.BendCount, "horizontal bend count");
        NearlyEqual(10, route.BendCenterlineRadii[0], "horizontal centerline radius");
        VerifyEndpointDirections(request, route);
        VerifyManufacturingLengths(route);
    }

    private static void VerticalRoute()
    {
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(80, 0, 50), -Vector3D.UnitZ, Vector3D.UnitX));

        var route = RequireSuccess(request);
        Equal(RouteClassification.Vertical, route.Classification, "route classification");
        Equal(1, route.BendCount, "vertical bend count");
        NearlyEqual(6, route.BendCenterlineRadii[0], "vertical centerline radius");
        VerifyEndpointDirections(request, route);
        VerifyManufacturingLengths(route);
    }

    private static void MixedRoute()
    {
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(80, 50, 50), -Vector3D.UnitZ, Vector3D.UnitY));

        var route = RequireSuccess(request);
        Equal(RouteClassification.Mixed, route.Classification, "route classification");
        True(route.BendKinds.Contains(BendKind.Horizontal), "mixed route lacks a horizontal bend");
        True(route.BendKinds.Contains(BendKind.Vertical), "mixed route lacks a vertical bend");
        VerifyEndpointDirections(request, route);
        VerifyManufacturingLengths(route);
    }

    private static void ObstacleDetour()
    {
        var obstacle = new RoutingObstacle(
            "cabinet-brace",
            new AxisAlignedBox(new Vector3D(45, -10, -10), new Vector3D(75, 10, 10)));
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(120, 0, 0), -Vector3D.UnitX, Vector3D.UnitZ),
            [obstacle],
            new AxisAlignedBox(new Vector3D(-20, -50, -50), new Vector3D(140, 50, 50)));

        var route = RequireSuccess(request);
        Equal(1, route.InflatedObstacles.Count, "inflated obstacle count");
        True(route.BendCount >= 2, "detour should contain at least two bends");
        True(route.Points.Any(point => Math.Abs(point.Y) > 10 || Math.Abs(point.Z) > 10), "route did not leave the blocked corridor");
        for (var index = 0; index < route.Points.Count - 1; index++)
        {
            True(
                !route.InflatedObstacles[0].Bounds.IntersectsSegment(route.Points[index], route.Points[index + 1]),
                $"segment {index} intersects the inflated obstacle");
        }

        VerifyEndpointDirections(request, route);
        VerifyManufacturingLengths(route);
    }

    private static void AssemblyTransform()
    {
        var transform = Transform4x4D.CreateTranslation(10, 20, 5) *
                        Transform4x4D.CreateRotationZ(Math.PI / 2);
        var start = Port(
            "start",
            Vector3D.Zero,
            Vector3D.UnitX,
            Vector3D.UnitZ,
            transform);
        var end = Port(
            "end",
            new Vector3D(60, 40, 0),
            -Vector3D.UnitX,
            Vector3D.UnitZ,
            transform);
        var request = Request(start, end);

        var route = RequireSuccess(request);
        NearlyEqual(new Vector3D(10, 20, 5), route.Points[0], "transformed start position");
        NearlyEqual(new Vector3D(-30, 80, 5), route.Points[^1], "transformed end position");
        Equal(RouteClassification.Horizontal, route.Classification, "transformed route classification");
        VerifyEndpointDirections(request, route);
        VerifyManufacturingLengths(route);
    }

    private static void ArbitraryCommonRoutingFrame()
    {
        var transform = Transform4x4D.CreateTranslation(25, -40, 15) *
                        Transform4x4D.CreateRotationZ(Math.PI / 6) *
                        Transform4x4D.CreateRotationY(Math.PI / 9);
        var request = Request(
            Port("start", Vector3D.Zero, Vector3D.UnitX, Vector3D.UnitZ, transform),
            Port("end", new Vector3D(80, 50, 50), -Vector3D.UnitZ, Vector3D.UnitY, transform));

        var route = RequireSuccess(request);
        NearlyEqual(transform.TransformPoint(Vector3D.Zero), route.Points[0], "arbitrarily rotated start position");
        NearlyEqual(transform.TransformPoint(new Vector3D(80, 50, 50)), route.Points[^1], "arbitrarily rotated end position");
        Equal(RouteClassification.Mixed, route.Classification, "arbitrarily rotated route classification");
        VerifyEndpointDirections(request, route);
        VerifyManufacturingLengths(route);
    }

    private static void InsufficientSpace()
    {
        var obstacle = new RoutingObstacle(
            "full-height-divider",
            new AxisAlignedBox(new Vector3D(45, -10, -10), new Vector3D(75, 10, 10)));
        var envelope = new AxisAlignedBox(new Vector3D(-10, -15, -15), new Vector3D(130, 15, 15));
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(120, 0, 0), -Vector3D.UnitX, Vector3D.UnitZ),
            [obstacle],
            envelope);

        var result = new RoutePlanner().Plan(request);
        True(!result.IsSuccess, "planner unexpectedly routed through a fully blocked envelope");
        Equal(PlanningFailureCode.InsufficientRoutingSpace, result.FailureCode, "failure code");
        True(result.Message.Contains("insufficient", StringComparison.OrdinalIgnoreCase), "failure message does not explain the space shortage");
    }

    private static void ShortStraightRoute()
    {
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(20, 0, 0), -Vector3D.UnitX, Vector3D.UnitZ),
            envelope: new AxisAlignedBox(new Vector3D(-8, -8, -8), new Vector3D(28, 8, 8)));

        var route = RequireSuccess(request);
        Equal(RouteClassification.Straight, route.Classification, "route classification");
        Equal(2, route.Points.Count, "straight route point count");
        Equal(0, route.BendCount, "straight route bend count");
        Equal(0, route.ExploredStateCount, "straight route explored state count");
        NearlyEqual(20, route.TotalCenterlineLength, "straight centerline length");
        VerifyEndpointDirections(request, route);
    }

    private static void RoundedArcObstacleCollision()
    {
        var rules = new RoutingRules(
            minimumStraightLength: 5,
            innerBendRadius: 100,
            obstacleClearance: 0,
            gridMargin: 2,
            maximumBends: 1,
            maximumGridNodes: 250_000);
        var start = Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ);
        var end = Port("end", new Vector3D(300, 300, 0), -Vector3D.UnitY, Vector3D.UnitZ);
        var envelope = new AxisAlignedBox(new Vector3D(-10, -10, -10), new Vector3D(310, 310, 10));
        var baseline = RequireSuccess(Request(start, end, envelope: envelope, rules: rules));
        Equal(1, baseline.BendCount, "large-radius baseline bend count");

        const double centerlineRadius = 105;
        var diagonal = centerlineRadius / Math.Sqrt(2);
        var arcMidpoint = new Vector3D(
            300 - centerlineRadius + diagonal,
            centerlineRadius - diagonal,
            0);
        var obstacle = new RoutingObstacle(
            "arc-only-obstacle",
            new AxisAlignedBox(
                arcMidpoint - new Vector3D(0.5, 0.5, 0.5),
                arcMidpoint + new Vector3D(0.5, 0.5, 0.5)));
        var result = new RoutePlanner().Plan(Request(start, end, [obstacle], envelope, rules));

        True(!result.IsSuccess, "planner accepted a route whose rounded arc intersects an obstacle");
        Equal(PlanningFailureCode.InsufficientRoutingSpace, result.FailureCode, "rounded arc collision failure code");
    }

    private static void SelfOverlappingPath()
    {
        var rules = new RoutingRules(
            minimumStraightLength: 5,
            innerBendRadius: 5,
            obstacleClearance: 2,
            gridMargin: 2,
            maximumBends: 4,
            maximumGridNodes: 250_000);
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(2, 1, 0), Vector3D.UnitX, Vector3D.UnitZ),
            rules: rules);

        var result = new RoutePlanner().Plan(request);
        True(!result.IsSuccess, "planner accepted a route whose close non-adjacent runs overlap as swept copper");
        Equal(PlanningFailureCode.NoCollisionFreeRoute, result.FailureCode, "self-overlap failure code");
    }

    private static void RoundedCenterlineLength()
    {
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(80, 50, 0), -Vector3D.UnitY, Vector3D.UnitZ));
        var route = RequireSuccess(request);
        var expected = 130 - ((2 - (Math.PI / 2)) * 10);

        NearlyEqual(expected, route.TotalCenterlineLength, "rounded centerline length");
    }

    private static void SearchStateLimit()
    {
        var rules = new RoutingRules(
            minimumStraightLength: 5,
            innerBendRadius: 5,
            obstacleClearance: 2,
            gridMargin: 2,
            maximumBends: 8,
            maximumGridNodes: 250_000,
            maximumSearchStates: 1);
        var request = Request(
            Port("start", new Vector3D(0, 0, 0), Vector3D.UnitX, Vector3D.UnitZ),
            Port("end", new Vector3D(80, 50, 0), -Vector3D.UnitY, Vector3D.UnitZ),
            rules: rules);

        var result = new RoutePlanner().Plan(request);
        True(!result.IsSuccess, "planner ignored the configured search state limit");
        Equal(PlanningFailureCode.SearchLimitExceeded, result.FailureCode, "search state failure code");
        True(result.Message.Contains("1 unique states", StringComparison.Ordinal), "search state failure message lacks the configured limit");
    }

    private static BusbarPort Port(
        string name,
        Vector3D position,
        Vector3D outwardDirection,
        Vector3D wideFaceNormal,
        Transform4x4D? transform = null) =>
        new(name, position, outwardDirection, wideFaceNormal, transform ?? Transform4x4D.Identity);

    private static PlanningRequest Request(
        BusbarPort start,
        BusbarPort end,
        IReadOnlyList<RoutingObstacle>? obstacles = null,
        AxisAlignedBox? envelope = null,
        RoutingRules? rules = null,
        RectangularSection? section = null) =>
        new(start, end, section ?? Section, rules ?? Rules, obstacles ?? Array.Empty<RoutingObstacle>(), envelope);

    private static PlannedRoute RequireSuccess(PlanningRequest request)
    {
        var result = new RoutePlanner().Plan(request);
        True(result.IsSuccess, $"planning failed: {result.FailureCode} - {result.Message}");
        return result.Route!;
    }

    private static void VerifyEndpointDirections(PlanningRequest request, PlannedRoute route)
    {
        var startDirection = (route.Points[1] - route.Points[0]).Normalize();
        var finalDirection = (route.Points[^1] - route.Points[^2]).Normalize();
        NearlyEqual(request.StartPort.ToWorld().OutwardDirection, startDirection, "start extraction direction");
        NearlyEqual(-request.EndPort.ToWorld().OutwardDirection, finalDirection, "end extraction direction");
    }

    private static void VerifyManufacturingLengths(PlannedRoute route)
    {
        Equal(route.BendKinds.Count, route.BendCenterlineRadii.Count, "bend/radius count");
        for (var index = 0; index < route.BendKinds.Count; index++)
        {
            var expectedRadius = Rules.InnerBendRadius +
                (route.BendKinds[index] == BendKind.Horizontal ? Section.Width : Section.Thickness) / 2;
            NearlyEqual(expectedRadius, route.BendCenterlineRadii[index], $"bend {index} centerline radius");
        }

        if (route.BendCount == 0)
        {
            return;
        }

        for (var index = 0; index < route.Points.Count - 1; index++)
        {
            var length = (route.Points[index + 1] - route.Points[index]).Length;
            var startTangent = index == 0 ? 0 : route.BendCenterlineRadii[index - 1];
            var endTangent = index == route.Points.Count - 2 ? 0 : route.BendCenterlineRadii[index];
            var required = startTangent + endTangent + Rules.MinimumStraightLength;
            True(length + 1e-8 >= required, $"segment {index} is {length:F3}, below required {required:F3}");
        }
    }

    private static void Equal<T>(T expected, T actual, string context)
        where T : notnull
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{context}: expected {expected}, actual {actual}");
        }
    }

    private static void NearlyEqual(Vector3D expected, Vector3D actual, string context)
    {
        if (!expected.NearlyEquals(actual, 1e-7))
        {
            throw new InvalidOperationException($"{context}: expected {expected}, actual {actual}");
        }
    }

    private static void NearlyEqual(double expected, double actual, string context)
    {
        if (Math.Abs(expected - actual) > 1e-7)
        {
            throw new InvalidOperationException($"{context}: expected {expected}, actual {actual}");
        }
    }

    private static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
