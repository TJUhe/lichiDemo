namespace BusbarAutomation.Core;

public readonly record struct Vector3D(double X, double Y, double Z)
{
    public static Vector3D Zero => new(0, 0, 0);
    public static Vector3D UnitX => new(1, 0, 0);
    public static Vector3D UnitY => new(0, 1, 0);
    public static Vector3D UnitZ => new(0, 0, 1);

    public double LengthSquared => (X * X) + (Y * Y) + (Z * Z);
    public double Length => Math.Sqrt(LengthSquared);

    public Vector3D Normalize()
    {
        var length = Length;
        if (length <= GeometryTolerance.Value)
        {
            throw new InvalidOperationException("A zero-length vector cannot be normalized.");
        }

        return this / length;
    }

    public bool NearlyEquals(Vector3D other, double tolerance = GeometryTolerance.Value) =>
        Math.Abs(X - other.X) <= tolerance &&
        Math.Abs(Y - other.Y) <= tolerance &&
        Math.Abs(Z - other.Z) <= tolerance;

    public static double Dot(Vector3D left, Vector3D right) =>
        (left.X * right.X) + (left.Y * right.Y) + (left.Z * right.Z);

    public static Vector3D Cross(Vector3D left, Vector3D right) => new(
        (left.Y * right.Z) - (left.Z * right.Y),
        (left.Z * right.X) - (left.X * right.Z),
        (left.X * right.Y) - (left.Y * right.X));

    public static Vector3D operator +(Vector3D left, Vector3D right) =>
        new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    public static Vector3D operator -(Vector3D left, Vector3D right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    public static Vector3D operator -(Vector3D value) => new(-value.X, -value.Y, -value.Z);

    public static Vector3D operator *(Vector3D value, double scalar) =>
        new(value.X * scalar, value.Y * scalar, value.Z * scalar);

    public static Vector3D operator *(double scalar, Vector3D value) => value * scalar;

    public static Vector3D operator /(Vector3D value, double scalar) =>
        new(value.X / scalar, value.Y / scalar, value.Z / scalar);
}

/// <summary>
/// Affine 4x4 transform using column-vector convention. Translation occupies M14/M24/M34.
/// </summary>
public readonly record struct Transform4x4D(
    double M11, double M12, double M13, double M14,
    double M21, double M22, double M23, double M24,
    double M31, double M32, double M33, double M34,
    double M41, double M42, double M43, double M44)
{
    public static Transform4x4D Identity => new(
        1, 0, 0, 0,
        0, 1, 0, 0,
        0, 0, 1, 0,
        0, 0, 0, 1);

    public static Transform4x4D CreateTranslation(double x, double y, double z) => new(
        1, 0, 0, x,
        0, 1, 0, y,
        0, 0, 1, z,
        0, 0, 0, 1);

    public static Transform4x4D CreateRotationX(double radians)
    {
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        return new(
            1, 0, 0, 0,
            0, cosine, -sine, 0,
            0, sine, cosine, 0,
            0, 0, 0, 1);
    }

    public static Transform4x4D CreateRotationY(double radians)
    {
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        return new(
            cosine, 0, sine, 0,
            0, 1, 0, 0,
            -sine, 0, cosine, 0,
            0, 0, 0, 1);
    }

    public static Transform4x4D CreateRotationZ(double radians)
    {
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        return new(
            cosine, -sine, 0, 0,
            sine, cosine, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1);
    }

    public Vector3D TransformPoint(Vector3D point)
    {
        var x = (M11 * point.X) + (M12 * point.Y) + (M13 * point.Z) + M14;
        var y = (M21 * point.X) + (M22 * point.Y) + (M23 * point.Z) + M24;
        var z = (M31 * point.X) + (M32 * point.Y) + (M33 * point.Z) + M34;
        var w = (M41 * point.X) + (M42 * point.Y) + (M43 * point.Z) + M44;

        if (Math.Abs(w) <= GeometryTolerance.Value)
        {
            throw new InvalidOperationException("The transform maps the point to an invalid homogeneous coordinate.");
        }

        return Math.Abs(w - 1) <= GeometryTolerance.Value
            ? new Vector3D(x, y, z)
            : new Vector3D(x / w, y / w, z / w);
    }

    public Vector3D TransformDirection(Vector3D direction) => new(
        (M11 * direction.X) + (M12 * direction.Y) + (M13 * direction.Z),
        (M21 * direction.X) + (M22 * direction.Y) + (M23 * direction.Z),
        (M31 * direction.X) + (M32 * direction.Y) + (M33 * direction.Z));

    public bool IsRigid(double tolerance = 1e-7)
    {
        if (Math.Abs(M41) > tolerance || Math.Abs(M42) > tolerance ||
            Math.Abs(M43) > tolerance || Math.Abs(M44 - 1) > tolerance)
        {
            return false;
        }

        var x = TransformDirection(Vector3D.UnitX);
        var y = TransformDirection(Vector3D.UnitY);
        var z = TransformDirection(Vector3D.UnitZ);
        return Math.Abs(x.Length - 1) <= tolerance &&
               Math.Abs(y.Length - 1) <= tolerance &&
               Math.Abs(z.Length - 1) <= tolerance &&
               Math.Abs(Vector3D.Dot(x, y)) <= tolerance &&
               Math.Abs(Vector3D.Dot(y, z)) <= tolerance &&
               Math.Abs(Vector3D.Dot(z, x)) <= tolerance &&
               Math.Abs(Math.Abs(Vector3D.Dot(x, Vector3D.Cross(y, z))) - 1) <= tolerance;
    }

    public static Transform4x4D operator *(Transform4x4D left, Transform4x4D right) => new(
        DotRowColumn(left, 1, right, 1), DotRowColumn(left, 1, right, 2), DotRowColumn(left, 1, right, 3), DotRowColumn(left, 1, right, 4),
        DotRowColumn(left, 2, right, 1), DotRowColumn(left, 2, right, 2), DotRowColumn(left, 2, right, 3), DotRowColumn(left, 2, right, 4),
        DotRowColumn(left, 3, right, 1), DotRowColumn(left, 3, right, 2), DotRowColumn(left, 3, right, 3), DotRowColumn(left, 3, right, 4),
        DotRowColumn(left, 4, right, 1), DotRowColumn(left, 4, right, 2), DotRowColumn(left, 4, right, 3), DotRowColumn(left, 4, right, 4));

    private static double DotRowColumn(Transform4x4D left, int row, Transform4x4D right, int column) =>
        (Get(left, row, 1) * Get(right, 1, column)) +
        (Get(left, row, 2) * Get(right, 2, column)) +
        (Get(left, row, 3) * Get(right, 3, column)) +
        (Get(left, row, 4) * Get(right, 4, column));

    private static double Get(Transform4x4D matrix, int row, int column) => (row, column) switch
    {
        (1, 1) => matrix.M11,
        (1, 2) => matrix.M12,
        (1, 3) => matrix.M13,
        (1, 4) => matrix.M14,
        (2, 1) => matrix.M21,
        (2, 2) => matrix.M22,
        (2, 3) => matrix.M23,
        (2, 4) => matrix.M24,
        (3, 1) => matrix.M31,
        (3, 2) => matrix.M32,
        (3, 3) => matrix.M33,
        (3, 4) => matrix.M34,
        (4, 1) => matrix.M41,
        (4, 2) => matrix.M42,
        (4, 3) => matrix.M43,
        (4, 4) => matrix.M44,
        _ => throw new ArgumentOutOfRangeException(nameof(row)),
    };
}

public sealed record AxisAlignedBox
{
    public AxisAlignedBox(Vector3D minimum, Vector3D maximum)
    {
        if (minimum.X > maximum.X || minimum.Y > maximum.Y || minimum.Z > maximum.Z)
        {
            throw new ArgumentException("AABB minimum coordinates must not exceed maximum coordinates.");
        }

        Minimum = minimum;
        Maximum = maximum;
    }

    public Vector3D Minimum { get; }
    public Vector3D Maximum { get; }

    public AxisAlignedBox Inflate(double amount)
    {
        var offset = new Vector3D(amount, amount, amount);
        return new AxisAlignedBox(Minimum - offset, Maximum + offset);
    }

    public bool TryDeflate(double amount, out AxisAlignedBox? result)
    {
        var offset = new Vector3D(amount, amount, amount);
        var minimum = Minimum + offset;
        var maximum = Maximum - offset;
        if (minimum.X > maximum.X || minimum.Y > maximum.Y || minimum.Z > maximum.Z)
        {
            result = null;
            return false;
        }

        result = new AxisAlignedBox(minimum, maximum);
        return true;
    }

    public bool Contains(Vector3D point, double tolerance = GeometryTolerance.Value) =>
        point.X >= Minimum.X - tolerance && point.X <= Maximum.X + tolerance &&
        point.Y >= Minimum.Y - tolerance && point.Y <= Maximum.Y + tolerance &&
        point.Z >= Minimum.Z - tolerance && point.Z <= Maximum.Z + tolerance;

    public bool IntersectsSegment(Vector3D start, Vector3D end, double tolerance = GeometryTolerance.Value)
    {
        var direction = end - start;
        var minimumParameter = 0.0;
        var maximumParameter = 1.0;

        return Clip(start.X, direction.X, Minimum.X - tolerance, Maximum.X + tolerance, ref minimumParameter, ref maximumParameter) &&
               Clip(start.Y, direction.Y, Minimum.Y - tolerance, Maximum.Y + tolerance, ref minimumParameter, ref maximumParameter) &&
               Clip(start.Z, direction.Z, Minimum.Z - tolerance, Maximum.Z + tolerance, ref minimumParameter, ref maximumParameter);
    }

    private static bool Clip(
        double origin,
        double direction,
        double minimum,
        double maximum,
        ref double minimumParameter,
        ref double maximumParameter)
    {
        if (Math.Abs(direction) <= GeometryTolerance.Value)
        {
            return origin >= minimum && origin <= maximum;
        }

        var inverse = 1 / direction;
        var first = (minimum - origin) * inverse;
        var second = (maximum - origin) * inverse;
        if (first > second)
        {
            (first, second) = (second, first);
        }

        minimumParameter = Math.Max(minimumParameter, first);
        maximumParameter = Math.Min(maximumParameter, second);
        return minimumParameter <= maximumParameter;
    }
}

internal static class GeometryTolerance
{
    public const double Value = 1e-8;
}
