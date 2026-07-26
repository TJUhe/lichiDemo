namespace BusbarAutomation.Core;

public sealed class RoutePlanner
{
    public PlanningResult Plan(PlanningRequest request)
    {
        var validation = ValidateRequest(request);
        if (validation is not null)
        {
            return validation;
        }

        WorldPort start;
        WorldPort end;
        try
        {
            start = request.StartPort.ToWorld();
            end = request.EndPort.ToWorld();
        }
        catch (InvalidOperationException exception)
        {
            return PlanningResult.Failed(PlanningFailureCode.InvalidPortFrame, exception.Message);
        }

        if (!IsFinite(start.Position) || !IsFinite(end.Position))
        {
            return PlanningResult.Failed(
                PlanningFailureCode.InvalidPortFrame,
                "Transformed port positions must contain finite coordinates.");
        }

        if (Math.Abs(Vector3D.Dot(start.OutwardDirection, start.WideFaceNormal)) > 1e-7 ||
            Math.Abs(Vector3D.Dot(end.OutwardDirection, end.WideFaceNormal)) > 1e-7)
        {
            return PlanningResult.Failed(
                PlanningFailureCode.InvalidPortFrame,
                "Each port direction must be perpendicular to its wide-face normal.");
        }

        var startDirectionIsAxis = AxisDirections.TryFromVector(start.OutwardDirection, out var startDirection);
        var startNormalIsAxis = AxisDirections.TryFromVector(start.WideFaceNormal, out var startNormal);
        var endDirectionIsAxis = AxisDirections.TryFromVector(end.OutwardDirection, out var endDirection);
        var endNormalIsAxis = AxisDirections.TryFromVector(end.WideFaceNormal, out var endNormal);
        if (!startDirectionIsAxis || !startNormalIsAxis || !endDirectionIsAxis || !endNormalIsAxis)
        {
            if (!startDirectionIsAxis || !startNormalIsAxis)
            {
                return PlanInPortAlignedFrame(request, start, end);
            }

            return PlanningResult.Failed(
                PlanningFailureCode.NonAxisAlignedPortFrame,
                "Both ports must align with one common orthogonal routing frame; the end port is not parallel to an axis of the start-port frame.");
        }

        if (AxisDirections.SameAxis(startDirection, startNormal) ||
            AxisDirections.SameAxis(endDirection, endNormal))
        {
            return PlanningResult.Failed(
                PlanningFailureCode.InvalidPortFrame,
                "Each port direction must be perpendicular to its wide-face normal.");
        }

        var maximumCenterlineRadius = request.Rules.InnerBendRadius +
                                      (Math.Max(request.Section.Width, request.Section.Thickness) / 2);
        var sweepAllowance = request.Section.HalfDiagonal + request.Rules.ObstacleClearance;
        var inflatedObstacles = request.Obstacles
            .Select(obstacle => new InflatedObstacle(obstacle.Name, obstacle.Bounds.Inflate(sweepAllowance)))
            .ToArray();

        var directRoute = TryCreateDirectRoute(
            request,
            start,
            end,
            startDirection,
            startNormal,
            endDirection,
            endNormal,
            sweepAllowance,
            inflatedObstacles);
        if (directRoute is not null)
        {
            return PlanningResult.Succeeded(directRoute);
        }

        var leadLength = maximumCenterlineRadius + request.Rules.MinimumStraightLength;
        var startLead = start.Position + (start.OutwardDirection * leadLength);
        var endLead = end.Position + (end.OutwardDirection * leadLength);

        var usableEnvelopeResult = CreateUsableEnvelope(
            request.RoutingEnvelope,
            sweepAllowance,
            start.Position,
            end.Position,
            startLead,
            endLead,
            inflatedObstacles,
            request.Rules,
            maximumCenterlineRadius);

        if (usableEnvelopeResult.Envelope is null)
        {
            return PlanningResult.Failed(
                PlanningFailureCode.InsufficientRoutingSpace,
                usableEnvelopeResult.Error!);
        }

        var usableEnvelope = usableEnvelopeResult.Envelope;
        if (!usableEnvelope.Contains(start.Position) || !usableEnvelope.Contains(end.Position) ||
            !usableEnvelope.Contains(startLead) || !usableEnvelope.Contains(endLead))
        {
            return PlanningResult.Failed(
                PlanningFailureCode.PortOutsideRoutingEnvelope,
                "A port or its mandatory straight lead does not fit inside the routing envelope after section clearance is applied.");
        }

        if (SegmentHitsAnyObstacle(start.Position, startLead, inflatedObstacles) ||
            SegmentHitsAnyObstacle(end.Position, endLead, inflatedObstacles))
        {
            return PlanningResult.Failed(
                PlanningFailureCode.PortLeadBlocked,
                "A mandatory port lead intersects an inflated obstacle; move the component or clear its extraction direction.");
        }

        var gridResult = RoutingGrid.TryCreate(
            usableEnvelope,
            start.Position,
            end.Position,
            startLead,
            endLead,
            inflatedObstacles,
            request.Rules,
            leadLength);

        if (gridResult.Grid is null)
        {
            return PlanningResult.Failed(gridResult.FailureCode, gridResult.Error!);
        }

        var searchResult = Search(
            gridResult.Grid,
            start,
            end,
            startLead,
            endLead,
            startDirection,
            startNormal,
            endDirection,
            endNormal,
            inflatedObstacles,
            request.Rules,
            request.Section,
            leadLength);

        if (searchResult.Route is not null)
        {
            return PlanningResult.Succeeded(searchResult.Route);
        }

        if (searchResult.FailureCode != PlanningFailureCode.None)
        {
            return PlanningResult.Failed(searchResult.FailureCode, searchResult.Error!);
        }

        var bounded = request.RoutingEnvelope is not null;
        return PlanningResult.Failed(
            bounded ? PlanningFailureCode.InsufficientRoutingSpace : PlanningFailureCode.NoCollisionFreeRoute,
            bounded
                ? "No collision-free manufacturable route fits inside the supplied routing envelope. The available routing space is insufficient."
                : "No collision-free manufacturable orthogonal route was found within the generated search region.");
    }

