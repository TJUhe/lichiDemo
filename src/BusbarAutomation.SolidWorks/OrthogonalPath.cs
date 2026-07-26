using System;
using System.Collections.Generic;

namespace BusbarAutomation.SolidWorks
{
    internal sealed class PreparedBusbar
    {
        public string Name { get; set; }
        public double WidthMeters { get; set; }
        public double ThicknessMeters { get; set; }
        public double? UniformCenterlineRadiusMeters { get; set; }
        public List<double> BendCenterlineRadiiMeters { get; set; }
        public double CenterlineLengthMeters { get; set; }
        public Vector3 StartWideFaceNormal { get; set; }
        public List<Vector3> Points { get; set; }
        public List<PathPrimitive> Primitives { get; set; }
    }

    internal struct Vector3
    {
        public Vector3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double X { get; private set; }
        public double Y { get; private set; }
        public double Z { get; private set; }

        public double Length
        {
            get { return Math.Sqrt((X * X) + (Y * Y) + (Z * Z)); }
        }

        public Vector3 Normalized()
        {
            var length = Length;
            if (length <= OrthogonalPath.ToleranceMeters)
            {
                throw new InvalidOperationException("Cannot normalize a zero-length vector.");
            }

            return this / length;
        }

        public static double Dot(Vector3 left, Vector3 right)
        {
            return (left.X * right.X) + (left.Y * right.Y) + (left.Z * right.Z);
        }

        public static Vector3 Cross(Vector3 left, Vector3 right)
        {
            return new Vector3(
                (left.Y * right.Z) - (left.Z * right.Y),
                (left.Z * right.X) - (left.X * right.Z),
                (left.X * right.Y) - (left.Y * right.X));
        }

        public static Vector3 operator +(Vector3 left, Vector3 right)
        {
            return new Vector3(left.X + right.X, left.Y + right.Y, left.Z + right.Z);
        }

        public static Vector3 operator -(Vector3 left, Vector3 right)
        {
            return new Vector3(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
        }

        public static Vector3 operator *(Vector3 value, double factor)
        {
            return new Vector3(value.X * factor, value.Y * factor, value.Z * factor);
        }

        public static Vector3 operator /(Vector3 value, double divisor)
        {
            return new Vector3(value.X / divisor, value.Y / divisor, value.Z / divisor);
        }
    }

    internal sealed class PathPrimitive
    {
        private PathPrimitive(Vector3 start, Vector3 end, Vector3 pointOnArc, bool isArc, double arcRadius)
        {
            Start = start;
            End = end;
            PointOnArc = pointOnArc;
            IsArc = isArc;
            ArcRadius = arcRadius;
        }

        public Vector3 Start { get; private set; }
        public Vector3 End { get; private set; }
        public Vector3 PointOnArc { get; private set; }
        public bool IsArc { get; private set; }
        public double ArcRadius { get; private set; }

        public static PathPrimitive Line(Vector3 start, Vector3 end)
        {
            return new PathPrimitive(start, end, default(Vector3), false, 0.0);
        }

        public static PathPrimitive Arc(Vector3 start, Vector3 end, Vector3 pointOnArc, double radius)
        {
            return new PathPrimitive(start, end, pointOnArc, true, radius);
        }
    }

    internal static class OrthogonalPath
    {
        internal const double ToleranceMeters = 1e-9;
        private const double MillimetersToMeters = 0.001;

        public static PreparedBusbar Prepare(BusbarRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }

            var widthMm = request.WidthMm ?? 30.0;
            var thicknessMm = request.ThicknessMm ?? 5.0;
            var fallbackRadiusMm = request.CenterlineRadiusMm ?? 20.0;

            RequirePositiveFinite(widthMm, "widthMm");
            RequirePositiveFinite(thicknessMm, "thicknessMm");
            RequirePositiveFinite(fallbackRadiusMm, "centerlineRadiusMm");

            if (request.PointsMm == null || request.PointsMm.Count < 2)
            {
                throw new InvalidOperationException("pointsMm must contain at least two points.");
            }

