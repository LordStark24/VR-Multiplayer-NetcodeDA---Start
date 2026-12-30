using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    internal enum FaceCaptureValidationScope { Designed, Full }
    internal enum FaceCaptureValidationStatus { Pass, Fail, Unsupported, Incomplete }

    [Serializable]
    internal sealed class FaceCaptureValidationRow
    {
        public string Body;
        public string Face;
        public int Level;
        public string Criterion;
        public string ShapeSet;
        public float Value;
        public float Threshold;
        public string Unit;
        public float Severity;
        public FaceCaptureValidationStatus Status;
        public bool Passed => Status == FaceCaptureValidationStatus.Pass;
        public string Note;
    }

    [Serializable]
    internal sealed class FaceCaptureValidationReport
    {
        public string Generated;
        public string Scope;
        public string CatalogHash;
        public int MetricVersion;
        public bool Complete;
        public bool CoverageComplete;
        public bool StockCoverage;
        public string IncompleteReason;
        public List<FaceCaptureValidationRow> Rows = new List<FaceCaptureValidationRow>();

        public int Failures => Rows.Count(row => row.Status == FaceCaptureValidationStatus.Fail);
        public int Unsupported => Rows.Count(row => row.Status == FaceCaptureValidationStatus.Unsupported);
        public bool Successful => Complete && CoverageComplete && Rows.Count > 0 && Rows.All(row => row.Passed && float.IsFinite(row.Value) && row.Value <= row.Threshold);
    }

    internal static class FaceCaptureValidator
    {
        internal const string ReportFolder = "Library/QFSFaceCapture";
        internal const int SeededFaces = 32;
        internal const int MetricVersion = 2;
        internal static readonly string[] StockRecipes = { "Data/Default Recipes/Default Female.json", "Data/Default Recipes/Default Male.json" };

        private const string PointerPath = ReportFolder + "/current.txt";

        internal static string MarkdownPath => Resolve("validation.md");
        internal static string JsonPath => Resolve("validation.json");

        private static string Resolve(string fileName)
        {
            if (File.Exists(PointerPath))
            {
                string run = File.ReadAllText(PointerPath).Trim();
                string path = ReportFolder + "/runs/" + run + "/" + fileName;
                if (run.Length > 0 && File.Exists(path)) return path;
            }
            return ReportFolder + "/" + fileName;
        }

        internal static FaceCaptureValidationReport Validate(CharacterAssembly assembly, FaceCaptureValidationScope scope, Func<string, float, bool> progress = null)
        {
            var report = NewReport(scope);
            report.Complete = ValidateInto(report, assembly, scope, progress);
            if (report.Complete) report.CoverageComplete = report.Rows.Count > 0 && report.Rows.All(row => row.Status != FaceCaptureValidationStatus.Incomplete);
            return report;
        }

        internal static FaceCaptureValidationReport ValidateStock(FaceCaptureValidationScope scope, Func<string, float, bool> progress = null)
        {
            var report = NewReport(scope);
            foreach (string relative in StockRecipes)
            {
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(PackagePaths.DefaultRoot + "/" + relative);
                if (asset == null) throw new FileNotFoundException("Stock recipe missing: " + relative);
                var root = new GameObject("QFS Face Capture Validation") { hideFlags = HideFlags.DontSave };
                var recipe = RecipeSerializer.FromJson(asset.text);
                try
                {
                    var spawner = root.AddComponent<CharacterSpawner>();
                    spawner.PhysicsMode = CharacterPhysicsMode.Disabled;
                    if (spawner.SpawnCharacter(recipe) == null) throw new InvalidOperationException("Could not spawn " + relative);
                    spawner.Assembly.CompleteLodLevels();
                    if (!ValidateInto(report, spawner.Assembly, scope, progress)) return report;
                    spawner.DeleteCharacter();
                }
                finally
                {
                    Object.DestroyImmediate(root);
                    Object.DestroyImmediate(recipe);
                }
            }
            report.Complete = true;
            report.StockCoverage = true;
            report.CoverageComplete = report.Rows.Count > 0 && report.Rows.All(row => row.Status != FaceCaptureValidationStatus.Incomplete);
            return report;
        }

        internal static string Write(FaceCaptureValidationReport report)
        {
            string run = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff");
            string folder = ReportFolder + "/runs/" + run;
            Directory.CreateDirectory(folder);
            File.WriteAllText(folder + "/validation.json", JsonUtility.ToJson(report, true));
            File.WriteAllText(folder + "/validation.md", Markdown(report));
            Directory.CreateDirectory(ReportFolder);
            string pending = PointerPath + ".pending";
            File.WriteAllText(pending, run);
            if (File.Exists(PointerPath)) File.Delete(PointerPath);
            File.Move(pending, PointerPath);
            return MarkdownPath;
        }

        internal static void AssertReleaseReady(CharacterCatalogSO catalog)
        {
            if (!File.Exists(JsonPath))
                throw new InvalidOperationException("No face capture validation run has been recorded. Run Validate Stock Faces (All Variations) before release.");
            var report = JsonUtility.FromJson<FaceCaptureValidationReport>(File.ReadAllText(JsonPath));
            AssertReleaseReady(report, catalog);
        }

        internal static void AssertReleaseReady(FaceCaptureValidationReport report, CharacterCatalogSO catalog)
        {
            if (report == null || !string.Equals(report.Scope, FaceCaptureValidationScope.Full.ToString(), StringComparison.Ordinal))
                throw new InvalidOperationException("Release needs a full-variation face capture validation report. Current: " + (report != null ? report.Scope : "missing") + ".");
            if (report.MetricVersion != MetricVersion)
                throw new InvalidOperationException("The face capture validation report was measured with metric version " + report.MetricVersion + "; the current metrics are version "
                    + MetricVersion + ". Re-run Validate Stock Faces (All Variations) before release.");
            if (!report.StockCoverage) throw new InvalidOperationException("Release needs validation of every stock body, not a single character.");
            if (!report.Successful)
                throw new InvalidOperationException("Face capture validation is not release-ready: complete=" + report.Complete + ", coverage=" + report.CoverageComplete
                    + ", failures=" + report.Failures + ", unsupported=" + report.Unsupported + ". Report: " + Path.GetFullPath(JsonPath));
            if (string.IsNullOrEmpty(catalog.CatalogHash) || !string.Equals(report.CatalogHash, catalog.CatalogHash, StringComparison.Ordinal))
                throw new InvalidOperationException("The face capture validation report is stale for catalog " + catalog.CatalogHash + ". Re-run it before release.");
            var measured = report.Rows.ToLookup(row => (row.Body, row.Face, row.Level));
            var outputs = FaceCaptureContentValidation.RequiredOutputs().ToArray();
            int jawOutputs = outputs.Count(output => FaceCaptureShapes.RegionOf(output) == FaceRegion.JawMouth);
            if (catalog.Bodies.Count < StockRecipes.Length || catalog.LodLayout.Levels.Count == 0)
                throw new InvalidOperationException("Missing stock bodies or render levels in the current catalog.");
            foreach (var body in catalog.Bodies)
            {
                var head = catalog.Parts.FirstOrDefault(part => part.FaceRole == (int)FaceRole.Head && part.CaptureBodies.Contains(body.DefinitionId));
                if (head == null) throw new InvalidOperationException("Missing stock capture head for " + body.DefinitionId);
                var designs = head.StableChannels.Select(channel => channel.Name).Where(name => name.StartsWith(MorphSemantics.FacePrefix, StringComparison.Ordinal)).Distinct();
                foreach (var face in Faces(designs.Select(name => (name, 0f)).ToList(), FaceCaptureValidationScope.Full))
                    for (int level = 0; level < catalog.LodLayout.Levels.Count; level++)
                    {
                        var rows = measured[(body.DefinitionId, face.name, level)].ToList();
                        int before = rows.Count;
                        Coverage(rows, body.DefinitionId, face.name, level, outputs.Length, jawOutputs);
                        if (rows.Count != before) throw new InvalidOperationException($"Missing stock measurements for {body.DefinitionId}, {face.name}, LOD {level}: {rows[before].Criterion}");
                        var interior = rows.Where(row => row.Criterion == "Q5 mouth interior").Select(row => row.ShapeSet).ToHashSet();
                        var clearance = rows.Where(row => row.Criterion == "Q6 item clearance").Select(row => row.ShapeSet).ToHashSet();
                        foreach (int output in outputs)
                        {
                            string name = FaceCaptureShapes.NameOf(output);
                            if (level == 0 && !clearance.Contains(name + " 1") || FaceCaptureShapes.RegionOf(output) == FaceRegion.JawMouth
                                && (!interior.Contains(name + " 1") || !interior.Contains(name + " 1.5")))
                                throw new InvalidOperationException($"Missing stock measurements for {body.DefinitionId}, {face.name}, LOD {level}: {name}");
                        }
                    }
            }
        }

        private static string Markdown(FaceCaptureValidationReport report)
        {
            var markdown = new StringBuilder();
            markdown.AppendLine("# Face capture validation");
            markdown.AppendLine();
            markdown.AppendLine("Generated " + report.Generated + ", scope " + report.Scope + ", metric version " + report.MetricVersion + ", complete=" + report.Complete
                + ", failures=" + report.Failures + ", unsupported=" + report.Unsupported + ", " + report.IncompleteReason);
            markdown.AppendLine();
            markdown.AppendLine("| Criterion | Rows | Failing | Worst severity |");
            markdown.AppendLine("|---|---|---|---|");
            foreach (var group in report.Rows.GroupBy(row => row.Criterion).OrderBy(group => group.Key, StringComparer.Ordinal))
                markdown.AppendLine("| " + group.Key + " | " + group.Count() + " | " + group.Count(row => !row.Passed) + " | " + group.Max(row => row.Severity).ToString("0.###") + " |");
            Table(markdown, "## Failing", report.Rows.Where(row => !row.Passed).OrderByDescending(row => row.Severity));
            Table(markdown, "## Closest passes", report.Rows.Where(row => row.Passed && string.IsNullOrEmpty(row.Note)).OrderByDescending(row => row.Severity).Take(50));
            Table(markdown, "## Not measurable", report.Rows.Where(row => !string.IsNullOrEmpty(row.Note)));
            return markdown.ToString();
        }

        private static FaceCaptureValidationReport NewReport(FaceCaptureValidationScope scope)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Face capture validation runs in edit mode.");
            var catalog = CharacterContent.LoadCatalog();
            return new FaceCaptureValidationReport
            {
                Generated = DateTime.UtcNow.ToString("u"),
                Scope = scope.ToString(),
                CatalogHash = catalog != null ? catalog.CatalogHash : string.Empty,
                MetricVersion = MetricVersion
            };
        }

        private static bool ValidateInto(FaceCaptureValidationReport report, CharacterAssembly assembly, FaceCaptureValidationScope scope, Func<string, float, bool> progress)
        {
            var catalog = CharacterContent.LoadCatalog();
            var previous = assembly.FaceCapture;
            string body = assembly.Current.BodyDefinitionId;
            var original = FaceValues(assembly, catalog);
            var capture = assembly.AttachedCapture;
            bool addedCapture = false;
            try
            {
                if (assembly.Owner != null)
                {
                    if (capture == null)
                    {
                        capture = assembly.Owner.gameObject.AddComponent<CharacterFaceCapture>();
                        addedCapture = true;
                    }
                    capture.Attach(assembly.Owner);
                }
                if (previous == null) assembly.SetFaceCapture(new FaceCaptureBuild(null, Array.Empty<string>()), immediate: true);
                var faces = Faces(original, scope);
                for (int i = 0; i < faces.Count; i++)
                {
                    if (progress != null && !progress(body + ": " + faces[i].name, (float)i / faces.Count))
                    {
                        report.IncompleteReason = "Cancelled before " + body + ": " + faces[i].name;
                        return false;
                    }
                    if (i > 0) assembly.ApplyStableMorphs(faces[i].values);
                    Measure(report, assembly, catalog, body, faces[i].name);
                }
                return true;
            }
            finally
            {
                if (addedCapture && capture != null) Object.DestroyImmediate(capture);
                try { assembly.ApplyStableMorphs(original); }
                finally { assembly.SetFaceCapture(previous, immediate: true); }
            }
        }

        private static void Measure(FaceCaptureValidationReport report, CharacterAssembly assembly, CharacterCatalogSO catalog, string body, string faceName)
        {
            var renderer = assembly.Rig.Root.Find("Face")?.GetComponent<SkinnedMeshRenderer>();
            if (renderer == null) throw new InvalidOperationException("The captured character has no Face renderer.");
            var group = assembly.RenderSet.Groups.First(item => item.Renderer == renderer);
            int facePartIndex = assembly.Current.Parts.Select(part => part.PartIndex).First(index => catalog.Parts[index].FaceRole == (int)FaceRole.Head);
            var rows = new List<FaceCaptureValidationRow>();
            using (var detail = new FaceCaptureLevelFace(assembly, catalog, group, 0, facePartIndex))
            using (var full = new FaceCaptureMeasure(assembly, detail, body, faceName))
            {
                var levelRows = new List<FaceCaptureValidationRow>();
                levelRows.AddRange(full.EyeCover(true));
                levelRows.AddRange(full.IrisVisibility());
                levelRows.AddRange(full.LidOvershoot());
                levelRows.AddRange(full.LipContact());
                levelRows.AddRange(full.MouthInterior(new[] { 100f, 150f }));
                levelRows.AddRange(full.ItemClearance());
                Coverage(levelRows, body, faceName, 0, full.OutputCount, full.JawMouthOutputCount);
                rows.AddRange(levelRows);
                for (int level = 1; level < catalog.LodLayout.Levels.Count; level++)
                {
                    using var lod = new FaceCaptureLevelFace(assembly, catalog, group, level, facePartIndex);
                    using var reduced = new FaceCaptureMeasure(assembly, lod, body, faceName);
                    var lodRows = new List<FaceCaptureValidationRow>();
                    lodRows.AddRange(reduced.EyeCover(true));
                    lodRows.AddRange(reduced.LipContact(full));
                    lodRows.AddRange(reduced.MouthInterior(new[] { 100f, 150f }));
                    lodRows.Add(reduced.LevelMatch(full));
                    Coverage(lodRows, body, faceName, level, reduced.OutputCount, reduced.JawMouthOutputCount);
                    rows.AddRange(lodRows);
                }
            }
            report.Rows.AddRange(rows);
        }

        private static void Coverage(List<FaceCaptureValidationRow> rows, string body, string faceName, int level, int outputs, int jawOutputs)
        {
            if (level == 0)
            {
                Coverage(rows, body, faceName, level, "Q1 eye cover", 10);
                Coverage(rows, body, faceName, level, "Q2 iris visibility", 8);
                Coverage(rows, body, faceName, level, "Q3 lid overshoot", 34);
                Coverage(rows, body, faceName, level, "Q4 lip opening", 3);
                Coverage(rows, body, faceName, level, "Q4 lip crossing", 1);
                Coverage(rows, body, faceName, level, "Q5 mouth interior", jawOutputs * 2);
                Coverage(rows, body, faceName, level, "Q6 item clearance", outputs);
                return;
            }
            Coverage(rows, body, faceName, level, "Q1 eye cover", 10);
            Coverage(rows, body, faceName, level, "Q4 lip opening", 3);
            Coverage(rows, body, faceName, level, "Q4 lip crossing", 1);
            Coverage(rows, body, faceName, level, "Q5 mouth interior", jawOutputs * 2);
            Coverage(rows, body, faceName, level, "Q7 level match", 1);
        }

        private static void Coverage(List<FaceCaptureValidationRow> rows, string body, string faceName, int level, string criterion, int required)
        {
            int present = rows.Count(row => row.Criterion == criterion);
            if (present >= required) return;
            rows.Add(new FaceCaptureValidationRow
            {
                Body = body,
                Face = faceName,
                Level = level,
                Criterion = criterion,
                ShapeSet = string.Empty,
                Unit = string.Empty,
                Status = FaceCaptureValidationStatus.Incomplete,
                Note = "coverage: " + present + " of " + required + " required measurements"
            });
        }

        private static List<(string name, float value)> FaceValues(CharacterAssembly assembly, CharacterCatalogSO catalog)
        {
            var head = assembly.Current.Parts.FirstOrDefault(part => catalog.Parts[part.PartIndex].FaceRole == (int)FaceRole.Head);
            if (head == null) throw new InvalidOperationException("This character's body has no face capture head.");
            return catalog.Parts[head.PartIndex].StableChannels
                .Select(channel => channel.Name)
                .Where(name => name.StartsWith(MorphSemantics.FacePrefix, StringComparison.Ordinal))
                .Distinct()
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => (name, assembly.Current.MorphValue(catalog.FindMorphIndex(name))))
                .ToList();
        }

        private static List<(string name, List<(string name, float value)> values)> Faces(List<(string name, float value)> designed, FaceCaptureValidationScope scope)
        {
            var faces = new List<(string, List<(string, float)>)> { ("designed", designed) };
            if (scope == FaceCaptureValidationScope.Designed) return faces;
            faces.Add(("neutral", designed.Select(item => (item.name, 0f)).ToList()));
            foreach (var (shape, _) in designed)
                faces.Add((shape + " 100", designed.Select(item => (item.name, item.name == shape ? 100f : 0f)).ToList()));
            for (int seed = 1; seed <= SeededFaces; seed++)
            {
                var random = new System.Random(seed);
                faces.Add(("seed " + seed, designed.Select(item => (item.name, random.NextDouble() < 0.3 ? (float)(random.NextDouble() * 100.0) : 0f)).ToList()));
            }
            return faces;
        }

        private static void Table(StringBuilder markdown, string title, IEnumerable<FaceCaptureValidationRow> rows)
        {
            markdown.AppendLine();
            markdown.AppendLine(title);
            markdown.AppendLine();
            markdown.AppendLine("| Severity | Body | Face | LOD | Criterion | Shapes | Value | Threshold | Note |");
            markdown.AppendLine("|---|---|---|---|---|---|---|---|---|");
            int count = 0;
            foreach (var row in rows)
            {
                markdown.AppendLine("| " + row.Severity.ToString("0.###") + " | " + row.Body + " | " + row.Face + " | " + row.Level + " | " + row.Criterion + " | " + row.ShapeSet
                    + " | " + row.Value.ToString("0.###") + " " + row.Unit + " | " + row.Threshold.ToString("0.###") + " | " + row.Note + " |");
                count++;
            }
            if (count == 0) markdown.AppendLine("| none | | | | | | | | |");
        }
    }

    internal static class FaceCaptureValidationMenu
    {
        private const string Root = "Tools/Archetype Generator/Face Capture/";

        [MenuItem(Root + "Validate Stock Faces")]
        private static void Designed() => RunStock(FaceCaptureValidationScope.Designed);

        [MenuItem(Root + "Validate Stock Faces (All Variations)")]
        private static void Full() => RunStock(FaceCaptureValidationScope.Full);

        [MenuItem(Root + "Validate Stock Faces", true)]
        [MenuItem(Root + "Validate Stock Faces (All Variations)", true)]
        private static bool CanRun() => !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static void RunStock(FaceCaptureValidationScope scope) => Run(() => FaceCaptureValidator.ValidateStock(scope, Progress));

        internal static void RunCharacter(CharacterSpawner spawner, FaceCaptureValidationScope scope) => Run(() => FaceCaptureValidator.Validate(spawner.Assembly, scope, Progress));

        internal static bool Progress(string label, float progress) => !EditorUtility.DisplayCancelableProgressBar("Face capture validation", label, progress);

        private static void Run(Func<FaceCaptureValidationReport> validate)
        {
            try
            {
                var report = validate();
                string path = FaceCaptureValidator.Write(report);
                Debug.Log("Face capture validation: " + report.Failures + " failing rows. Report: " + Path.GetFullPath(path));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