    private PlanningResult PlanInPortAlignedFrame(
        PlanningRequest request,
        WorldPort start,
        WorldPort end)
    {
        var frame = RoutingFrame.Create(start.Position, start.OutwardDirection, start.WideFaceNormal);
        var localRequest = new PlanningRequest(
            new BusbarPort(
                start.Name,
                frame.ToLocalPoint(start.Position),
                frame.ToLocalDirection(start.OutwardDirection),
                frame.ToLocalDirection(start.WideFaceNormal),
                Transform4x4D.Identity),
            new BusbarPort(
                end.Name,
                frame.ToLocalPoint(end.Position),
                frame.ToLocalDirection(end.OutwardDirection),
                frame.ToLocalDirection(end.WideFaceNormal),
                Transform4x4D.Identity),
            request.Section,
            request.Rules,
            request.Obstacles
                .Select(obstacle => new RoutingObstacle(obstacle.Name, frame.ToLocalBounds(obstacle.Bounds)))
                .ToArray(),
            request.RoutingEnvelope is null ? null : frame.ToLocalBounds(request.RoutingEnvelope));

        var localResult = Plan(localRequest);
        if (!localResult.IsSuccess)
        {
            return localResult;
        }

        var localRoute = localResult.Route!;
        var worldPoints = localRoute.Points.Select(frame.ToWorldPoint).ToArray();
        if (request.RoutingEnvelope is not null)
        {
            var sweepAllowance = request.Section.HalfDiagonal + request.Rules.ObstacleClearance;
            if (!request.RoutingEnvelope.TryDeflate(sweepAllowance, out var usableEnvelope) ||
                worldPoints.Any(point => !usableEnvelope!.Contains(point)))
            {
                return PlanningResult.Failed(
                    PlanningFailureCode.InsufficientRoutingSpace,
                    "The route found in the port-aligned frame does not fit inside the supplied assembly-coordinate routing envelope.");
            }
        }

        var worldInflatedObstacles = localRoute.InflatedObstacles
            .Select(obstacle => new InflatedObstacle(obstacle.Name, frame.ToWorldBounds(obstacle.Bounds)))
            .ToArray();
        return PlanningResult.Succeeded(new PlannedRoute(
            Array.AsReadOnly(worldPoints),
            localRoute.BendKinds,
            localRoute.BendCenterlineRadii,
            localRoute.Classification,
            localRoute.InnerBendRadius,
            Array.AsReadOnly(worldInflatedObstacles),
            localRoute.ExploredStateCount));
    }

    private static PlanningResult? ValidateRequest(PlanningRequest? request)
    {
        if (request is null || request.StartPort is null || request.EndPort is null ||
            request.Section is null || request.Rules is null || request.Obstacles is null)
        {
            return PlanningResult.Failed(PlanningFailureCode.InvalidInput, "The planning request is incomplete.");
        }

        if (!request.Rules.IsValid)
        {
            return PlanningResult.Failed(
                PlanningFailureCode.InvalidInput,
                "Routing rules require positive straight length, bend radius, grid margin and search limits, with non-negative clearance.");
        }

        if (!request.StartPort.AssemblyTransform.IsRigid() || !request.EndPort.AssemblyTransform.IsRigid())
        {
            return PlanningResult.Failed(
                PlanningFailureCode.NonRigidAssemblyTransform,
                "Port assembly transforms must be rigid affine transforms without scale or shear.");
        }

        if (!IsFiniteNonZero(request.StartPort.LocalDirection) ||
            !IsFiniteNonZero(request.StartPort.LocalWideFaceNormal) ||
            !IsFiniteNonZero(request.EndPort.LocalDirection) ||
            !IsFiniteNonZero(request.EndPort.LocalWideFaceNormal) ||
            !IsFinite(request.StartPort.LocalPosition) || !IsFinite(request.EndPort.LocalPosition))
        {
            return PlanningResult.Failed(PlanningFailureCode.InvalidPortFrame, "Port vectors must contain finite, non-zero directions and normals.");
        }

        if (request.Obstacles.Any(obstacle => obstacle is null || obstacle.Bounds is null))
        {
            return PlanningResult.Failed(PlanningFailureCode.InvalidInput, "Every obstacle requires valid bounds.");
        }

        return null;
    }

    private static PlannedRoute? TryCreateDirectRoute(
        PlanningRequest request,
        WorldPort start,
        WorldPort end,
        AxisDirection startDirection,
        AxisDirection startNormal,
        AxisDirection endDirection,
        AxisDirection endNormal,
        double sweepAllowance,
        IReadOnlyList<InflatedObstacle> obstacles)
    {
        var displacement = end.Position - start.Position;
        if (displacement.Length + GeometryTolerance.Value < request.Rules.MinimumStraightLength ||
            !AxisDirections.TryFromVector(displacement, out var travelDirection) ||
            travelDirection != startDirection ||
            travelDirection != AxisDirections.Opposite(endDirection) ||
            !AxisDirections.SameAxis(startNormal, endNormal))
        {
            return null;
        }

        if (request.RoutingEnvelope is not null)
        {
            if (!request.RoutingEnvelope.TryDeflate(sweepAllowance, out var usableEnvelope) ||
                !usableEnvelope!.Contains(start.Position) ||
                !usableEnvelope.Contains(end.Position))
            {
                return null;
            }
        }

        if (SegmentHitsAnyObstacle(start.Position, end.Position, obstacles))
        {
            return null;
        }

        return new PlannedRoute(
            Array.AsReadOnly(new[] { start.Position, end.Position }),
            Array.AsReadOnly(Array.Empty<BendKind>()),
            Array.AsReadOnly(Array.Empty<double>()),
            RouteClassification.Straight,
            request.Rules.InnerBendRadius,
            Array.AsReadOnly(obstacles.ToArray()),
            0);
    }

    private static bool IsFinite(Vector3D value) =>
        double.IsFinite(value.X) && double.IsFinite(value.Y) && double.IsFinite(value.Z);

    private static bool IsFiniteNonZero(Vector3D value) =>
        IsFinite(value) && value.Length > GeometryTolerance.Value;

