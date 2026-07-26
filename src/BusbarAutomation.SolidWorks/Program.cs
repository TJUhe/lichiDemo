using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace BusbarAutomation.SolidWorks
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0 || IsHelp(args[0]))
                {
                    PrintUsage();
                    return args.Length == 0 ? 2 : 0;
                }

                var command = args[0].ToLowerInvariant();
                var options = CommandLineOptions.Parse(args, 1);

                switch (command)
                {
                    case "plan-demo":
                        options.EnsureOnly("scenario", "output", "overwrite");
                        break;
                    case "plan":
                        options.EnsureOnly("input", "output", "overwrite");
                        break;
                    case "validate":
                        options.EnsureOnly("input");
                        break;
                    case "probe":
                    case "documents":
                        options.EnsureOnly();
                        break;
                    case "close-documents-under":
                        options.EnsureOnly("directory", "discard-unsaved");
                        break;
                    case "create":
                        options.EnsureOnly("input", "output", "step", "preview", "template", "overwrite");
                        break;
                    case "create-demo-assembly":
                        options.EnsureOnly(
                            "output-dir",
                            "part-template",
                            "assembly-template",
                            "overwrite",
                            "discard-open-target-changes");
                        break;
                    case "capture-validation-images":
                        options.EnsureOnly("assembly", "output-dir", "overwrite");
                        break;
                    default:
                        throw new CommandLineException("Unknown command: " + args[0]);
                }

                if (command == "plan-demo")
                {
                    var outputPath = options.RequirePath("output");
                    var scenario = options.RequireValue("scenario");
                    var overwrite = options.HasFlag("overwrite");
                    EnsureExtension(outputPath, ".json", "--output");
                    EnsureWritableTarget(outputPath, overwrite);
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                    var plannedRequest = DemoRoutePlanner.Plan(scenario);
                    plannedRequest.Save(outputPath);
                    var prepared = OrthogonalPath.Prepare(plannedRequest);
                    Console.WriteLine("status=planned");
                    Console.WriteLine("scenario=" + scenario.ToLowerInvariant());
                    Console.WriteLine("request=" + outputPath);
                    PrintPreparedSummary(plannedRequest, prepared);
                    return 0;
                }

                if (command == "plan")
                {
                    var inputPath = options.RequirePath("input");
                    var outputPath = options.RequirePath("output");
                    var overwrite = options.HasFlag("overwrite");
                    EnsureExtension(inputPath, ".json", "--input");
                    EnsureExtension(outputPath, ".json", "--output");
                    EnsureWritableTarget(outputPath, overwrite);
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                    var planningFile = PlanningRequestFile.Load(inputPath);
                    var plannedRequest = DemoRoutePlanner.Plan(
                        planningFile.ToCoreRequest(),
                        planningFile.Name);
                    plannedRequest.Save(outputPath);
                    var prepared = OrthogonalPath.Prepare(plannedRequest);
                    Console.WriteLine("status=planned");
                    Console.WriteLine("planningInput=" + inputPath);
                    Console.WriteLine("request=" + outputPath);
                    PrintPreparedSummary(plannedRequest, prepared);
                    return 0;
                }

                if (command == "validate")
                {
                    var inputPath = options.RequirePath("input");
                    var request = BusbarRequest.Load(inputPath);
                    var prepared = OrthogonalPath.Prepare(request);
                    Console.WriteLine("status=valid");
                    Console.WriteLine("request=" + inputPath);
                    PrintPreparedSummary(request, prepared);
                    return 0;
                }

                using (var connection = SolidWorksConnection.ConnectToRunning())
                {
                    if (command == "probe")
                    {
                        PrintProbe(connection);
                        return 0;
                    }

                    if (command == "documents")
                    {
                        PrintOpenDocuments(connection.Application);
                        return 0;
                    }

                    if (command == "close-documents-under")
                    {
                        var directory = options.RequirePath("directory");
                        var discardUnsaved = options.HasFlag("discard-unsaved");
                        var closedCount = CloseDocumentsUnder(
                            connection.Application,
                            directory,
                            discardUnsaved);
                        Console.WriteLine("status=closed");
                        Console.WriteLine("directory=" + directory);
                        Console.WriteLine("closedDocumentCount=" + closedCount.ToString(CultureInfo.InvariantCulture));
                        return 0;
                    }

                    if (command == "create-demo-assembly")
                    {
                        var outputDirectory = options.RequirePath("output-dir");
                        var partTemplate = options.OptionalPath("part-template");
                        var assemblyTemplate = options.OptionalPath("assembly-template");
                        var overwriteDemo = options.HasFlag("overwrite");
                        var discardOpenTargetChanges = options.HasFlag("discard-open-target-changes");
                        if (discardOpenTargetChanges && !overwriteDemo)
                        {
                            throw new CommandLineException(
                                "--discard-open-target-changes requires --overwrite.");
                        }
                        var assemblyResult = new SolidWorksDemoAssemblyBuilder(connection).Build(
                            outputDirectory,
                            partTemplate,
                            assemblyTemplate,
                            overwriteDemo,
                            discardOpenTargetChanges);
                        Console.WriteLine("status=created");
                        Console.WriteLine("solidworksRevision=" + connection.Revision);
                        Console.WriteLine("solidworksProcessId=" + connection.ProcessId.ToString(CultureInfo.InvariantCulture));
                        Console.WriteLine("assembly=" + assemblyResult.AssemblyPath);
                        Console.WriteLine("preview=" + assemblyResult.PreviewPath);
                        Console.WriteLine("report=" + assemblyResult.ReportPath);
                        Console.WriteLine("busbarCount=" + assemblyResult.Busbars.Count.ToString(CultureInfo.InvariantCulture));
                        Console.WriteLine("componentCount=" + assemblyResult.ComponentCount.ToString(CultureInfo.InvariantCulture));
                        Console.WriteLine("finalInterferenceCount=" + assemblyResult.FinalInterferenceCount.ToString(CultureInfo.InvariantCulture));
                        return 0;
                    }

                    if (command == "capture-validation-images")
                    {
                        var assemblyPath = options.RequirePath("assembly");
                        var outputDirectory = options.RequirePath("output-dir");
                        var overwriteCapture = options.HasFlag("overwrite");
                        var captureResult = new SolidWorksValidationImageCapture(connection).Capture(
                            assemblyPath,
                            outputDirectory,
                            overwriteCapture);
                        Console.WriteLine("status=captured");
                        Console.WriteLine("solidworksRevision=" + connection.Revision);
                        Console.WriteLine("solidworksProcessId=" + connection.ProcessId.ToString(CultureInfo.InvariantCulture));
                        Console.WriteLine("assembly=" + captureResult.AssemblyPath);
                        Console.WriteLine("outputDirectory=" + captureResult.OutputDirectory);
                        Console.WriteLine("imageCount=" + captureResult.ImagePaths.Count.ToString(CultureInfo.InvariantCulture));
                        for (var index = 0; index < captureResult.ImagePaths.Count; index++)
                        {
                            Console.WriteLine(
                                "image[" + index.ToString(CultureInfo.InvariantCulture) + "]="
                                + captureResult.ImagePaths[index]);
                        }
                        return 0;
                    }

                    var inputPath = options.RequirePath("input");
                    var outputPath = options.RequirePath("output");
                    var stepPath = options.OptionalPath("step");
                    var previewPath = options.OptionalPath("preview");
                    var templatePath = options.OptionalPath("template");
                    var overwrite = options.HasFlag("overwrite");

                    EnsureExtension(outputPath, ".sldprt", "--output");
                    if (stepPath != null)
                    {
                        EnsureStepExtension(stepPath);
                    }
                    if (previewPath != null)
                    {
                        EnsureExtension(previewPath, ".bmp", "--preview");
                    }

                    EnsureWritableTarget(outputPath, overwrite);
                    if (stepPath != null)
                    {
                        EnsureWritableTarget(stepPath, overwrite);
                    }
                    if (previewPath != null)
                    {
                        EnsureWritableTarget(previewPath, overwrite);
                    }

                    var request = BusbarRequest.Load(inputPath);
                    var builder = new SolidWorksBusbarBuilder(connection.Application);
                    var result = builder.Build(request, outputPath, stepPath, previewPath, templatePath);

                    Console.WriteLine("status=created");
                    Console.WriteLine("solidworksRevision=" + connection.Revision);
                    Console.WriteLine("solidworksProcessId=" + connection.ProcessId.ToString(CultureInfo.InvariantCulture));
                    Console.WriteLine("part=" + result.PartPath);
                    if (result.StepPath != null)
                    {
                        Console.WriteLine("step=" + result.StepPath);
                    }
                    if (result.PreviewPath != null)
                    {
                        Console.WriteLine("preview=" + result.PreviewPath);
                    }
                    Console.WriteLine("solidBodyCount=" + result.SolidBodyCount.ToString(CultureInfo.InvariantCulture));
                    Console.WriteLine("pathPointCount=" + result.PathPointCount.ToString(CultureInfo.InvariantCulture));
                    Console.WriteLine("pathPrimitiveCount=" + result.PathPrimitiveCount.ToString(CultureInfo.InvariantCulture));
                    Console.WriteLine("widthMm=" + result.WidthMm.ToString("0.###", CultureInfo.InvariantCulture));
                    Console.WriteLine("thicknessMm=" + result.ThicknessMm.ToString("0.###", CultureInfo.InvariantCulture));
                    if (!string.IsNullOrWhiteSpace(request.RouteClassification))
                    {
                        Console.WriteLine("routeClassification=" + request.RouteClassification);
                    }
                    if (result.UniformCenterlineRadiusMm.HasValue)
                    {
                        Console.WriteLine("centerlineRadiusMm=" + result.UniformCenterlineRadiusMm.Value.ToString("0.###", CultureInfo.InvariantCulture));
                    }
                    Console.WriteLine("bendCenterlineRadiiMm=" + FormatRadii(result.BendCenterlineRadiiMm));
                    Console.WriteLine("startWideFaceNormal=" + FormatVector(result.StartWideFaceNormal));
                    Console.WriteLine("expectedVolumeMm3=" + result.ExpectedVolumeCubicMillimeters.ToString("0.###", CultureInfo.InvariantCulture));
                    Console.WriteLine("volumeMm3=" + result.VolumeCubicMillimeters.ToString("0.###", CultureInfo.InvariantCulture));
                    Console.WriteLine("volumeErrorPercent=" + result.VolumeErrorPercent.ToString("0.####", CultureInfo.InvariantCulture));
                    Console.WriteLine("maximumEndpointPositionErrorMm=" + result.MaximumEndpointPositionErrorMm.ToString("0.######", CultureInfo.InvariantCulture));
                    Console.WriteLine("maximumEndpointDirectionErrorDegrees=" + result.MaximumEndpointDirectionErrorDegrees.ToString("0.######", CultureInfo.InvariantCulture));
                    return 0;
                }
            }
            catch (CommandLineException exception)
            {
                Console.Error.WriteLine("error=" + exception.Message);
                Console.Error.WriteLine("Run with --help for usage.");
                return 2;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("error=" + exception.Message);
                Console.Error.WriteLine("exception=" + exception.GetType().FullName);
                Console.Error.WriteLine("stackTrace=" + exception.StackTrace);
                return 1;
            }
        }

        private static bool IsHelp(string value)
        {
            return string.Equals(value, "--help", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "-h", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "help", StringComparison.OrdinalIgnoreCase);
        }

        private static void PrintProbe(SolidWorksConnection connection)
        {
            var activeDocument = connection.Application.IActiveDoc2;
            Console.WriteLine("status=connected");
            Console.WriteLine("solidworksRevision=" + connection.Revision);
            Console.WriteLine("solidworksProcessId=" + connection.ProcessId.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("activeDocument=" + (activeDocument == null ? string.Empty : activeDocument.GetTitle()));
            Console.WriteLine("activeDocumentPath=" + (activeDocument == null ? string.Empty : activeDocument.GetPathName()));
            Console.WriteLine("activeDocumentNeedsSave=" + (activeDocument != null && activeDocument.GetSaveFlag() ? "true" : "false"));
        }

        private static void PrintOpenDocuments(SldWorks application)
        {
            var documents = Enumerate(application.GetDocuments()).OfType<ModelDoc2>().ToArray();
            Console.WriteLine("documentCount=" + documents.Length.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < documents.Length; index++)
            {
                var document = documents[index];
                var prefix = "document[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                Console.WriteLine(prefix + ".title=" + document.GetTitle());
                Console.WriteLine(prefix + ".path=" + document.GetPathName());
                Console.WriteLine(prefix + ".needsSave=" + document.GetSaveFlag().ToString().ToLowerInvariant());
            }
        }

        private static int CloseDocumentsUnder(
            SldWorks application,
            string directory,
            bool discardUnsaved)
        {
            var root = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var initialTargets = Enumerate(application.GetDocuments())
                .OfType<ModelDoc2>()
                .Where(document => IsWithinDirectory(root, document.GetPathName()))
                .ToArray();
            var dirtyTargets = initialTargets
                .Where(document => document.GetSaveFlag())
                .Select(document => document.GetPathName())
                .ToArray();
            if (dirtyTargets.Length > 0 && !discardUnsaved)
            {
                throw new CommandLineException(
                    "Refusing to close documents with unsaved changes: "
                    + string.Join("; ", dirtyTargets)
                    + ". Pass --discard-unsaved only when those changes may be discarded.");
            }

            var maximumAttempts = Math.Max(3, (initialTargets.Length * 3) + 3);
            for (var pass = 0; pass < maximumAttempts; pass++)
            {
                var target = Enumerate(application.GetDocuments())
                    .OfType<ModelDoc2>()
                    .Where(document => IsWithinDirectory(root, document.GetPathName()))
                    .OrderBy(document =>
                        string.Equals(Path.GetExtension(document.GetPathName()), ".sldasm", StringComparison.OrdinalIgnoreCase)
                            ? 0
                            : 1)
                    .FirstOrDefault();
                if (target == null)
                {
                    return initialTargets.Length;
                }

                application.CloseDoc(Path.GetFileName(target.GetPathName()));
            }

            throw new InvalidOperationException(
                "SolidWorks did not close every document under " + root
                + " after " + maximumAttempts.ToString(CultureInfo.InvariantCulture) + " attempts.");
        }

        private static bool IsWithinDirectory(string rootWithSeparator, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var candidate = Path.GetFullPath(path);
            return candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);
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

        private static void PrintPreparedSummary(BusbarRequest request, PreparedBusbar prepared)
        {
            Console.WriteLine("name=" + prepared.Name);
            if (!string.IsNullOrWhiteSpace(request.RouteClassification))
            {
                Console.WriteLine("routeClassification=" + request.RouteClassification);
            }
            Console.WriteLine("pathPointCount=" + prepared.Points.Count.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("bendCount=" + prepared.BendCenterlineRadiiMeters.Count.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("bendCenterlineRadiiMm=" + FormatRadiiMeters(prepared.BendCenterlineRadiiMeters));
            Console.WriteLine("startWideFaceNormal=" + FormatVector(prepared.StartWideFaceNormal));
            Console.WriteLine("centerlineLengthMm=" + (prepared.CenterlineLengthMeters * 1000.0).ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static string FormatVector(Vector3 value)
        {
            return value.X.ToString("0.###", CultureInfo.InvariantCulture) + ","
                + value.Y.ToString("0.###", CultureInfo.InvariantCulture) + ","
                + value.Z.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string FormatRadiiMeters(IReadOnlyList<double> radii)
        {
            var millimeters = new double[radii.Count];
            for (var index = 0; index < radii.Count; index++)
            {
                millimeters[index] = radii[index] * 1000.0;
            }

            return FormatRadii(millimeters);
        }

        private static string FormatRadii(IReadOnlyList<double> radii)
        {
            var values = new string[radii.Count];
            for (var index = 0; index < radii.Count; index++)
            {
                values[index] = radii[index].ToString("0.###", CultureInfo.InvariantCulture);
            }

            return string.Join(",", values);
        }

        private static void EnsureExtension(string path, string expectedExtension, string option)
        {
            if (!string.Equals(Path.GetExtension(path), expectedExtension, StringComparison.OrdinalIgnoreCase))
            {
                throw new CommandLineException(option + " must end with " + expectedExtension + ".");
            }
        }

        private static void EnsureStepExtension(string path)
        {
            var extension = Path.GetExtension(path);
            if (!string.Equals(extension, ".step", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".stp", StringComparison.OrdinalIgnoreCase))
            {
                throw new CommandLineException("--step must end with .step or .stp.");
            }
        }

        private static void EnsureWritableTarget(string path, bool overwrite)
        {
            if (File.Exists(path) && !overwrite)
            {
                throw new CommandLineException("Output already exists: " + path + ". Pass --overwrite to replace it.");
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("BusbarAutomation.SolidWorks");
            Console.WriteLine();
            Console.WriteLine("Connect to the running SolidWorks 2024 process:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe probe");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe documents");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe close-documents-under --directory path [--discard-unsaved]");
            Console.WriteLine();
            Console.WriteLine("Create a swept rectangular busbar:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe create --input path.json --output Busbar.SLDPRT [--step Busbar.step] [--preview Busbar.bmp] [--template part.prtdot] [--overwrite]");
            Console.WriteLine();
            Console.WriteLine("Create the complete five-route SolidWorks acceptance assembly:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe create-demo-assembly --output-dir demo [--part-template part.prtdot] [--assembly-template assembly.asmdot] [--overwrite] [--discard-open-target-changes]");
            Console.WriteLine();
            Console.WriteLine("Capture 20 isolated validation views from an existing demo assembly:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe capture-validation-images --assembly Busbar_Automation.SLDASM --output-dir validation-bmp [--overwrite]");
            Console.WriteLine();
            Console.WriteLine("Plan a reproducible Core demo without starting SolidWorks:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe plan-demo --scenario horizontal|vertical|mixed|obstacle|arbitrary --output path.json [--overwrite]");
            Console.WriteLine();
            Console.WriteLine("Plan arbitrary component ports, transforms, rules, and obstacles from JSON:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe plan --input planning-request.json --output path.json [--overwrite]");
            Console.WriteLine();
            Console.WriteLine("Validate and summarize an input JSON without starting SolidWorks:");
            Console.WriteLine("  BusbarAutomation.SolidWorks.exe validate --input path.json");
        }
    }

    internal sealed class CommandLineOptions
    {
        private readonly Dictionary<string, string> _values;
        private readonly HashSet<string> _flags;

        private CommandLineOptions(Dictionary<string, string> values, HashSet<string> flags)
        {
            _values = values;
            _flags = flags;
        }

        public static CommandLineOptions Parse(string[] args, int startIndex)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var index = startIndex; index < args.Length; index++)
            {
                var token = args[index];
                if (!token.StartsWith("--", StringComparison.Ordinal) || token.Length == 2)
                {
                    throw new CommandLineException("Expected an option, got: " + token);
                }

                var key = token.Substring(2);
                if (string.Equals(key, "overwrite", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "discard-open-target-changes", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "discard-unsaved", StringComparison.OrdinalIgnoreCase))
                {
                    flags.Add(key);
                    continue;
                }

                if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CommandLineException("Missing value for --" + key + ".");
                }

                if (values.ContainsKey(key))
                {
                    throw new CommandLineException("Option was specified more than once: --" + key + ".");
                }

                values.Add(key, args[++index]);
            }

            return new CommandLineOptions(values, flags);
        }

        public bool HasFlag(string key)
        {
            return _flags.Contains(key);
        }

        public void EnsureOnly(params string[] allowedKeys)
        {
            var allowed = new HashSet<string>(allowedKeys, StringComparer.OrdinalIgnoreCase);
            var unknown = _values.Keys
                .Concat(_flags)
                .FirstOrDefault(key => !allowed.Contains(key));
            if (unknown != null)
            {
                throw new CommandLineException("Unknown option for this command: --" + unknown + ".");
            }
        }

        public string RequirePath(string key)
        {
            string value;
            if (!_values.TryGetValue(key, out value) || string.IsNullOrWhiteSpace(value))
            {
                throw new CommandLineException("Missing required option --" + key + ".");
            }

            return Path.GetFullPath(value);
        }

        public string RequireValue(string key)
        {
            string value;
            if (!_values.TryGetValue(key, out value) || string.IsNullOrWhiteSpace(value))
            {
                throw new CommandLineException("Missing required option --" + key + ".");
            }

            return value.Trim();
        }

        public string OptionalPath(string key)
        {
            string value;
            return _values.TryGetValue(key, out value) ? Path.GetFullPath(value) : null;
        }
    }

    internal sealed class CommandLineException : Exception
    {
        public CommandLineException(string message)
            : base(message)
        {
        }
    }
}
