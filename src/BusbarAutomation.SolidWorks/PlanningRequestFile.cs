using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using BusbarAutomation.Core;

namespace BusbarAutomation.SolidWorks
{
    [DataContract]
    internal sealed class PlanningRequestFile
    {
        [DataMember(Name = "name", IsRequired = false)]
        public string Name { get; set; }

        [DataMember(Name = "startPort", IsRequired = true)]
        public PortFile StartPort { get; set; }

        [DataMember(Name = "endPort", IsRequired = true)]
        public PortFile EndPort { get; set; }

        [DataMember(Name = "section", IsRequired = true)]
        public SectionFile Section { get; set; }

        [DataMember(Name = "rules", IsRequired = true)]
        public RulesFile Rules { get; set; }

        [DataMember(Name = "obstacles", IsRequired = false, EmitDefaultValue = false)]
        public List<ObstacleFile> Obstacles { get; set; }

        [DataMember(Name = "routingEnvelope", IsRequired = false, EmitDefaultValue = false)]
        public BoxFile RoutingEnvelope { get; set; }

        public static PlanningRequestFile Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Planning input JSON was not found.", path);
            }

            var serializer = new DataContractJsonSerializer(typeof(PlanningRequestFile));
            using (var stream = File.OpenRead(path))
            {
                var file = serializer.ReadObject(stream) as PlanningRequestFile;
                if (file == null)
                {
                    throw new SerializationException("The planning input did not contain an object.");
                }

                return file;
            }
        }

        public PlanningRequest ToCoreRequest()
        {
            if (StartPort == null || EndPort == null || Section == null || Rules == null)
            {
                throw new SerializationException("startPort, endPort, section, and rules are required.");
            }

            var obstacles = new List<RoutingObstacle>();
            if (Obstacles != null)
            {
                for (var index = 0; index < Obstacles.Count; index++)
                {
                    var obstacle = Obstacles[index];
                    if (obstacle == null || obstacle.Bounds == null)
                    {
                        throw new SerializationException("obstacles[" + index + "] requires bounds.");
                    }

                    obstacles.Add(new RoutingObstacle(
                        string.IsNullOrWhiteSpace(obstacle.Name) ? "obstacle-" + (index + 1) : obstacle.Name.Trim(),
                        obstacle.Bounds.ToCoreBox("obstacles[" + index + "].bounds")));
                }
            }

            return new PlanningRequest(
                StartPort.ToCorePort("startPort"),
                EndPort.ToCorePort("endPort"),
                new RectangularSection(Section.WidthMm, Section.ThicknessMm),
                new RoutingRules(
                    Rules.MinimumStraightLengthMm,
                    Rules.InnerBendRadiusMm,
                    Rules.ObstacleClearanceMm,
                    Rules.GridMarginMm,
                    Rules.MaximumBends ?? 8,
                    Rules.MaximumGridNodes ?? 250_000,
                    Rules.MaximumSearchStates ?? 1_000_000),
                obstacles,
                RoutingEnvelope == null ? null : RoutingEnvelope.ToCoreBox("routingEnvelope"));
        }
    }

    [DataContract]
    internal sealed class PortFile
    {
        [DataMember(Name = "name", IsRequired = false)]
        public string Name { get; set; }

        [DataMember(Name = "localPositionMm", IsRequired = true)]
        public VectorFile LocalPositionMm { get; set; }

        [DataMember(Name = "localOutwardDirection", IsRequired = true)]
        public VectorFile LocalOutwardDirection { get; set; }

        [DataMember(Name = "localWideFaceNormal", IsRequired = true)]
        public VectorFile LocalWideFaceNormal { get; set; }

        [DataMember(Name = "assemblyTransform", IsRequired = false, EmitDefaultValue = false)]
        public TransformFile AssemblyTransform { get; set; }

        public BusbarPort ToCorePort(string field)
        {
            if (LocalPositionMm == null || LocalOutwardDirection == null || LocalWideFaceNormal == null)
            {
                throw new SerializationException(
                    field + " requires localPositionMm, localOutwardDirection, and localWideFaceNormal.");
            }

            return new BusbarPort(
                string.IsNullOrWhiteSpace(Name) ? field : Name.Trim(),
                LocalPositionMm.ToCore(),
                LocalOutwardDirection.ToCore(),
                LocalWideFaceNormal.ToCore(),
                AssemblyTransform == null ? Transform4x4D.Identity : AssemblyTransform.ToCore(field + ".assemblyTransform"));
        }
    }

    [DataContract]
    internal sealed class SectionFile
    {
        [DataMember(Name = "widthMm", IsRequired = true)]
        public double WidthMm { get; set; }

        [DataMember(Name = "thicknessMm", IsRequired = true)]
        public double ThicknessMm { get; set; }
    }

    [DataContract]
    internal sealed class RulesFile
    {
        [DataMember(Name = "minimumStraightLengthMm", IsRequired = true)]
        public double MinimumStraightLengthMm { get; set; }

        [DataMember(Name = "innerBendRadiusMm", IsRequired = true)]
        public double InnerBendRadiusMm { get; set; }

        [DataMember(Name = "obstacleClearanceMm", IsRequired = true)]
        public double ObstacleClearanceMm { get; set; }

        [DataMember(Name = "gridMarginMm", IsRequired = true)]
        public double GridMarginMm { get; set; }

        [DataMember(Name = "maximumBends", IsRequired = false, EmitDefaultValue = false)]
        public int? MaximumBends { get; set; }

        [DataMember(Name = "maximumGridNodes", IsRequired = false, EmitDefaultValue = false)]
        public int? MaximumGridNodes { get; set; }

        [DataMember(Name = "maximumSearchStates", IsRequired = false, EmitDefaultValue = false)]
        public int? MaximumSearchStates { get; set; }
    }

    [DataContract]
    internal sealed class ObstacleFile
    {
        [DataMember(Name = "name", IsRequired = false)]
        public string Name { get; set; }

        [DataMember(Name = "bounds", IsRequired = true)]
        public BoxFile Bounds { get; set; }
    }

    [DataContract]
    internal sealed class BoxFile
    {
        [DataMember(Name = "minimumMm", IsRequired = true)]
        public VectorFile MinimumMm { get; set; }

        [DataMember(Name = "maximumMm", IsRequired = true)]
        public VectorFile MaximumMm { get; set; }

        public AxisAlignedBox ToCoreBox(string field)
        {
            if (MinimumMm == null || MaximumMm == null)
            {
                throw new SerializationException(field + " requires minimumMm and maximumMm.");
            }

            return new AxisAlignedBox(MinimumMm.ToCore(), MaximumMm.ToCore());
        }
    }

    [DataContract]
    internal sealed class VectorFile
    {
        [DataMember(Name = "x", IsRequired = true)]
        public double X { get; set; }

        [DataMember(Name = "y", IsRequired = true)]
        public double Y { get; set; }

        [DataMember(Name = "z", IsRequired = true)]
        public double Z { get; set; }

        public Vector3D ToCore()
        {
            return new Vector3D(X, Y, Z);
        }
    }

    [DataContract]
    internal sealed class TransformFile
    {
        [DataMember(Name = "rowMajor", IsRequired = true)]
        public List<double> RowMajor { get; set; }

        public Transform4x4D ToCore(string field)
        {
            if (RowMajor == null || RowMajor.Count != 16)
            {
                throw new SerializationException(field + ".rowMajor must contain exactly 16 numbers.");
            }

            return new Transform4x4D(
                RowMajor[0], RowMajor[1], RowMajor[2], RowMajor[3],
                RowMajor[4], RowMajor[5], RowMajor[6], RowMajor[7],
                RowMajor[8], RowMajor[9], RowMajor[10], RowMajor[11],
                RowMajor[12], RowMajor[13], RowMajor[14], RowMajor[15]);
        }
    }
}