    private static EnvelopeResult CreateUsableEnvelope(
        AxisAlignedBox? requestedEnvelope,
        double sweepAllowance,
        Vector3D start,
        Vector3D end,
        Vector3D startLead,
        Vector3D endLead,
        IReadOnlyList<InflatedObstacle> obstacles,
        RoutingRules rules,
        double maximumCenterlineRadius)
    {
        if (requestedEnvelope is not null)
        {
            return requestedEnvelope.TryDeflate(sweepAllowance, out var deflated)
                ? new EnvelopeResult(deflated, null)
                : new EnvelopeResult(null, "The routing envelope is smaller than the busbar section and required clearance.");
        }

        var minimum = new Vector3D(
            Math.Min(Math.Min(start.X, end.X), Math.Min(startLead.X, endLead.X)),
            Math.Min(Math.Min(start.Y, end.Y), Math.Min(startLead.Y, endLead.Y)),
            Math.Min(Math.Min(start.Z, end.Z), Math.Min(startLead.Z, endLead.Z)));
        var maximum = new Vector3D(
            Math.Max(Math.Max(start.X, end.X), Math.Max(startLead.X, endLead.X)),
            Math.Max(Math.Max(start.Y, end.Y), Math.Max(startLead.Y, endLead.Y)),
            Math.Max(Math.Max(start.Z, end.Z), Math.Max(startLead.Z, endLead.Z)));

        foreach (var obstacle in obstacles)
        {
            minimum = new Vector3D(
                Math.Min(minimum.X, obstacle.Bounds.Minimum.X),
                Math.Min(minimum.Y, obstacle.Bounds.Minimum.Y),
                Math.Min(minimum.Z, obstacle.Bounds.Minimum.Z));
            maximum = new Vector3D(
                Math.Max(maximum.X, obstacle.Bounds.Maximum.X),
                Math.Max(maximum.Y, obstacle.Bounds.Maximum.Y),
                Math.Max(maximum.Z, obstacle.Bounds.Maximum.Z));
        }

        var automaticMargin = Math.Max(
            4 * (maximumCenterlineRadius + rules.MinimumStraightLength),
            rules.GridMargin + maximumCenterlineRadius + rules.MinimumStraightLength);
        return new EnvelopeResult(new AxisAlignedBox(minimum, maximum).Inflate(automaticMargin), null);
    }

    private static SearchResult Search(
        RoutingGrid grid,
        WorldPort start,
        WorldPort end,
        Vector3D startLead,
        Vector3D endLead,
        AxisDirection startDirection,
        AxisDirection startNormal,
        AxisDirection endDirection,
        AxisDirection endNormal,
        IReadOnlyList<InflatedObstacle> obstacles,
        RoutingRules rules,
        RectangularSection section,
        double leadLength)
    {
        var startNode = grid.GetNodeAt(startLead);
        var endNode = grid.GetNodeAt(endLead);
        if (!grid.IsNodeValid(startNode) || !grid.IsNodeValid(endNode))
        {
            return new SearchResult(null);
        }

        var initialRunStart = grid.GetCoordinateIndex(start.Position, AxisDirections.AxisOf(startDirection));
        var initialState = new SearchState(startNode, startDirection, startNormal, initialRunStart, true, 0, null);
        var distances = new Dictionary<SearchState, double> { [initialState] = leadLength };
        var predecessors = new Dictionary<SearchState, SearchState>();
        var queue = new PriorityQueue<SearchState, double>();
        queue.Enqueue(initialState, leadLength);
        var explored = 0;

        while (queue.TryDequeue(out var state, out var queuedCost))
        {
            if (!distances.TryGetValue(state, out var currentCost) || queuedCost > currentCost + GeometryTolerance.Value)
            {
                continue;
            }

            explored++;
            if (state.Node.Equals(endNode) &&
                CanFinish(grid, state, endDirection, endNormal, rules, section, leadLength, out _))
            {
                var graphPoints = ReconstructPoints(grid, state, predecessors);
                var allPoints = new List<Vector3D>(graphPoints.Count + 2) { start.Position };
                allPoints.AddRange(graphPoints);
                allPoints.Add(end.Position);
                var simplified = Simplify(allPoints);
                var bendAnalysis = AnalyzeBends(
                    simplified,
                    start.WideFaceNormal,
                    rules.InnerBendRadius,
                    section);

                if (MeetsManufacturingLengths(simplified, bendAnalysis.Radii, rules))
                {
                    var roundedPath = BuildRoundedPath(simplified, bendAnalysis.Radii);
                    if (!RoundedPathHitsAnyObstacle(roundedPath, obstacles) &&
                        !RoundedPathSelfIntersects(roundedPath, section))
                    {
                        var planned = new PlannedRoute(
                            Array.AsReadOnly(simplified.ToArray()),
                            Array.AsReadOnly(bendAnalysis.Kinds.ToArray()),
                            Array.AsReadOnly(bendAnalysis.Radii.ToArray()),
                            bendAnalysis.Classification,
                            rules.InnerBendRadius,
                            Array.AsReadOnly(obstacles.ToArray()),
                            explored);
                        return new SearchResult(planned);
                    }
                }
            }

            foreach (var neighbor in grid.GetNeighbors(state.Node))
            {
                var edgeStart = grid.GetPoint(state.Node);
                var edgeEnd = grid.GetPoint(neighbor);
                if (SegmentHitsAnyObstacle(edgeStart, edgeEnd, obstacles))
                {
                    continue;
                }

                var edgeDirection = AxisDirections.FromSegment(edgeStart, edgeEnd);
                if (AxisDirections.Opposite(state.Direction) == edgeDirection)
                {
                    continue;
                }

                var turns = edgeDirection != state.Direction;
                var bendCount = state.BendCount;
                var normal = state.Normal;
                var runStart = state.RunStartCoordinateIndex;
                var isFirstSegment = state.IsFirstSegment;
                var previousBendKind = state.PreviousBendKind;
                var newBendRadius = 0.0;

                if (turns)
                {
                    var newBendKind = ClassifyBend(
                        AxisDirections.ToVector(state.Direction),
                        AxisDirections.ToVector(edgeDirection),
                        AxisDirections.ToVector(state.Normal));
                    newBendRadius = CenterlineRadius(newBendKind, rules, section);
                    var previousBendRadius = previousBendKind.HasValue
                        ? CenterlineRadius(previousBendKind.Value, rules, section)
                        : 0.0;
                    var currentRunLength = grid.GetRunLength(state.Node, state.Direction, state.RunStartCoordinateIndex);
                    var required = previousBendRadius + newBendRadius + rules.MinimumStraightLength;
                    if (currentRunLength + GeometryTolerance.Value < required)
                    {
                        continue;
                    }

                    bendCount++;
                    if (bendCount > rules.MaximumBends)
                    {
                        continue;
                    }

                    normal = AxisDirections.RotateNormalAtTurn(normal, state.Direction, edgeDirection);
                    runStart = grid.GetNodeCoordinateIndex(state.Node, AxisDirections.AxisOf(edgeDirection));
                    isFirstSegment = false;
                    previousBendKind = newBendKind;
                }

                var nextState = new SearchState(
                    neighbor,
                    edgeDirection,
                    normal,
                    runStart,
                    isFirstSegment,
                    bendCount,
                    previousBendKind);
                var edgeLength = (edgeEnd - edgeStart).Length;
                var bendPenalty = turns ? newBendRadius * 0.25 : 0;
                var nextCost = currentCost + edgeLength + bendPenalty;
                var isKnownState = distances.TryGetValue(nextState, out var knownCost);
                if (isKnownState && knownCost <= nextCost + GeometryTolerance.Value)
                {
                    continue;
                }

                if (!isKnownState && distances.Count >= rules.MaximumSearchStates)
                {
                    return new SearchResult(
                        null,
                        PlanningFailureCode.SearchLimitExceeded,
                        $"The route search reached its configured limit of {rules.MaximumSearchStates} unique states after exploring {explored} states.");
                }

                distances[nextState] = nextCost;
                predecessors[nextState] = state;
                queue.Enqueue(nextState, nextCost);
            }
        }

        return new SearchResult(null);
    }

