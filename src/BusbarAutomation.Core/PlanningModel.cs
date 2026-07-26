namespace BusbarAutomation.Core;

public sealed record BusbarPort(
    string Name,
    Vector3D LocalPosition,
    Vector3D LocalDirection,
    Vector3D LocalWideFaceNormal,
    Transform4x4D AssemblyTransform)
{
    public WorldPort ToWorld() => new(
        Name,
        AssemblyTransform.TransformPoint(LocalPosition),
        AssemblyTransform.TransformDirection(LocalDirection).Normalize(),
        AssemblyTransform.TransformDirection(LocalWideFaceNormal).Normalize());
}

public sealed record WorldPort(
    string Name,
    Vector3D Position,
    Vector3D OutwardDirection,
    Vector3D WideFaceNormal);

public sealed record RectangularSection
{
    public RectangularSection(double width, double thickness)
    {
        if (!double.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be finite and greater than zero.");
        }

        if (!double.IsFinite(thickness) || thickness <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(thickness), "Thickness must be finite and greater than zero.");
        }

        Width = width;
        Thickness = thickness;
    }

    public double Width { get; }
    public double Thickness { get; }

    /// <summary>
    /// Conservative radial sweep allowance used to inflate axis-aligned obstacles.
    /// </summary>
    public double HalfDiagonal => 0.5 * Math.Sqrt((Width * Width) + (Thickness * Thickness));
}

public sealed record RoutingRules
{
    private const int DefaultMaximumSearchStates = 1_000_000;

    public RoutingRules(
        double minimumStraightLength,
        double innerBendRadius,
        double obstacleClearance,
        double gridMargin,
        int maximumBends = 8,
        int maximumGridNodes = 250_000)
        : this(
            minimumStraightLength,
            innerBendRadius,
            obstacleClearance,
            gridMargin,
            maximumBends,
            maximumGridNodes,
            DefaultMaximumSearchStates)
    {
    }

    public RoutingRules(
        double minimumStraightLength,
        double innerBendRadius,
        double obstacleClearance,
        double gridMargin,
        int maximumBends,
        int maximumGridNodes,
        int maximumSearchStates)
    {
        MinimumStraightLength = minimumStraightLength;
        InnerBendRadius = innerBendRadius;
        ObstacleClearance = obstacleClearance;
        GridMargin = gridMargin;
        MaximumBends = maximumBends;
        MaximumGridNodes = maximumGridNodes;
        MaximumSearchStates = maximumSearchStates;
    }

    public double MinimumStraightLength { get; }
    public double InnerBendRadius { get; }
    public double ObstacleClearance { get; }
    public double GridMargin { get; }
    public int MaximumBends { get; }
    public int MaximumGridNodes { get; }
    public int MaximumSearchStates { get; }

    internal bool IsValid =>
        double.IsFinite(MinimumStraightLength) && MinimumStraightLength > 0 &&
        double.IsFinite(InnerBendRadius) && InnerBendRadius > 0 &&
        double.IsFinite(ObstacleClearance) && ObstacleClearance >= 0 &&
        double.IsFinite(GridMargin) && GridMargin > 0 &&
        MaximumBends >= 1 && MaximumGridNodes >= 8 && MaximumSearchStates >= 1;
}

public sealed record RoutingObstacle(string Name, AxisAlignedBox Bounds);

public sealed record PlanningRequest(
    BusbarPort StartPort,
    BusbarPort EndPort,
    RectangularSection Section,
    RoutingRules Rules,
    IReadOnlyList<RoutingObstacle> Obstacles,
    AxisAlignedBox? RoutingEnvelope = null);

public enum BendKind
{
    Horizontal,
    Vertical,
}

public enum RouteClassification
{
    Straight,
    Horizontal,
    Vertical,
    Mixed,
}

public sealed record InflatedObstacle(string Name, AxisAlignedBox Bounds);

public sealed class PlannedRoute
{
    internal PlannedRoute(
        IReadOnlyList<Vector3D> points,
        IReadOnlyList<BendKind> bendKinds,
        IReadOnlyList<double> bendCenterlineRadii,
        RouteClassification classification,
        double innerBendRadius,
        IReadOnlyList<InflatedObstacle> inflatedObstacles,
        int exploredStateCount)
    {
        Points = points;
        BendKinds = bendKinds;
        BendCenterlineRadii = bendCenterlineRadii;
        Classification = classification;
        InnerBendRadius = innerBendRadius;
        InflatedObstacles = inflatedObstacles;
        ExploredStateCount = exploredStateCount;
        var sharpPolylineLength = Enumerable.Range(0, points.Count - 1)
            .Sum(index => (points[index + 1] - points[index]).Length);
        var cornerToArcCorrection = bendCenterlineRadii
            .Sum(radius => (2 - (Math.PI / 2)) * radius);
        TotalCenterlineLength = sharpPolylineLength - cornerToArcCorrection;
    }

    public IReadOnlyList<Vector3D> Points { get; }
    public IReadOnlyList<BendKind> BendKinds { get; }
    public IReadOnlyList<double> BendCenterlineRadii { get; }
    public RouteClassification Classification { get; }
    public double InnerBendRadius { get; }
    public IReadOnlyList<InflatedObstacle> InflatedObstacles { get; }
    public int ExploredStateCount { get; }
    public int BendCount => BendKinds.Count;
    public double TotalCenterlineLength { get; }
}

public enum PlanningFailureCode
{
    None,
    InvalidInput,
    NonRigidAssemblyTransform,
    NonAxisAlignedPortFrame,
    InvalidPortFrame,
    PortOutsideRoutingEnvelope,
    PortLeadBlocked,
    GridLimitExceeded,
    NoCollisionFreeRoute,
    InsufficientRoutingSpace,
    SearchLimitExceeded,
}

public sealed class PlanningResult
{
    private PlanningResult(PlannedRoute? route, PlanningFailureCode failureCode, string message)
    {
        Route = route;
        FailureCode = failureCode;
        Message = message;
    }

    public bool IsSuccess => Route is not null;
    public PlannedRoute? Route { get; }
    public PlanningFailureCode FailureCode { get; }
    public string Message { get; }

    internal static PlanningResult Succeeded(PlannedRoute route) =>
        new(route, PlanningFailureCode.None, "A collision-free manufacturable route was found.");

    internal static PlanningResult Failed(PlanningFailureCode code, string message) =>
        new(null, code, message);
}
