using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace BusbarAutomation.SolidWorks
{
    internal sealed class BuildResult
    {
        public string PartPath { get; set; }
        public string StepPath { get; set; }
        public string PreviewPath { get; set; }
        public int SolidBodyCount { get; set; }
        public int PathPointCount { get; set; }
        public int PathPrimitiveCount { get; set; }
        public double WidthMm { get; set; }
        public double ThicknessMm { get; set; }
        public double? UniformCenterlineRadiusMm { get; set; }
        public IReadOnlyList<double> BendCenterlineRadiiMm { get; set; }
        public Vector3 StartWideFaceNormal { get; set; }
        public double ExpectedVolumeCubicMillimeters { get; set; }
        public double VolumeCubicMillimeters { get; set; }
        public double VolumeErrorPercent { get; set; }
        public double MaximumEndpointPositionErrorMm { get; set; }
        public double MaximumEndpointDirectionErrorDegrees { get; set; }
    }

    internal sealed class SolidWorksBusbarBuilder
    {
        private readonly SldWorks _application;

        public SolidWorksBusbarBuilder(SldWorks application)
        {
            _application = application ?? throw new ArgumentNullException("application");
        }

        public BuildResult Build(
            BusbarRequest request,
            string partPath,
            string stepPath,
            string previewPath,
            string templateOverride)
        {
            var prepared = OrthogonalPath.Prepare(request);
            var templatePath = ResolvePartTemplate(templateOverride);
            Directory.CreateDirectory(Path.GetDirectoryName(partPath));
            if (stepPath != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(stepPath));
            }
            if (previewPath != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(previewPath));
            }

            var model = _application.INewDocument2(
                templatePath,
                (int)swDwgPaperSizes_e.swDwgPaperA4size,
                0.0,
                0.0);
            if (model == null)
            {
                throw new InvalidOperationException("SolidWorks failed to create a part from template: " + templatePath);
            }

            var profileFeature = CreateProfileSketch(model, prepared);
            var pathFeature = CreatePathSketch(model, prepared);
            var sweepFeature = CreateSweep(model, profileFeature, pathFeature);
            sweepFeature.Name = SanitizeFeatureName(prepared.Name) + "_Sweep";

            model.MaterialPropertyValues = new[]
            {
                0.72, 0.32, 0.12,
                0.8, 0.8, 0.25,
                0.25, 0.0, 0.0
            };

            if (!model.EditRebuild3())
            {
                throw new InvalidOperationException("SolidWorks reported a rebuild failure after creating the sweep.");
            }

            var bodyCount = GetSolidBodyCount(model);
            if (bodyCount != 1)
            {
                throw new InvalidOperationException(
                    "Expected one solid body after the sweep, but SolidWorks reported "
                    + bodyCount.ToString(CultureInfo.InvariantCulture) + ".");
            }

            var endpointGeometry = ValidateEndpointGeometry(model, prepared);

            var actualVolume = GetSolidBodyVolume(model);
            var expectedVolume = prepared.WidthMeters
                * prepared.ThicknessMeters
                * prepared.CenterlineLengthMeters;
            var relativeVolumeError = Math.Abs(actualVolume - expectedVolume) / expectedVolume;
            if (relativeVolumeError > 0.005)
            {
                throw new InvalidOperationException(
                    "The swept body volume differs from the rectangular-section path model by "
                    + (relativeVolumeError * 100.0).ToString("0.###", CultureInfo.InvariantCulture)
                    + "%. The path may self-intersect or the profile may be invalid.");
            }

            model.ShowNamedView2("*Isometric", (int)swStandardViews_e.swIsometricView);
            model.ViewZoomtofit2();
            if (previewPath != null && !model.SaveBMP(previewPath, 1600, 900))
            {
                throw new InvalidOperationException("SolidWorks failed to save the BMP preview: " + previewPath);
            }
            Save(model, partPath);

            if (stepPath != null)
            {
                Activate(model);
                model.ClearSelection2(true);
                Save(model, stepPath);
                model.EditRebuild3();
                Save(model, partPath);
            }

            return new BuildResult
            {
                PartPath = partPath,
                StepPath = stepPath,
                PreviewPath = previewPath,
                SolidBodyCount = bodyCount,
                PathPointCount = prepared.Points.Count,
                PathPrimitiveCount = prepared.Primitives.Count,
                WidthMm = prepared.WidthMeters * 1000.0,
                ThicknessMm = prepared.ThicknessMeters * 1000.0,
                UniformCenterlineRadiusMm = prepared.UniformCenterlineRadiusMeters.HasValue
                    ? (double?)(prepared.UniformCenterlineRadiusMeters.Value * 1000.0)
                    : null,
                BendCenterlineRadiiMm = ToMillimeters(prepared.BendCenterlineRadiiMeters),
                StartWideFaceNormal = prepared.StartWideFaceNormal,
                ExpectedVolumeCubicMillimeters = expectedVolume * 1000000000.0,
                VolumeCubicMillimeters = actualVolume * 1000000000.0,
                VolumeErrorPercent = relativeVolumeError * 100.0,
                MaximumEndpointPositionErrorMm = endpointGeometry.MaximumPositionErrorMeters * 1000.0,
                MaximumEndpointDirectionErrorDegrees = endpointGeometry.MaximumDirectionErrorDegrees
            };
        }

        private static IReadOnlyList<double> ToMillimeters(IList<double> values)
        {
            var result = new double[values.Count];
            for (var index = 0; index < values.Count; index++)
            {
                result[index] = values[index] * 1000.0;
            }

            return result;
        }

        private string ResolvePartTemplate(string templateOverride)
        {
            if (!string.IsNullOrWhiteSpace(templateOverride))
            {
                if (!File.Exists(templateOverride))
                {
                    throw new FileNotFoundException("The specified part template was not found.", templateOverride);
                }

                return templateOverride;
            }

            var configuredTemplate = _application.GetUserPreferenceStringValue(
                (int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
            if (!string.IsNullOrWhiteSpace(configuredTemplate) && File.Exists(configuredTemplate))
            {
                return configuredTemplate;
            }

            var commonTemplate = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData),
                "SOLIDWORKS",
                "SOLIDWORKS 2024",
                "templates",
                "gb_part.prtdot");
            if (File.Exists(commonTemplate))
            {
                return commonTemplate;
            }

            throw new FileNotFoundException(
                "No SolidWorks part template was configured. Pass --template with a .prtdot path.");
        }

        private static Feature CreateProfileSketch(ModelDoc2 model, PreparedBusbar prepared)
        {
            var tangent = (prepared.Points[1] - prepared.Points[0]).Normalized();
            var widthAxis = Vector3.Cross(prepared.StartWideFaceNormal, tangent).Normalized();
            var thicknessAxis = Vector3.Cross(tangent, widthAxis).Normalized();
            var halfWidth = prepared.WidthMeters / 2.0;
            var halfThickness = prepared.ThicknessMeters / 2.0;
            var center = prepared.Points[0];

            var corners = new[]
            {
                center - (widthAxis * halfWidth) - (thicknessAxis * halfThickness),
                center + (widthAxis * halfWidth) - (thicknessAxis * halfThickness),
                center + (widthAxis * halfWidth) + (thicknessAxis * halfThickness),
                center - (widthAxis * halfWidth) + (thicknessAxis * halfThickness)
            };

            var sketchManager = model.SketchManager;
            model.ClearSelection2(true);
            sketchManager.Insert3DSketch(true);
            try
            {
                sketchManager.AddToDB = true;
                sketchManager.DisplayWhenAdded = false;
                for (var index = 0; index < corners.Length; index++)
                {
                    var start = corners[index];
                    var end = corners[(index + 1) % corners.Length];
                    if (sketchManager.CreateLine(start.X, start.Y, start.Z, end.X, end.Y, end.Z) == null)
                    {
                        throw new InvalidOperationException("SolidWorks failed to create the rectangular profile.");
                    }
                }
            }
            finally
            {
                sketchManager.AddToDB = false;
                sketchManager.DisplayWhenAdded = true;
                if (sketchManager.ActiveSketch != null)
                {
                    sketchManager.Insert3DSketch(true);
                }
            }

            var feature = model.IFeatureByPositionReverse(0);
            if (feature == null)
            {
                throw new InvalidOperationException("SolidWorks did not return the profile sketch feature.");
            }

            feature.Name = "Busbar_Profile_30x5";
            return feature;
        }

        private static Feature CreatePathSketch(ModelDoc2 model, PreparedBusbar prepared)
        {
            var sketchManager = model.SketchManager;
            model.ClearSelection2(true);
            sketchManager.Insert3DSketch(true);
            try
            {
                sketchManager.AddToDB = true;
                sketchManager.DisplayWhenAdded = false;
                foreach (var primitive in prepared.Primitives)
                {
                    SketchSegment segment;
                    if (primitive.IsArc)
                    {
                        segment = sketchManager.Create3PointArc(
                            primitive.Start.X,
                            primitive.Start.Y,
                            primitive.Start.Z,
                            primitive.End.X,
                            primitive.End.Y,
                            primitive.End.Z,
                            primitive.PointOnArc.X,
                            primitive.PointOnArc.Y,
                            primitive.PointOnArc.Z);
                    }
                    else
                    {
                        segment = sketchManager.CreateLine(
                            primitive.Start.X,
                            primitive.Start.Y,
                            primitive.Start.Z,
                            primitive.End.X,
                            primitive.End.Y,
                            primitive.End.Z);
                    }

                    if (segment == null)
                    {
                        throw new InvalidOperationException("SolidWorks failed to create a path sketch segment.");
                    }
                }
            }
            finally
            {
                sketchManager.AddToDB = false;
                sketchManager.DisplayWhenAdded = true;
                if (sketchManager.ActiveSketch != null)
                {
                    sketchManager.Insert3DSketch(true);
                }
            }

            var feature = model.IFeatureByPositionReverse(0);
            if (feature == null)
            {
                throw new InvalidOperationException("SolidWorks did not return the path sketch feature.");
            }

            feature.Name = "Busbar_Centerline_Path";
            return feature;
        }

        private static Feature CreateSweep(ModelDoc2 model, Feature profileFeature, Feature pathFeature)
        {
            model.ClearSelection2(true);
            if (!profileFeature.Select2(false, 1))
            {
                throw new InvalidOperationException("SolidWorks could not select the profile sketch for the sweep.");
            }

            if (!pathFeature.Select2(true, 4))
            {
                throw new InvalidOperationException("SolidWorks could not select the path sketch for the sweep.");
            }

            var featureManager = model.FeatureManager;
            var sweep = featureManager.CreateDefinition((int)swFeatureNameID_e.swFmSweep) as SweepFeatureData;
            if (sweep == null)
            {
                throw new InvalidOperationException("SolidWorks failed to create sweep feature data.");
            }

            sweep.TangentPropagation = false;
            sweep.AlignWithEndFaces = false;
            sweep.TwistControlType = (short)swTwistControlType_e.swTwistControlFollowPath;
            sweep.MaintainTangency = false;
            sweep.AdvancedSmoothing = false;
            sweep.StartTangencyType = (short)swTangencyType_e.swTangencyNone;
            sweep.EndTangencyType = (short)swTangencyType_e.swTangencyNone;
            sweep.ThinFeature = false;
            sweep.SetWallThickness(true, 0.0);
            sweep.SetWallThickness(false, 0.0);
            sweep.ThinWallType = (short)swThinWallType_e.swThinWallOneDirection;
            sweep.PathAlignmentType = 0;
            sweep.Merge = true;
            sweep.FeatureScope = true;
            sweep.AutoSelect = true;
            sweep.SetTwistAngle(0.0);
            sweep.MergeSmoothFaces = true;
            sweep.CircularProfile = false;
            sweep.CircularProfileDiameter = 0.0;
            sweep.Direction = (int)swSweepDirection_e.swSweepDirection1;

            var feature = featureManager.CreateFeature(sweep);
            model.ClearSelection2(true);
            if (feature == null)
            {
                throw new InvalidOperationException(
                    "SolidWorks rejected the sweep. Check path continuity, corner radius, and profile clearance.");
            }

            return feature;
        }

        private void Activate(ModelDoc2 model)
        {
            var errors = 0;
            var activated = _application.ActivateDoc3(
                model.GetTitle(),
                false,
                (int)swRebuildOnActivation_e.swDontRebuildActiveDoc,
                ref errors) as ModelDoc2;
            if (activated == null || errors != 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks could not activate the generated part for export. Error code: "
                    + errors.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        private static void Save(ModelDoc2 model, string outputPath)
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
                    "SolidWorks failed to save " + outputPath + ". Error code: "
                    + errors.ToString(CultureInfo.InvariantCulture) + ", warning code: "
                    + warnings.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        private static int GetSolidBodyCount(ModelDoc2 model)
        {
            var part = model as PartDoc;
            if (part == null)
            {
                throw new InvalidOperationException("The generated document is not a SolidWorks part.");
            }

            var bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false) as Array;
            return bodies == null ? 0 : bodies.Length;
        }

        private static double GetSolidBodyVolume(ModelDoc2 model)
        {
            var part = model as PartDoc;
            var bodies = part == null
                ? null
                : part.GetBodies2((int)swBodyType_e.swSolidBody, false) as Array;
            var body = bodies == null || bodies.Length == 0
                ? null
                : bodies.GetValue(0) as Body2;
            var properties = body == null ? null : body.GetMassProperties(1.0) as double[];
            if (properties == null || properties.Length < 4 || properties[3] <= 0.0)
            {
                throw new InvalidOperationException("SolidWorks could not calculate the generated body's volume.");
            }

            return properties[3];
        }

        private static EndpointGeometryMeasurement ValidateEndpointGeometry(
            ModelDoc2 model,
            PreparedBusbar prepared)
        {
            var part = model as PartDoc;
            var bodies = part == null
                ? null
                : part.GetBodies2((int)swBodyType_e.swSolidBody, false) as Array;
            var body = bodies == null || bodies.Length != 1
                ? null
                : bodies.GetValue(0) as Body2;
            if (body == null)
            {
                throw new InvalidOperationException("SolidWorks did not provide the generated solid body for endpoint validation.");
            }

            var startTangent = (prepared.Points[1] - prepared.Points[0]).Normalized();
            var endTangent = (prepared.Points[prepared.Points.Count - 1]
                - prepared.Points[prepared.Points.Count - 2]).Normalized();
            var start = MeasureEndpointFace(body, prepared.Points[0], startTangent, "start");
            var end = MeasureEndpointFace(
                body,
                prepared.Points[prepared.Points.Count - 1],
                endTangent,
                "end");
            var maximumPositionError = Math.Max(start.PositionErrorMeters, end.PositionErrorMeters);
            var maximumDirectionError = Math.Max(start.DirectionErrorDegrees, end.DirectionErrorDegrees);
            if (maximumPositionError > 0.00001 || maximumDirectionError > 0.01)
            {
                throw new InvalidOperationException(
                    "SolidWorks endpoint geometry exceeds tolerance. Position error "
                    + (maximumPositionError * 1000.0).ToString("0.######", CultureInfo.InvariantCulture)
                    + " mm, direction error "
                    + maximumDirectionError.ToString("0.######", CultureInfo.InvariantCulture)
                    + " degrees.");
            }

            return new EndpointGeometryMeasurement(maximumPositionError, maximumDirectionError);
        }

        private static EndpointFaceMeasurement MeasureEndpointFace(
            Body2 body,
            Vector3 endpoint,
            Vector3 tangent,
            string endpointName)
        {
            var rawFaces = body.GetFaces() as Array;
            EndpointFaceMeasurement? best = null;
            var planeDiagnostics = new List<string>();
            if (rawFaces != null)
            {
                foreach (var value in rawFaces)
                {
                    var face = value as Face2;
                    var surface = face == null ? null : face.GetSurface() as Surface;
                    if (face == null || surface == null || !surface.IsPlane())
                    {
                        continue;
                    }

                    var plane = ToDoubleArray(surface.PlaneParams);
                    if (plane.Length < 6)
                    {
                        continue;
                    }

                    var faceNormal = ToDoubleArray(face.Normal);
                    var rawNormal = faceNormal.Length >= 3
                        ? new Vector3(faceNormal[0], faceNormal[1], faceNormal[2])
                        : new Vector3(plane[0], plane[1], plane[2]);
                    if (rawNormal.Length <= 1e-12)
                    {
                        planeDiagnostics.Add("zero-length planar face normal");
                        continue;
                    }

                    var normal = rawNormal.Normalized();
                    var alignment = Math.Abs(Vector3.Dot(normal, tangent));
                    planeDiagnostics.Add(
                        "raw=(" + string.Join(",", plane.Select(item => item.ToString("0.###", CultureInfo.InvariantCulture)))
                        + "), normal=(" + normal.X.ToString("0.###", CultureInfo.InvariantCulture)
                        + "," + normal.Y.ToString("0.###", CultureInfo.InvariantCulture)
                        + "," + normal.Z.ToString("0.###", CultureInfo.InvariantCulture)
                        + "), alignment=" + alignment.ToString("0.######", CultureInfo.InvariantCulture));
                    if (alignment < 0.99)
                    {
                        continue;
                    }

                    var closest = ToDoubleArray(face.GetClosestPointOn(endpoint.X, endpoint.Y, endpoint.Z));
                    if (closest.Length < 3)
                    {
                        continue;
                    }

                    var closestPoint = new Vector3(closest[0], closest[1], closest[2]);
                    var positionError = (closestPoint - endpoint).Length;
                    var directionError = Math.Acos(Math.Min(1.0, alignment)) * 180.0 / Math.PI;
                    var candidate = new EndpointFaceMeasurement(positionError, directionError);
                    if (!best.HasValue ||
                        candidate.PositionErrorMeters < best.Value.PositionErrorMeters)
                    {
                        best = candidate;
                    }
                }
            }

            if (!best.HasValue)
            {
                throw new InvalidOperationException(
                    "SolidWorks did not expose a planar " + endpointName
                    + " end face aligned with the route tangent. Planar faces: "
                    + string.Join("; ", planeDiagnostics) + ".");
            }

            return best.Value;
        }

        private static double[] ToDoubleArray(object value)
        {
            var values = value as Array;
            if (values == null)
            {
                return Array.Empty<double>();
            }

            var result = new double[values.Length];
            for (var index = 0; index < values.Length; index++)
            {
                result[index] = Convert.ToDouble(values.GetValue(index), CultureInfo.InvariantCulture);
            }

            return result;
        }

        private readonly struct EndpointGeometryMeasurement
        {
            public EndpointGeometryMeasurement(double maximumPositionErrorMeters, double maximumDirectionErrorDegrees)
            {
                MaximumPositionErrorMeters = maximumPositionErrorMeters;
                MaximumDirectionErrorDegrees = maximumDirectionErrorDegrees;
            }

            public double MaximumPositionErrorMeters { get; }
            public double MaximumDirectionErrorDegrees { get; }
        }

        private readonly struct EndpointFaceMeasurement
        {
            public EndpointFaceMeasurement(double positionErrorMeters, double directionErrorDegrees)
            {
                PositionErrorMeters = positionErrorMeters;
                DirectionErrorDegrees = directionErrorDegrees;
            }

            public double PositionErrorMeters { get; }
            public double DirectionErrorDegrees { get; }
        }

        private static string SanitizeFeatureName(string value)
        {
            foreach (var invalid in new[] { '@', '/', '\\', ':', '*', '?', '"', '<', '>', '|' })
            {
                value = value.Replace(invalid, '_');
            }

            return value;
        }
    }
}