    private static bool CanFinish(
        RoutingGrid grid,
        SearchState state,
        AxisDirection endOutwardDirection,
        AxisDirection endNormal,
        RoutingRules rules,
        RectangularSection section,
        double leadLength,
        out AxisDirection resultingNormal)
    {
        var finalTravelDirection = AxisDirections.Opposite(endOutwardDirection);
        resultingNormal = state.Normal;
        if (AxisDirections.Opposite(state.Direction) == finalTravelDirection)
        {
            return false;
        }

        if (state.Direction == finalTravelDirection)
        {
            var previousBendRadius = state.PreviousBendKind.HasValue
                ? CenterlineRadius(state.PreviousBendKind.Value, rules, section)
                : 0.0;
            var finalRun = grid.GetRunLength(state.Node, state.Direction, state.RunStartCoordinateIndex) + leadLength;
            if (finalRun + GeometryTolerance.Value < previousBendRadius + rules.MinimumStraightLength)
            {
                return false;
            }
        }
        else
        {
            var newBendKind = ClassifyBend(
                AxisDirections.ToVector(state.Direction),
                AxisDirections.ToVector(finalTravelDirection),
                AxisDirections.ToVector(state.Normal));
            var newBendRadius = CenterlineRadius(newBendKind, rules, section);
            var previousBendRadius = state.PreviousBendKind.HasValue
                ? CenterlineRadius(state.PreviousBendKind.Value, rules, section)
                : 0.0;
            var priorRun = grid.GetRunLength(state.Node, state.Direction, state.RunStartCoordinateIndex);
            var requiredPrior = previousBendRadius + newBendRadius + rules.MinimumStraightLength;
            if (priorRun + GeometryTolerance.Value < requiredPrior ||
                leadLength + GeometryTolerance.Value < newBendRadius + rules.MinimumStraightLength ||
                state.BendCount + 1 > rules.MaximumBends)
            {
                return false;
            }

            resultingNormal = AxisDirections.RotateNormalAtTurn(state.Normal, state.Direction, finalTravelDirection);
        }

        return AxisDirections.SameAxis(resultingNormal, endNormal);
    }

    private static IReadOnlyList<Vector3D> ReconstructPoints(
        RoutingGrid grid,
        SearchState finalState,
        IReadOnlyDictionary<SearchState, SearchState> predecessors)
    {
        var reversed = new List<Vector3D>();
        var state = finalState;
        while (true)
        {
            reversed.Add(grid.GetPoint(state.Node));
            if (!predecessors.TryGetValue(state, out state))
            {
                break;
            }
        }

        reversed.Reverse();
        return reversed;
    }

    private static List<Vector3D> Simplify(IReadOnlyList<Vector3D> points)
    {
        var result = new List<Vector3D>();
        foreach (var point in points)
        {
            if (result.Count > 0 && point.NearlyEquals(result[^1]))
            {
                continue;
            }

            result.Add(point);
            while (result.Count >= 3)
            {
                var incoming = result[^2] - result[^3];
                var outgoing = result[^1] - result[^2];
                if (Vector3D.Cross(incoming, outgoing).Length > GeometryTolerance.Value ||
                    Vector3D.Dot(incoming, outgoing) <= 0)
                {
                    break;
                }

                result.RemoveAt(result.Count - 2);
            }
        }

        return result;
    }

    private static bool MeetsManufacturingLengths(
        IReadOnlyList<Vector3D> points,
        IReadOnlyList<double> bendRadii,
        RoutingRules rules)
    {
        var segmentCount = points.Count - 1;
        if (segmentCount < 1 || bendRadii.Count != Math.Max(0, segmentCount - 1))
        {
            return false;
        }

        for (var index = 0; index < segmentCount; index++)
        {
            var length = (points[index + 1] - points[index]).Length;
            var startTangent = index == 0 ? 0.0 : bendRadii[index - 1];
            var endTangent = index == segmentCount - 1 ? 0.0 : bendRadii[index];
            var required = startTangent + endTangent + rules.MinimumStraightLength;
            if (length + GeometryTolerance.Value < required)
            {
                return false;
            }
        }

        return true;
    }

    private static BendAnalysis AnalyzeBends(
        IReadOnlyList<Vector3D> points,
        Vector3D initialNormal,
        double innerBendRadius,
        RectangularSection section)
    {
        var normal = initialNormal.Normalize();
        var kinds = new List<BendKind>();
        var radii = new List<double>();
        for (var index = 1; index < points.Count - 1; index++)
        {
            var incoming = (points[index] - points[index - 1]).Normalize();
            var outgoing = (points[index + 1] - points[index]).Normalize();
            var turnAxis = Vector3D.Cross(incoming, outgoing).Normalize();
            var kind = ClassifyBend(incoming, outgoing, normal);
            kinds.Add(kind);
            radii.Add(innerBendRadius +
                (kind == BendKind.Horizontal ? section.Width : section.Thickness) / 2);
            normal = RotateQuarterTurn(normal, turnAxis);
        }

        var classification = kinds.Count == 0
            ? RouteClassification.Straight
            : kinds.All(kind => kind == BendKind.Horizontal)
                ? RouteClassification.Horizontal
                : kinds.All(kind => kind == BendKind.Vertical)
                    ? RouteClassification.Vertical
                    : RouteClassification.Mixed;
        return new BendAnalysis(kinds, radii, classification);
    }

    private static BendKind ClassifyBend(
        Vector3D incoming,
        Vector3D outgoing,
        Vector3D wideFaceNormal)
    {
        var turnAxis = Vector3D.Cross(incoming, outgoing).Normalize();
        return Math.Abs(Vector3D.Dot(turnAxis, wideFaceNormal.Normalize())) >= 1 - 1e-7
            ? BendKind.Horizontal
            : BendKind.Vertical;
    }

