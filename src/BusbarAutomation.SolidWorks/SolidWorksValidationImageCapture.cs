using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace BusbarAutomation.SolidWorks
{
    internal sealed class SolidWorksValidationImageCapture
    {
        private const int ImageWidth = 1800;
        private const int ImageHeight = 1200;

        private static readonly ScenarioDefinition[] Scenarios =
        {
            new ScenarioDefinition("horizontal", "Busbar_01_Horizontal", false),
            new ScenarioDefinition("vertical", "Busbar_02_Vertical", false),
            new ScenarioDefinition("mixed", "Busbar_03_Mixed", false),
            new ScenarioDefinition("obstacle", "Busbar_04_Obstacle_Detour", true),
            new ScenarioDefinition("arbitrary", "Busbar_05_Arbitrary_Frame", false)
        };

        private static readonly ViewDefinition[] Views =
        {
            new ViewDefinition("isometric", "*Isometric", swStandardViews_e.swIsometricView),
            new ViewDefinition("front", "*Front", swStandardViews_e.swFrontView),
            new ViewDefinition("top", "*Top", swStandardViews_e.swTopView),
            new ViewDefinition("right", "*Right", swStandardViews_e.swRightView)
        };

        private readonly SolidWorksConnection _connection;

        public SolidWorksValidationImageCapture(SolidWorksConnection connection)
        {
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        }

        public ValidationImageCaptureResult Capture(
            string assemblyPath,
            string outputDirectory,
            bool overwrite)
        {
            assemblyPath = Path.GetFullPath(assemblyPath);
            outputDirectory = Path.GetFullPath(outputDirectory);
            ValidateAssemblyPath(assemblyPath);

            var outputPaths = CreateOutputPaths(outputDirectory);
            EnsureWritableTargets(outputPaths, overwrite);
            Directory.CreateDirectory(outputDirectory);

            var application = _connection.Application;
            var model = FindOpenDocument(application, assemblyPath);
            if (model != null && model.GetSaveFlag())
            {
                throw new InvalidOperationException(
                    "The target assembly has unsaved changes. Save it or close it without saving before capturing validation images: "
                    + assemblyPath + ".");
            }

            if (model == null)
            {
                var openErrors = 0;
                var openWarnings = 0;
                model = application.OpenDoc6(
                    assemblyPath,
                    (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    string.Empty,
                    ref openErrors,
                    ref openWarnings);
                if (model == null || openErrors != 0)
                {
                    throw new InvalidOperationException(
                        "SolidWorks could not open the validation assembly. Error "
                        + openErrors.ToString(CultureInfo.InvariantCulture) + ", warning "
                        + openWarnings.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }

            var assembly = model as AssemblyDoc;
            if (assembly == null)
            {
                throw new InvalidOperationException("The --assembly path is not a SolidWorks assembly document.");
            }

            Activate(application, model);
            if (model.GetSaveFlag())
            {
                throw new InvalidOperationException(
                    "The target assembly became modified while it was being opened. Capture was stopped to protect unsaved work.");
            }

            assembly.ResolveAllLightWeightComponents(false);
            var components = GetTopLevelComponents(model, assembly);
            if (components.Length == 0)
            {
                throw new InvalidOperationException("The validation assembly contains no top-level components.");
            }

            PrintActualComponents(components);
            var originalVisibility = components.ToDictionary(
                ComponentKey,
                component => component.Visible,
                StringComparer.OrdinalIgnoreCase);
            var scenarioComponents = ResolveScenarioComponents(components);
            var createdPaths = new List<string>(outputPaths.Count);
            var isolateActive = false;

            try
            {
                var imageIndex = 0;
                foreach (var scenario in Scenarios)
                {
                    var selectedComponents = scenarioComponents[scenario.Key];
                    EnterIsolate(model, assembly, selectedComponents, scenario.Key);
                    isolateActive = true;
                    try
                    {
                        model.ClearSelection2(true);
                        model.GraphicsRedraw2();
                        foreach (var view in Views)
                        {
                            var outputPath = outputPaths[imageIndex++];
                            if (overwrite && File.Exists(outputPath))
                            {
                                File.Delete(outputPath);
                            }

                            model.ClearSelection2(true);
                            model.ShowNamedView2(view.SolidWorksName, (int)view.StandardView);
                            model.ViewZoomtofit2();
                            model.GraphicsRedraw2();
                            if (!model.SaveBMP(outputPath, ImageWidth, ImageHeight))
                            {
                                throw new InvalidOperationException(
                                    "SolidWorks failed to save the " + scenario.Key + " " + view.Key
                                    + " validation view: " + outputPath + ".");
                            }

                            var image = new FileInfo(outputPath);
                            if (!image.Exists || image.Length == 0)
                            {
                                throw new InvalidOperationException(
                                    "SolidWorks reported success but produced an empty validation image: "
                                    + outputPath + ".");
                            }

                            createdPaths.Add(outputPath);
                            Console.WriteLine(
                                "captured=" + image.Name + ";bytes="
                                + image.Length.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                    finally
                    {
                        ExitIsolate(model, assembly, scenario.Key);
                        isolateActive = false;
                    }
                }

                if (createdPaths.Count != 20 || createdPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 20)
                {
                    throw new InvalidOperationException(
                        "Validation capture must produce exactly 20 distinct BMP files; produced "
                        + createdPaths.Count.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }
            finally
            {
                if (isolateActive)
                {
                    TryExitIsolate(model, assembly);
                }

                try
                {
                    RestoreVisibility(model, components, originalVisibility);
                }
                finally
                {
                    LeaveCompleteAssemblyIsometric(model);
                }
            }

            if (model.GetSaveFlag())
            {
                throw new InvalidOperationException(
                    "SolidWorks marked the assembly as modified during capture. The original component visibility was restored, "
                    + "but the document was not saved or overwritten.");
            }

            return new ValidationImageCaptureResult(
                assemblyPath,
                outputDirectory,
                createdPaths);
        }

        private static IReadOnlyList<string> CreateOutputPaths(string outputDirectory)
        {
            var paths = new List<string>(20);
            foreach (var scenario in Scenarios)
            {
                foreach (var view in Views)
                {
                    var viewSuffix = char.ToUpperInvariant(view.Key[0]) + view.Key.Substring(1);
                    paths.Add(Path.Combine(
                        outputDirectory,
                        scenario.BusbarFileStem + "_" + viewSuffix + ".bmp"));
                }
            }

            return paths;
        }

        private static void EnsureWritableTargets(IReadOnlyList<string> paths, bool overwrite)
        {
            var existing = paths.Where(File.Exists).ToArray();
            if (existing.Length > 0 && !overwrite)
            {
                throw new InvalidOperationException(
                    "Validation image already exists: " + existing[0] + ". Pass --overwrite to replace it.");
            }
        }

        private static void ValidateAssemblyPath(string assemblyPath)
        {
            if (!string.Equals(Path.GetExtension(assemblyPath), ".sldasm", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("--assembly must end with .SLDASM.");
            }

            if (!File.Exists(assemblyPath))
            {
                throw new FileNotFoundException("SolidWorks assembly was not found.", assemblyPath);
            }
        }

        private static ModelDoc2 FindOpenDocument(SldWorks application, string targetPath)
        {
            return Enumerate(application.GetDocuments())
                .OfType<ModelDoc2>()
                .FirstOrDefault(document => PathsEqual(document.GetPathName(), targetPath));
        }

        private static Component2[] GetTopLevelComponents(ModelDoc2 model, AssemblyDoc assembly)
        {
            var configuration = model.ConfigurationManager.ActiveConfiguration as Configuration;
            var root = configuration == null ? null : configuration.GetRootComponent3(true);
            var ordered = root == null
                ? Array.Empty<Component2>()
                : Enumerate(root.GetChildren()).OfType<Component2>().ToArray();
            if (ordered.Length > 0)
            {
                return ordered;
            }

            return Enumerate(assembly.GetComponents(true)).OfType<Component2>().ToArray();
        }

        private static void PrintActualComponents(IReadOnlyList<Component2> components)
        {
            Console.WriteLine("actualComponentCount=" + components.Count.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < components.Count; index++)
            {
                var component = components[index];
                Console.WriteLine(
                    "component[" + index.ToString(CultureInfo.InvariantCulture) + "].name2=" + component.Name2);
                Console.WriteLine(
                    "component[" + index.ToString(CultureInfo.InvariantCulture) + "].path=" + component.GetPathName());
                Console.WriteLine(
                    "component[" + index.ToString(CultureInfo.InvariantCulture) + "].visible="
                    + component.Visible.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static Dictionary<string, IReadOnlyList<Component2>> ResolveScenarioComponents(
            IReadOnlyList<Component2> components)
        {
            var busbars = new Dictionary<string, Component2>(StringComparer.OrdinalIgnoreCase);
            foreach (var scenario in Scenarios)
            {
                var matches = components
                    .Where(component => string.Equals(
                        Path.GetFileNameWithoutExtension(component.GetPathName()),
                        scenario.BusbarFileStem,
                        StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (matches.Length != 1)
                {
                    throw new InvalidOperationException(
                        "Expected exactly one component referencing " + scenario.BusbarFileStem
                        + ".SLDPRT, found " + matches.Length.ToString(CultureInfo.InvariantCulture) + ".");
                }

                busbars.Add(scenario.Key, matches[0]);
            }

            var terminals = components
                .Where(component => string.Equals(
                    Path.GetFileNameWithoutExtension(component.GetPathName()),
                    "Terminal_Component",
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (terminals.Length != 10)
            {
                throw new InvalidOperationException(
                    "Expected 10 terminal component instances, found "
                    + terminals.Length.ToString(CultureInfo.InvariantCulture) + ".");
            }

            var terminalGroups = GroupTerminalsByStableName(terminals);
            if (terminalGroups == null)
            {
                terminalGroups = GroupTerminalsByInsertionOrder(components, busbars, terminals);
            }
            if (terminalGroups == null)
            {
                terminalGroups = GroupTerminalsByTransform(busbars, terminals);
            }

            var obstacleMatches = components
                .Where(component => string.Equals(
                    Path.GetFileNameWithoutExtension(component.GetPathName()),
                    "Blocking_Component",
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (obstacleMatches.Length != 1)
            {
                throw new InvalidOperationException(
                    "Expected exactly one blocking component, found "
                    + obstacleMatches.Length.ToString(CultureInfo.InvariantCulture) + ".");
            }

            var result = new Dictionary<string, IReadOnlyList<Component2>>(StringComparer.OrdinalIgnoreCase);
            foreach (var scenario in Scenarios)
            {
                var selected = new List<Component2>
                {
                    busbars[scenario.Key]
                };
                selected.AddRange(terminalGroups[scenario.Key]);
                if (scenario.IncludeObstacle)
                {
                    selected.Add(obstacleMatches[0]);
                }

                result.Add(scenario.Key, selected);
                Console.WriteLine(
                    "scenario=" + scenario.Key + ";components="
                    + string.Join(",", selected.Select(component => component.Name2)));
            }

            return result;
        }

        private static Dictionary<string, Component2[]> GroupTerminalsByStableName(
            IReadOnlyList<Component2> terminals)
        {
            var result = new Dictionary<string, Component2[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var scenario in Scenarios)
            {
                var matches = terminals
                    .Where(component => component.Name2.StartsWith(
                        scenario.BusbarFileStem + "_",
                        StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (matches.Length != 2)
                {
                    return null;
                }

                result.Add(scenario.Key, matches);
            }

            Console.WriteLine("terminalGrouping=component-name");
            return result;
        }

        private static Dictionary<string, Component2[]> GroupTerminalsByInsertionOrder(
            IReadOnlyList<Component2> orderedComponents,
            IReadOnlyDictionary<string, Component2> busbars,
            IReadOnlyList<Component2> terminals)
        {
            var result = new Dictionary<string, Component2[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var scenario in Scenarios)
            {
                var busbarIndex = IndexOfComponent(orderedComponents, busbars[scenario.Key]);
                if (busbarIndex < 0)
                {
                    return null;
                }

                var matches = orderedComponents
                    .Skip(busbarIndex + 1)
                    .TakeWhile(component => !IsBusbarComponent(component))
                    .Where(component => terminals.Any(terminal => SameComponent(component, terminal)))
                    .Take(2)
                    .ToArray();
                if (matches.Length != 2)
                {
                    return null;
                }

                result.Add(scenario.Key, matches);
            }

            if (result.Values.SelectMany(value => value).Select(ComponentKey)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != terminals.Count)
            {
                return null;
            }

            Console.WriteLine("terminalGrouping=assembly-insertion-order");
            return result;
        }

        private static Dictionary<string, Component2[]> GroupTerminalsByTransform(
            IReadOnlyDictionary<string, Component2> busbars,
            IReadOnlyList<Component2> terminals)
        {
            var assignments = Scenarios.ToDictionary(
                scenario => scenario.Key,
                _ => new List<Component2>(),
                StringComparer.OrdinalIgnoreCase);

            foreach (var terminal in terminals)
            {
                var terminalCenter = BoxCenter(GetBox(terminal));
                var nearest = Scenarios
                    .Select(scenario => new
                    {
                        scenario.Key,
                        Distance = SquaredDistanceToBox(terminalCenter, GetBox(busbars[scenario.Key]))
                    })
                    .OrderBy(candidate => candidate.Distance)
                    .ThenBy(candidate => candidate.Key, StringComparer.Ordinal)
                    .First();
                assignments[nearest.Key].Add(terminal);
            }

            if (assignments.Any(pair => pair.Value.Count != 2))
            {
                throw new InvalidOperationException(
                    "Terminal names and insertion order were not stable, and transform-based grouping did not resolve two terminals per busbar.");
            }

            Console.WriteLine("terminalGrouping=component-transform");
            return assignments.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase);
        }

        private static void EnterIsolate(
            ModelDoc2 model,
            AssemblyDoc assembly,
            IReadOnlyList<Component2> components,
            string scenario)
        {
            model.ClearSelection2(true);
            for (var index = 0; index < components.Count; index++)
            {
                if (!components[index].Select4(index > 0, null, false))
                {
                    model.ClearSelection2(true);
                    throw new InvalidOperationException(
                        "SolidWorks could not select " + components[index].Name2
                        + " for the " + scenario + " validation view.");
                }
            }

            assembly.SetIsolateVisibility((int)swIsolateVisibility_e.swIsolateVisibility_HIDDEN);
            if (!assembly.Isolate())
            {
                model.ClearSelection2(true);
                throw new InvalidOperationException(
                    "SolidWorks could not isolate the " + scenario + " validation components.");
            }
        }

        private static void ExitIsolate(ModelDoc2 model, AssemblyDoc assembly, string scenario)
        {
            model.ClearSelection2(true);
            if (!assembly.ExitIsolate())
            {
                throw new InvalidOperationException(
                    "SolidWorks could not exit isolate mode after the " + scenario + " validation views.");
            }

            model.ClearSelection2(true);
            model.GraphicsRedraw2();
        }

        private static void TryExitIsolate(ModelDoc2 model, AssemblyDoc assembly)
        {
            try
            {
                model.ClearSelection2(true);
                assembly.ExitIsolate();
                model.ClearSelection2(true);
                model.GraphicsRedraw2();
            }
            catch
            {
                // The caller still attempts explicit visibility restoration and a full isometric view.
            }
        }

        private static void RestoreVisibility(
            ModelDoc2 model,
            IReadOnlyList<Component2> components,
            IReadOnlyDictionary<string, int> originalVisibility)
        {
            model.ClearSelection2(true);
            foreach (var component in components)
            {
                var key = ComponentKey(component);
                var expected = originalVisibility[key];
                if (component.Visible != expected)
                {
                    component.Visible = expected;
                }
            }

            var mismatches = components
                .Where(component => component.Visible != originalVisibility[ComponentKey(component)])
                .Select(component => component.Name2)
                .ToArray();
            if (mismatches.Length > 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks did not restore the original visibility of: "
                    + string.Join(", ", mismatches) + ".");
            }
        }

        private static void LeaveCompleteAssemblyIsometric(ModelDoc2 model)
        {
            model.ClearSelection2(true);
            model.ShowNamedView2("*Isometric", (int)swStandardViews_e.swIsometricView);
            model.ViewZoomtofit2();
            model.GraphicsRedraw2();
        }

        private static void Activate(SldWorks application, ModelDoc2 model)
        {
            var errors = 0;
            var activated = application.ActivateDoc3(
                model.GetTitle(),
                false,
                (int)swRebuildOnActivation_e.swDontRebuildActiveDoc,
                ref errors) as ModelDoc2;
            if (activated == null || errors != 0 || !PathsEqual(activated.GetPathName(), model.GetPathName()))
            {
                throw new InvalidOperationException(
                    "SolidWorks could not activate the validation assembly. Error "
                    + errors.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        private static int IndexOfComponent(IReadOnlyList<Component2> components, Component2 target)
        {
            for (var index = 0; index < components.Count; index++)
            {
                if (SameComponent(components[index], target))
                {
                    return index;
                }
            }

            return -1;
        }

        private static bool IsBusbarComponent(Component2 component)
        {
            var fileStem = Path.GetFileNameWithoutExtension(component.GetPathName());
            return Scenarios.Any(scenario => string.Equals(
                fileStem,
                scenario.BusbarFileStem,
                StringComparison.OrdinalIgnoreCase));
        }

        private static bool SameComponent(Component2 first, Component2 second)
        {
            return string.Equals(ComponentKey(first), ComponentKey(second), StringComparison.OrdinalIgnoreCase);
        }

        private static string ComponentKey(Component2 component)
        {
            return component.Name2 + "|" + Path.GetFullPath(component.GetPathName());
        }

        private static Box3 GetBox(Component2 component)
        {
            var values = ToDoubleArray(component.GetBox(false, false));
            if (values.Length < 6 || values.Take(6).Any(value => double.IsNaN(value) || double.IsInfinity(value)))
            {
                throw new InvalidOperationException("SolidWorks returned an invalid bounding box for " + component.Name2 + ".");
            }

            return new Box3(values[0], values[1], values[2], values[3], values[4], values[5]);
        }

        private static Point3 BoxCenter(Box3 box)
        {
            return new Point3(
                0.5 * (box.MinimumX + box.MaximumX),
                0.5 * (box.MinimumY + box.MaximumY),
                0.5 * (box.MinimumZ + box.MaximumZ));
        }

        private static double SquaredDistanceToBox(Point3 point, Box3 box)
        {
            var dx = DistanceToInterval(point.X, box.MinimumX, box.MaximumX);
            var dy = DistanceToInterval(point.Y, box.MinimumY, box.MaximumY);
            var dz = DistanceToInterval(point.Z, box.MinimumZ, box.MaximumZ);
            return (dx * dx) + (dy * dy) + (dz * dz);
        }

        private static double DistanceToInterval(double value, double minimum, double maximum)
        {
            if (value < minimum)
            {
                return minimum - value;
            }

            return value > maximum ? value - maximum : 0.0;
        }

        private static double[] ToDoubleArray(object value)
        {
            return Enumerate(value)
                .Select(item => Convert.ToDouble(item, CultureInfo.InvariantCulture))
                .ToArray();
        }

        private static IEnumerable<object> Enumerate(object value)
        {
            if (value is IEnumerable sequence)
            {
                foreach (var item in sequence)
                {
                    if (item != null)
                    {
                        yield return item;
                    }
                }
            }
        }

        private static bool PathsEqual(string first, string second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
            {
                return false;
            }

            return string.Equals(
                Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }

        private sealed class ScenarioDefinition
        {
            public ScenarioDefinition(string key, string busbarFileStem, bool includeObstacle)
            {
                Key = key;
                BusbarFileStem = busbarFileStem;
                IncludeObstacle = includeObstacle;
            }

            public string Key { get; }
            public string BusbarFileStem { get; }
            public bool IncludeObstacle { get; }
        }

        private sealed class ViewDefinition
        {
            public ViewDefinition(string key, string solidWorksName, swStandardViews_e standardView)
            {
                Key = key;
                SolidWorksName = solidWorksName;
                StandardView = standardView;
            }

            public string Key { get; }
            public string SolidWorksName { get; }
            public swStandardViews_e StandardView { get; }
        }

        private sealed class Box3
        {
            public Box3(
                double minimumX,
                double minimumY,
                double minimumZ,
                double maximumX,
                double maximumY,
                double maximumZ)
            {
                MinimumX = minimumX;
                MinimumY = minimumY;
                MinimumZ = minimumZ;
                MaximumX = maximumX;
                MaximumY = maximumY;
                MaximumZ = maximumZ;
            }

            public double MinimumX { get; }
            public double MinimumY { get; }
            public double MinimumZ { get; }
            public double MaximumX { get; }
            public double MaximumY { get; }
            public double MaximumZ { get; }
        }

        private sealed class Point3
        {
            public Point3(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }

            public double X { get; }
            public double Y { get; }
            public double Z { get; }
        }
    }

    internal sealed class ValidationImageCaptureResult
    {
        public ValidationImageCaptureResult(
            string assemblyPath,
            string outputDirectory,
            IReadOnlyList<string> imagePaths)
        {
            AssemblyPath = assemblyPath;
            OutputDirectory = outputDirectory;
            ImagePaths = imagePaths;
        }

        public string AssemblyPath { get; }
        public string OutputDirectory { get; }
        public IReadOnlyList<string> ImagePaths { get; }
    }
}