            var rawPoints = new List<Vector3>(request.PointsMm.Count);
            for (var index = 0; index < request.PointsMm.Count; index++)
            {
                var point = request.PointsMm[index];
                if (point == null || !IsFinite(point.X) || !IsFinite(point.Y) || !IsFinite(point.Z))
                {
                    throw new InvalidOperationException("pointsMm[" + index + "] contains a non-finite coordinate.");
                }

                rawPoints.Add(new Vector3(
                    point.X * MillimetersToMeters,
                    point.Y * MillimetersToMeters,
                    point.Z * MillimetersToMeters));
            }

            var points = CollapseCollinearPoints(rawPoints);
            var directions = new List<Vector3>(points.Count - 1);
            var lengths = new List<double>(points.Count - 1);

            for (var index = 0; index < points.Count - 1; index++)
            {
                var delta = points[index + 1] - points[index];
                if (delta.Length <= ToleranceMeters)
                {
                    throw new InvalidOperationException(
                        "Path segment " + index + " has zero length.");
                }

                directions.Add(delta.Normalized());
                lengths.Add(delta.Length);
            }

            for (var index = 1; index < directions.Count; index++)
            {
                if (Math.Abs(Vector3.Dot(directions[index - 1], directions[index])) > ToleranceMeters)
                {
                    throw new InvalidOperationException("Path corner " + index + " is not a 90-degree turn.");
                }
            }

            var startWideFaceNormal = ResolveStartWideFaceNormal(request.StartWideFaceNormal, directions[0]);

            var cornerCount = Math.Max(0, points.Count - 2);
            var radii = new List<double>(cornerCount);
            if (request.BendCenterlineRadiiMm == null)
            {
                for (var index = 0; index < cornerCount; index++)
                {
                    radii.Add(fallbackRadiusMm * MillimetersToMeters);
                }
            }
            else
            {
                if (request.BendCenterlineRadiiMm.Count != cornerCount)
                {
                    throw new InvalidOperationException(
                        "bendCenterlineRadiiMm must contain exactly one radius per retained path corner. "
                        + "Expected " + cornerCount + ", actual " + request.BendCenterlineRadiiMm.Count + ".");
                }

                for (var index = 0; index < request.BendCenterlineRadiiMm.Count; index++)
                {
                    var radiusMm = request.BendCenterlineRadiiMm[index];
                    RequirePositiveFinite(radiusMm, "bendCenterlineRadiiMm[" + index + "]");
                    radii.Add(radiusMm * MillimetersToMeters);
                }
            }

            for (var segmentIndex = 0; segmentIndex < lengths.Count; segmentIndex++)
            {
                var requiredTrim = 0.0;
                if (segmentIndex > 0)
                {
                    requiredTrim += radii[segmentIndex - 1];
                }

                if (segmentIndex < lengths.Count - 1)
                {
                    requiredTrim += radii[segmentIndex];
                }

                if (lengths[segmentIndex] <= requiredTrim + ToleranceMeters)
                {
                    throw new InvalidOperationException(
                        "Path segment " + segmentIndex + " is too short for the requested centerline radius. "
                        + "Length must be greater than " + (requiredTrim / MillimetersToMeters).ToString("0.###") + " mm.");
                }
            }

            var primitives = CreatePrimitives(points, directions, radii);
            return new PreparedBusbar
            {
                Name = string.IsNullOrWhiteSpace(request.Name) ? "Busbar_30x5" : request.Name.Trim(),
                WidthMeters = widthMm * MillimetersToMeters,
                ThicknessMeters = thicknessMm * MillimetersToMeters,
                UniformCenterlineRadiusMeters = GetUniformRadius(radii, fallbackRadiusMm * MillimetersToMeters),
                BendCenterlineRadiiMeters = radii,
                CenterlineLengthMeters = GetCenterlineLength(primitives),
                StartWideFaceNormal = startWideFaceNormal,
                Points = points,
                Primitives = primitives
            };
        }