    private static double CenterlineRadius(
        BendKind kind,
        RoutingRules rules,
        RectangularSection section) =>
        rules.InnerBendRadius +
        (kind == BendKind.Horizontal ? section.Width : section.Thickness) / 2;

    private static Vector3D RotateQuarterTurn(Vector3D value, Vector3D positiveTurnAxis) =>
        Vector3D.Cross(positiveTurnAxis, value) +
        (positiveTurnAxis * Vector3D.Dot(positiveTurnAxis, value));

    private static IReadOnlyList<RoundedPathPrimitive> BuildRoundedPath(
        IReadOnlyList<Vector3D> points,
        IReadOnlyList<double> bendRadii)
    {
        if (points.Count < 2 || bendRadii.Count != points.Count - 2)
        {
            throw new InvalidOperationException("A rounded path requires one radius for every interior corner.");
        }

        var primitives = new List<RoundedPathPrimitive>((2 * bendRadii.Count) + 1);
        var straightStart = points[0];
        for (var bendIndex = 0; bendIndex < bendRadii.Count; bendIndex++)
        {
            var cornerIndex = bendIndex + 1;
            var corner = points[cornerIndex];
            var incoming = (corner - points[cornerIndex - 1]).Normalize();
            var outgoing = (points[cornerIndex + 1] - corner).Normalize();
            var radius = bendRadii[bendIndex];
            var arcStart = corner - (incoming * radius);
            var arcEnd = corner + (outgoing * radius);
            var center = corner - (incoming * radius) + (outgoing * radius);

            primitives.Add(RoundedPathPrimitive.Straight(straightStart, arcStart));
            primitives.Add(RoundedPathPrimitive.Arc(
                arcStart,
                arcEnd,
                center,
                arcStart - center,
                arcEnd - center,
                radius));
            straightStart = arcEnd;
        }

        primitives.Add(RoundedPathPrimitive.Straight(straightStart, points[^1]));
        return primitives;
    }

    private static bool RoundedPathHitsAnyObstacle(
        IReadOnlyList<RoundedPathPrimitive> path,
        IReadOnlyList<InflatedObstacle> obstacles)
    {
        foreach (var primitive in path)
        {
            foreach (var obstacle in obstacles)
            {
                var intersects = primitive.Kind == RoundedPathPrimitiveKind.Straight
                    ? obstacle.Bounds.IntersectsSegment(primitive.Start, primitive.End)
                    : ArcIntersectsBox(primitive, obstacle.Bounds);
                if (intersects)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ArcIntersectsBox(RoundedPathPrimitive arc, AxisAlignedBox box)
    {
        const double quarterTurn = Math.PI / 2;
        var parameters = new List<double> { 0, quarterTurn };
        AddArcBoundaryParameters(parameters, arc.Center.X, arc.StartRadius.X, arc.EndRadius.X, box.Minimum.X);
        AddArcBoundaryParameters(parameters, arc.Center.X, arc.StartRadius.X, arc.EndRadius.X, box.Maximum.X);
        AddArcBoundaryParameters(parameters, arc.Center.Y, arc.StartRadius.Y, arc.EndRadius.Y, box.Minimum.Y);
        AddArcBoundaryParameters(parameters, arc.Center.Y, arc.StartRadius.Y, arc.EndRadius.Y, box.Maximum.Y);
        AddArcBoundaryParameters(parameters, arc.Center.Z, arc.StartRadius.Z, arc.EndRadius.Z, box.Minimum.Z);
        AddArcBoundaryParameters(parameters, arc.Center.Z, arc.StartRadius.Z, arc.EndRadius.Z, box.Maximum.Z);
        parameters.Sort();

        var distinct = new List<double>(parameters.Count);
        foreach (var parameter in parameters)
        {
            if (distinct.Count == 0 || Math.Abs(parameter - distinct[^1]) > GeometryTolerance.Value)
            {
                distinct.Add(parameter);
            }
        }

        for (var index = 0; index < distinct.Count; index++)
        {
            if (box.Contains(GetArcPoint(arc, distinct[index])))
            {
                return true;
            }

            if (index + 1 < distinct.Count)
            {
                var midpoint = (distinct[index] + distinct[index + 1]) / 2;
                if (box.Contains(GetArcPoint(arc, midpoint)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AddArcBoundaryParameters(
        List<double> parameters,
        double centerCoordinate,
        double startRadiusCoordinate,
        double endRadiusCoordinate,
        double boundary)
    {
        var amplitude = Math.Sqrt(
            (startRadiusCoordinate * startRadiusCoordinate) +
            (endRadiusCoordinate * endRadiusCoordinate));
        if (amplitude <= GeometryTolerance.Value)
        {
            return;
        }

        var ratio = (boundary - centerCoordinate) / amplitude;
        if (ratio < -1 - GeometryTolerance.Value || ratio > 1 + GeometryTolerance.Value)
        {
            return;
        }

        ratio = Math.Clamp(ratio, -1, 1);
        var phase = Math.Atan2(endRadiusCoordinate, startRadiusCoordinate);
        var offset = Math.Acos(ratio);
        for (var revolution = -1; revolution <= 1; revolution++)
        {
            var fullTurn = revolution * 2 * Math.PI;
            AddArcParameterIfInside(parameters, phase + offset + fullTurn);
            AddArcParameterIfInside(parameters, phase - offset + fullTurn);
        }
    }

    private static void AddArcParameterIfInside(List<double> parameters, double parameter)
    {
        const double quarterTurn = Math.PI / 2;
        if (parameter >= -GeometryTolerance.Value && parameter <= quarterTurn + GeometryTolerance.Value)
        {
            parameters.Add(Math.Clamp(parameter, 0, quarterTurn));
        }
    }

    private static Vector3D GetArcPoint(RoundedPathPrimitive arc, double parameter) =>
        arc.Center +
        (arc.StartRadius * Math.Cos(parameter)) +
        (arc.EndRadius * Math.Sin(parameter));

    private static bool RoundedPathSelfIntersects(
        IReadOnlyList<RoundedPathPrimitive> path,
        RectangularSection section)
    {
        for (var firstIndex = 0; firstIndex < path.Count; firstIndex++)
        {
            var first = path[firstIndex];
            var firstSegments = ApproximateWithSegments(first);
            for (var secondIndex = firstIndex + 2; secondIndex < path.Count; secondIndex++)
            {
                var second = path[secondIndex];
                var secondSegments = ApproximateWithSegments(second);
                foreach (var firstSegment in firstSegments)
                {
                    foreach (var secondSegment in secondSegments)
                    {
                        // Primitives at least two bends apart use circumscribed section spheres as a conservative overlap gate.
                        var bodyAllowance = secondIndex - firstIndex >= 4
                            ? 2 * section.HalfDiagonal
                            : 0;
                        var tolerance = bodyAllowance +
                                        firstSegment.MaximumDeviation +
                                        secondSegment.MaximumDeviation +
                                        GeometryTolerance.Value;
                        if (SegmentDistanceSquared(
                                firstSegment.Start,
                                firstSegment.End,
                                secondSegment.Start,
                                secondSegment.End) <= tolerance * tolerance)
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static IReadOnlyList<LineApproximation> ApproximateWithSegments(RoundedPathPrimitive primitive)
    {
        if (primitive.Kind == RoundedPathPrimitiveKind.Straight)
        {
            return new[] { new LineApproximation(primitive.Start, primitive.End, 0) };
        }

        const double quarterTurn = Math.PI / 2;
        const double maximumStep = Math.PI / 36;
        var stepCount = (int)Math.Ceiling(quarterTurn / maximumStep);
        var step = quarterTurn / stepCount;
        var maximumDeviation = primitive.Radius * (1 - Math.Cos(step / 2));
        var result = new LineApproximation[stepCount];
        var start = primitive.Start;
        for (var index = 0; index < stepCount; index++)
        {
            var end = GetArcPoint(primitive, (index + 1) * step);
            result[index] = new LineApproximation(start, end, maximumDeviation);
            start = end;
        }

        return result;
    }

    private static double SegmentDistanceSquared(
        Vector3D firstStart,
        Vector3D firstEnd,
        Vector3D secondStart,
        Vector3D secondEnd)
    {
        var firstDirection = firstEnd - firstStart;
        var secondDirection = secondEnd - secondStart;
        var offset = firstStart - secondStart;
        var firstLengthSquared = firstDirection.LengthSquared;
        var secondLengthSquared = secondDirection.LengthSquared;
        var secondProjection = Vector3D.Dot(secondDirection, offset);
        var squaredTolerance = GeometryTolerance.Value * GeometryTolerance.Value;
        double firstParameter;
        double secondParameter;

        if (firstLengthSquared <= squaredTolerance &&
            secondLengthSquared <= squaredTolerance)
        {
            return offset.LengthSquared;
        }

        if (firstLengthSquared <= squaredTolerance)
        {
            return PointSegmentDistanceSquared(firstStart, secondStart, secondEnd);
        }

        var firstProjection = Vector3D.Dot(firstDirection, offset);
        if (secondLengthSquared <= squaredTolerance)
        {
            return PointSegmentDistanceSquared(secondStart, firstStart, firstEnd);
        }

        var directionDot = Vector3D.Dot(firstDirection, secondDirection);
        var denominator = (firstLengthSquared * secondLengthSquared) - (directionDot * directionDot);
        var parallelThreshold = GeometryTolerance.Value * firstLengthSquared * secondLengthSquared;
        if (Math.Abs(denominator) <= parallelThreshold)
        {
            return Math.Min(
                Math.Min(
                    PointSegmentDistanceSquared(firstStart, secondStart, secondEnd),
                    PointSegmentDistanceSquared(firstEnd, secondStart, secondEnd)),
                Math.Min(
                    PointSegmentDistanceSquared(secondStart, firstStart, firstEnd),
                    PointSegmentDistanceSquared(secondEnd, firstStart, firstEnd)));
        }

        firstParameter = Math.Clamp(
            ((directionDot * secondProjection) - (firstProjection * secondLengthSquared)) / denominator,
            0,
            1);
        secondParameter = ((directionDot * firstParameter) + secondProjection) / secondLengthSquared;

        if (secondParameter < 0)
        {
            secondParameter = 0;
            firstParameter = Math.Clamp(-firstProjection / firstLengthSquared, 0, 1);
        }
        else if (secondParameter > 1)
        {
            secondParameter = 1;
            firstParameter = Math.Clamp(
                (directionDot - firstProjection) / firstLengthSquared,
                0,
                1);
        }

        var separation = offset +
                         (firstDirection * firstParameter) -
                         (secondDirection * secondParameter);
        return separation.LengthSquared;
    }

    private static double PointSegmentDistanceSquared(
        Vector3D point,
        Vector3D segmentStart,
        Vector3D segmentEnd)
    {
        var direction = segmentEnd - segmentStart;
        var lengthSquared = direction.LengthSquared;
        if (lengthSquared <= GeometryTolerance.Value * GeometryTolerance.Value)
        {
            return (point - segmentStart).LengthSquared;
        }

        var parameter = Math.Clamp(Vector3D.Dot(point - segmentStart, direction) / lengthSquared, 0, 1);
        return (point - (segmentStart + (direction * parameter))).LengthSquared;
    }

    private static bool SegmentHitsAnyObstacle(
        Vector3D start,
        Vector3D end,
        IReadOnlyList<InflatedObstacle> obstacles) =>
        obstacles.Any(obstacle => obstacle.Bounds.IntersectsSegment(start, end));

    private sealed record EnvelopeResult(AxisAlignedBox? Envelope, string? Error);
    private sealed record SearchResult(
        PlannedRoute? Route,
        PlanningFailureCode FailureCode = PlanningFailureCode.None,
        string? Error = null);
    private sealed record BendAnalysis(
        IReadOnlyList<BendKind> Kinds,
        IReadOnlyList<double> Radii,
        RouteClassification Classification);
    private enum RoundedPathPrimitiveKind
    {
        Straight,
        Arc,
    }

    private readonly record struct RoundedPathPrimitive(
        RoundedPathPrimitiveKind Kind,
        Vector3D Start,
        Vector3D End,
        Vector3D Center,
        Vector3D StartRadius,
        Vector3D EndRadius,
        double Radius)
    {
        public static RoundedPathPrimitive Straight(Vector3D start, Vector3D end) =>
            new(RoundedPathPrimitiveKind.Straight, start, end, Vector3D.Zero, Vector3D.Zero, Vector3D.Zero, 0);

        public static RoundedPathPrimitive Arc(
            Vector3D start,
            Vector3D end,
            Vector3D center,
            Vector3D startRadius,
            Vector3D endRadius,
            double radius) =>
            new(RoundedPathPrimitiveKind.Arc, start, end, center, startRadius, endRadius, radius);
    }

    private readonly record struct LineApproximation(
        Vector3D Start,
        Vector3D End,
        double MaximumDeviation);

    private readonly record struct RoutingFrame(
        Vector3D Origin,
        Vector3D XAxis,
        Vector3D YAxis,
        Vector3D ZAxis)
    {
        public static RoutingFrame Create(
            Vector3D origin,
            Vector3D outwardDirection,
            Vector3D wideFaceNormal)
        {
            var xAxis = outwardDirection.Normalize();
            var zAxis = wideFaceNormal.Normalize();
            var yAxis = Vector3D.Cross(zAxis, xAxis).Normalize();
            return new RoutingFrame(origin, xAxis, yAxis, zAxis);
        }

        public Vector3D ToLocalPoint(Vector3D point) => ToLocalDirection(point - Origin);

        public Vector3D ToLocalDirection(Vector3D direction) => new(
            Vector3D.Dot(direction, XAxis),
            Vector3D.Dot(direction, YAxis),
            Vector3D.Dot(direction, ZAxis));

        public Vector3D ToWorldPoint(Vector3D point) =>
            Origin +
            (XAxis * point.X) +
            (YAxis * point.Y) +
            (ZAxis * point.Z);

        public AxisAlignedBox ToLocalBounds(AxisAlignedBox bounds) =>
            TransformBounds(bounds, ToLocalPoint);

        public AxisAlignedBox ToWorldBounds(AxisAlignedBox bounds) =>
            TransformBounds(bounds, ToWorldPoint);

        private static AxisAlignedBox TransformBounds(
            AxisAlignedBox bounds,
            Func<Vector3D, Vector3D> transform)
        {
            var corners = new[]
            {
                new Vector3D(bounds.Minimum.X, bounds.Minimum.Y, bounds.Minimum.Z),
                new Vector3D(bounds.Minimum.X, bounds.Minimum.Y, bounds.Maximum.Z),
                new Vector3D(bounds.Minimum.X, bounds.Maximum.Y, bounds.Minimum.Z),
                new Vector3D(bounds.Minimum.X, bounds.Maximum.Y, bounds.Maximum.Z),
                new Vector3D(bounds.Maximum.X, bounds.Minimum.Y, bounds.Minimum.Z),
                new Vector3D(bounds.Maximum.X, bounds.Minimum.Y, bounds.Maximum.Z),
                new Vector3D(bounds.Maximum.X, bounds.Maximum.Y, bounds.Minimum.Z),
                new Vector3D(bounds.Maximum.X, bounds.Maximum.Y, bounds.Maximum.Z),
            };
            var transformed = corners.Select(transform).ToArray();
            return new AxisAlignedBox(
                new Vector3D(
                    transformed.Min(point => point.X),
                    transformed.Min(point => point.Y),
                    transformed.Min(point => point.Z)),
                new Vector3D(
                    transformed.Max(point => point.X),
                    transformed.Max(point => point.Y),
                    transformed.Max(point => point.Z)));
        }
    }

    private readonly record struct SearchState(
        GridIndex Node,
        AxisDirection Direction,
        AxisDirection Normal,
        int RunStartCoordinateIndex,
        bool IsFirstSegment,
        int BendCount,
        BendKind? PreviousBendKind);
}

internal enum CartesianAxis
{
    X,
    Y,
    Z,
}

internal enum AxisDirection
{
    PositiveX,
    NegativeX,
    PositiveY,
    NegativeY,
    PositiveZ,
    NegativeZ,
}

internal static class AxisDirections
{
    public static bool TryFromVector(Vector3D vector, out AxisDirection direction)
    {
        direction = AxisDirection.PositiveX;
        if (vector.Length <= GeometryTolerance.Value)
        {
            return false;
        }

        var normalized = vector.Normalize();
        var components = new[] { Math.Abs(normalized.X), Math.Abs(normalized.Y), Math.Abs(normalized.Z) };
        var maximum = components.Max();
        if (maximum < 1 - 1e-7)
        {
            return false;
        }

        var axis = Array.IndexOf(components, maximum);
        direction = axis switch
        {
            0 => normalized.X >= 0 ? AxisDirection.PositiveX : AxisDirection.NegativeX,
            1 => normalized.Y >= 0 ? AxisDirection.PositiveY : AxisDirection.NegativeY,
            _ => normalized.Z >= 0 ? AxisDirection.PositiveZ : AxisDirection.NegativeZ,
        };
        return true;
    }

    public static CartesianAxis AxisOf(AxisDirection direction) => direction switch
    {
        AxisDirection.PositiveX or AxisDirection.NegativeX => CartesianAxis.X,
        AxisDirection.PositiveY or AxisDirection.NegativeY => CartesianAxis.Y,
        _ => CartesianAxis.Z,
    };

    public static bool SameAxis(AxisDirection left, AxisDirection right) => AxisOf(left) == AxisOf(right);

    public static AxisDirection Opposite(AxisDirection direction) => direction switch
    {
        AxisDirection.PositiveX => AxisDirection.NegativeX,
        AxisDirection.NegativeX => AxisDirection.PositiveX,
        AxisDirection.PositiveY => AxisDirection.NegativeY,
        AxisDirection.NegativeY => AxisDirection.PositiveY,
        AxisDirection.PositiveZ => AxisDirection.NegativeZ,
        AxisDirection.NegativeZ => AxisDirection.PositiveZ,
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    public static Vector3D ToVector(AxisDirection direction) => direction switch
    {
        AxisDirection.PositiveX => Vector3D.UnitX,
        AxisDirection.NegativeX => -Vector3D.UnitX,
        AxisDirection.PositiveY => Vector3D.UnitY,
        AxisDirection.NegativeY => -Vector3D.UnitY,
        AxisDirection.PositiveZ => Vector3D.UnitZ,
        AxisDirection.NegativeZ => -Vector3D.UnitZ,
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    public static AxisDirection FromSegment(Vector3D start, Vector3D end)
    {
        if (!TryFromVector(end - start, out var direction))
        {
            throw new InvalidOperationException("Routing grid produced a non-axis-aligned edge.");
        }

        return direction;
    }

    public static AxisDirection RotateNormalAtTurn(
        AxisDirection normal,
        AxisDirection incoming,
        AxisDirection outgoing)
    {
        var turnAxis = Vector3D.Cross(ToVector(incoming), ToVector(outgoing)).Normalize();
        var rotated = Vector3D.Cross(turnAxis, ToVector(normal)) +
                      (turnAxis * Vector3D.Dot(turnAxis, ToVector(normal)));
        if (!TryFromVector(rotated, out var result))
        {
            throw new InvalidOperationException("A route turn produced a non-orthogonal section frame.");
        }

        return result;
    }
}

internal readonly record struct GridIndex(int X, int Y, int Z);

internal sealed class RoutingGrid
{
    private readonly double[] _x;
    private readonly double[] _y;
    private readonly double[] _z;
    private readonly bool[] _validNodes;

    private RoutingGrid(double[] x, double[] y, double[] z, bool[] validNodes)
    {
        _x = x;
        _y = y;
        _z = z;
        _validNodes = validNodes;
    }

    public static GridCreationResult TryCreate(
        AxisAlignedBox envelope,
        Vector3D start,
        Vector3D end,
        Vector3D startLead,
        Vector3D endLead,
        IReadOnlyList<InflatedObstacle> obstacles,
        RoutingRules rules,
        double leadLength)
    {
        var x = new List<double> { envelope.Minimum.X, envelope.Maximum.X, start.X, end.X, startLead.X, endLead.X };
        var y = new List<double> { envelope.Minimum.Y, envelope.Maximum.Y, start.Y, end.Y, startLead.Y, endLead.Y };
        var z = new List<double> { envelope.Minimum.Z, envelope.Maximum.Z, start.Z, end.Z, startLead.Z, endLead.Z };
        var detourOffset = Math.Max(rules.GridMargin, leadLength);

        foreach (var obstacle in obstacles)
        {
            AddIfInside(x, obstacle.Bounds.Minimum.X - detourOffset, envelope.Minimum.X, envelope.Maximum.X);
            AddIfInside(x, obstacle.Bounds.Maximum.X + detourOffset, envelope.Minimum.X, envelope.Maximum.X);
            AddIfInside(y, obstacle.Bounds.Minimum.Y - detourOffset, envelope.Minimum.Y, envelope.Maximum.Y);
            AddIfInside(y, obstacle.Bounds.Maximum.Y + detourOffset, envelope.Minimum.Y, envelope.Maximum.Y);
            AddIfInside(z, obstacle.Bounds.Minimum.Z - detourOffset, envelope.Minimum.Z, envelope.Maximum.Z);
            AddIfInside(z, obstacle.Bounds.Maximum.Z + detourOffset, envelope.Minimum.Z, envelope.Maximum.Z);
        }

        var xs = SortAndMerge(x);
        var ys = SortAndMerge(y);
        var zs = SortAndMerge(z);
        var nodeCount = (long)xs.Length * ys.Length * zs.Length;
        if (nodeCount > rules.MaximumGridNodes || nodeCount > int.MaxValue)
        {
            return new GridCreationResult(
                null,
                PlanningFailureCode.GridLimitExceeded,
                $"The orthogonal routing grid requires {nodeCount} nodes, exceeding the configured limit of {rules.MaximumGridNodes}.");
        }

        var valid = new bool[(int)nodeCount];
        var grid = new RoutingGrid(xs, ys, zs, valid);
        for (var ix = 0; ix < xs.Length; ix++)
        {
            for (var iy = 0; iy < ys.Length; iy++)
            {
                for (var iz = 0; iz < zs.Length; iz++)
                {
                    var point = new Vector3D(xs[ix], ys[iy], zs[iz]);
                    valid[grid.Flatten(new GridIndex(ix, iy, iz))] =
                        !obstacles.Any(obstacle => obstacle.Bounds.Contains(point));
                }
            }
        }

        return new GridCreationResult(grid, PlanningFailureCode.None, null);
    }

    public GridIndex GetNodeAt(Vector3D point) => new(
        FindCoordinate(_x, point.X),
        FindCoordinate(_y, point.Y),
        FindCoordinate(_z, point.Z));

    public bool IsNodeValid(GridIndex node) => _validNodes[Flatten(node)];

    public Vector3D GetPoint(GridIndex node) => new(_x[node.X], _y[node.Y], _z[node.Z]);

    public int GetCoordinateIndex(Vector3D point, CartesianAxis axis) => axis switch
    {
        CartesianAxis.X => FindCoordinate(_x, point.X),
        CartesianAxis.Y => FindCoordinate(_y, point.Y),
        _ => FindCoordinate(_z, point.Z),
    };

    public int GetNodeCoordinateIndex(GridIndex node, CartesianAxis axis) => axis switch
    {
        CartesianAxis.X => node.X,
        CartesianAxis.Y => node.Y,
        _ => node.Z,
    };

    public double GetRunLength(GridIndex node, AxisDirection direction, int runStartCoordinateIndex)
    {
        var axis = AxisDirections.AxisOf(direction);
        var current = GetNodeCoordinateIndex(node, axis);
        var coordinates = axis switch
        {
            CartesianAxis.X => _x,
            CartesianAxis.Y => _y,
            _ => _z,
        };
        return Math.Abs(coordinates[current] - coordinates[runStartCoordinateIndex]);
    }

    public IEnumerable<GridIndex> GetNeighbors(GridIndex node)
    {
        var candidates = new[]
        {
            new GridIndex(node.X + 1, node.Y, node.Z),
            new GridIndex(node.X - 1, node.Y, node.Z),
            new GridIndex(node.X, node.Y + 1, node.Z),
            new GridIndex(node.X, node.Y - 1, node.Z),
            new GridIndex(node.X, node.Y, node.Z + 1),
            new GridIndex(node.X, node.Y, node.Z - 1),
        };

        foreach (var candidate in candidates)
        {
            if (candidate.X >= 0 && candidate.X < _x.Length &&
                candidate.Y >= 0 && candidate.Y < _y.Length &&
                candidate.Z >= 0 && candidate.Z < _z.Length &&
                IsNodeValid(candidate))
            {
                yield return candidate;
            }
        }
    }

    private int Flatten(GridIndex node) => ((node.X * _y.Length) + node.Y) * _z.Length + node.Z;

    private static void AddIfInside(List<double> coordinates, double value, double minimum, double maximum)
    {
        if (value >= minimum - GeometryTolerance.Value && value <= maximum + GeometryTolerance.Value)
        {
            coordinates.Add(Math.Clamp(value, minimum, maximum));
        }
    }

    private static double[] SortAndMerge(List<double> values)
    {
        values.Sort();
        var merged = new List<double>(values.Count);
        foreach (var value in values)
        {
            if (merged.Count == 0 || Math.Abs(value - merged[^1]) > GeometryTolerance.Value)
            {
                merged.Add(value);
            }
        }

        return merged.ToArray();
    }

    private static int FindCoordinate(IReadOnlyList<double> coordinates, double value)
    {
        for (var index = 0; index < coordinates.Count; index++)
        {
            if (Math.Abs(coordinates[index] - value) <= GeometryTolerance.Value)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"Coordinate {value} is missing from the routing grid.");
    }
}

internal sealed record GridCreationResult(
    RoutingGrid? Grid,
    PlanningFailureCode FailureCode,
    string? Error);