        private static List<Vector3> CollapseCollinearPoints(List<Vector3> rawPoints)
        {
            var result = new List<Vector3>();
            foreach (var point in rawPoints)
            {
                if (result.Count > 0 && (point - result[result.Count - 1]).Length <= ToleranceMeters)
                {
                    throw new InvalidOperationException("Path contains duplicate adjacent points.");
                }

                if (result.Count >= 2)
                {
                    var first = result[result.Count - 1] - result[result.Count - 2];
                    var second = point - result[result.Count - 1];
                    var firstDirection = first.Normalized();
                    var secondDirection = second.Normalized();
                    if (Vector3.Cross(firstDirection, secondDirection).Length <= ToleranceMeters)
                    {
                        if (Vector3.Dot(first, second) <= 0.0)
                        {
                            throw new InvalidOperationException("Path contains a 180-degree reversal.");
                        }

                        result[result.Count - 1] = point;
                        continue;
                    }
                }

                result.Add(point);
            }

            return result;
        }

        private static List<PathPrimitive> CreatePrimitives(
            IList<Vector3> points,
            IList<Vector3> directions,
            IList<double> radii)
        {
            var primitives = new List<PathPrimitive>();
            var cursor = points[0];

            for (var cornerIndex = 1; cornerIndex < points.Count - 1; cornerIndex++)
            {
                var radius = radii[cornerIndex - 1];
                var incoming = directions[cornerIndex - 1];
                var outgoing = directions[cornerIndex];
                var corner = points[cornerIndex];
                var tangentIn = corner - (incoming * radius);
                var tangentOut = corner + (outgoing * radius);

                if ((tangentIn - cursor).Length > ToleranceMeters)
                {
                    primitives.Add(PathPrimitive.Line(cursor, tangentIn));
                }

                var center = corner - (incoming * radius) + (outgoing * radius);
                var startRadius = tangentIn - center;
                var endRadius = tangentOut - center;
                var pointOnArc = center + ((startRadius + endRadius) / Math.Sqrt(2.0));
                primitives.Add(PathPrimitive.Arc(tangentIn, tangentOut, pointOnArc, radius));
                cursor = tangentOut;
            }

            var finalPoint = points[points.Count - 1];
            if ((finalPoint - cursor).Length > ToleranceMeters)
            {
                primitives.Add(PathPrimitive.Line(cursor, finalPoint));
            }

            return primitives;
        }

        private static double GetCenterlineLength(IList<PathPrimitive> primitives)
        {
            var length = 0.0;
            foreach (var primitive in primitives)
            {
                length += primitive.IsArc
                    ? primitive.ArcRadius * Math.PI / 2.0
                    : (primitive.End - primitive.Start).Length;
            }

            return length;
        }

        private static double? GetUniformRadius(IList<double> radii, double fallbackRadius)
        {
            if (radii.Count == 0)
            {
                return fallbackRadius;
            }

            var first = radii[0];
            for (var index = 1; index < radii.Count; index++)
            {
                if (Math.Abs(radii[index] - first) > ToleranceMeters)
                {
                    return null;
                }
            }

            return first;
        }

        private static Vector3 ResolveStartWideFaceNormal(VectorRequest requested, Vector3 tangent)
        {
            if (requested == null)
            {
                var reference = Math.Abs(Vector3.Dot(tangent, new Vector3(0.0, 0.0, 1.0))) < 0.9
                    ? new Vector3(0.0, 0.0, 1.0)
                    : new Vector3(0.0, 1.0, 0.0);
                var widthAxis = Vector3.Cross(reference, tangent).Normalized();
                return Vector3.Cross(tangent, widthAxis).Normalized();
            }

            if (!IsFinite(requested.X) || !IsFinite(requested.Y) || !IsFinite(requested.Z))
            {
                throw new InvalidOperationException("startWideFaceNormal contains a non-finite coordinate.");
            }

            var normal = new Vector3(requested.X, requested.Y, requested.Z).Normalized();
            if (Math.Abs(Vector3.Dot(normal, tangent)) > 1e-7)
            {
                throw new InvalidOperationException("startWideFaceNormal must be perpendicular to the first path segment.");
            }

            return normal;
        }

        private static void RequirePositiveFinite(double value, string name)
        {
            if (!IsFinite(value) || value <= 0.0)
            {
                throw new InvalidOperationException(name + " must be a positive finite number.");
            }
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
