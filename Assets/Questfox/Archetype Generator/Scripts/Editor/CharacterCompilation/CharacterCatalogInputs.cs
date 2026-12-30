using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class CharacterCatalogInputs
    {
        private const string ThumbnailMember = "Thumbnail";
        private const string LocalGeneratedRoot = "Assets/QFS Local Generated/";

        private readonly Dictionary<string, string[]> _direct = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _definitionPaths = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _contentHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _unitKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly string _generatedRoot = CharacterCompilationSession.GeneratedRoot + "/";

        public string GlobalKey { get; private set; }
        public string LinkKey { get; private set; }
        public List<string> DependencyPaths { get; private set; }
        public IReadOnlyDictionary<string, string> UnitKeys => _unitKeys;

        public bool Matches(CharacterCatalogSO catalog)
        {
            if (catalog.GlobalKey != GlobalKey || catalog.LinkKey != LinkKey || catalog.Definitions.Count != _unitKeys.Count)
                return false;
            foreach (var definition in catalog.Definitions)
                if (string.IsNullOrEmpty(definition.SourceGuid) || !_unitKeys.TryGetValue(definition.SourceGuid, out string key) || key != definition.UnitKey)
                    return false;
            return true;
        }

        private void Build(IReadOnlyList<DefinitionBaseSO> definitions, IReadOnlyList<BodyDefinitionSO> bodies)
        {
            var global = new HashSet<string>(StringComparer.Ordinal);
            var link = new HashSet<string>(StringComparer.Ordinal);
            var units = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in ExistingPaths(PackagePaths.ApparelShaderGuid, PackagePaths.SkinShaderGuid, SkinDetailBinding.IncludeGuid, PackagePaths.ThumbnailShaderGuid))
                Expand(path, global);
            foreach (string path in ExistingPaths(PackagePaths.StockPaletteLibraryGuid))
                Expand(path, link);
            // The user's own palettes join the sampling pools as the stock ones do (RecipeSamplingCompiler.Palettes).
            if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(PackagePaths.OwnPaletteLibraryPath, AssetPathToGUIDOptions.OnlyExistingAssets)))
                Expand(PackagePaths.OwnPaletteLibraryPath, link);
            foreach (string path in AssetPaths("ArchetypeGeneratorRootSO"))
            {
                link.Add(path);
                foreach (string dependency in Direct(path))
                {
                    if (AssetDatabase.GetMainAssetTypeAtPath(dependency) == typeof(CharacterLodSourceSO)) Expand(dependency, global);
                    else if (!IsDefinition(dependency)) Expand(dependency, link);
                }
            }
            foreach (string type in new[] { "ColorPresetSO", "CharacterRecipeSO", "BlendShapeTranslationSO" })
                foreach (string path in AssetPaths(type))
                    Expand(path, link);
            link.RemoveWhere(IsDefinition);

            var white = DefinitionsManager.Instance.GetColorPresetWithColor(Color.white);
            var bodyKeys = new StringBuilder();
            foreach (var body in bodies.OrderBy(body => body.Id, StringComparer.Ordinal))
                bodyKeys.Append(body.Id).Append('=').Append(Unit(body, units)).Append('\n');
            foreach (var definition in definitions)
                Unit(definition, units);

            GlobalKey = Hash128.Compute(CharacterCatalogCompiler.ComputeSourceDependencyHash(Sorted(global)) + "|" + CompilerCodeKey.Catalog + "|"
                + (white != null ? AssetDatabase.GetAssetPath(white) : string.Empty) + "|" + bodyKeys).ToString();
            LinkKey = CharacterCatalogCompiler.ComputeSourceDependencyHash(Sorted(link));
            string scriptsRoot = PackagePaths.Root + "/Scripts/";
            var scripts = AssetDatabase.GetAllAssetPaths().Where(path => IsCompilerScript(path, scriptsRoot));
            DependencyPaths = Sorted(global.Concat(link).Concat(units).Concat(scripts));
        }

        private static bool IsCompilerScript(string path, string scriptsRoot)
        {
            bool script = path.StartsWith(scriptsRoot, StringComparison.Ordinal) && (path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".asmdef", StringComparison.Ordinal));
            string relative = script ? path.Substring(scriptsRoot.Length) : string.Empty;
            return script && (!relative.StartsWith("Editor/", StringComparison.Ordinal) || relative.StartsWith("Editor/CharacterCompilation/", StringComparison.Ordinal));
        }

        private string Unit(DefinitionBaseSO definition, HashSet<string> units)
        {
            string path = AssetDatabase.GetAssetPath(definition);
            var thumbnails = ThumbnailPaths(definition);
            var closure = new HashSet<string>(StringComparer.Ordinal);
            foreach (string dependency in Direct(path))
                if (!thumbnails.Contains(dependency)) Expand(dependency, closure);
            var builder = new StringBuilder(DefinitionContent(definition)).Append('\n');
            if (definition is HairDefinitionSO hair)
                builder.Append("top-level hair:").Append(DefinitionsManager.Instance.GetTopLevelHair(hair).Id).Append('\n');
            foreach (string dependency in closure.OrderBy(dependency => dependency, StringComparer.Ordinal))
                builder.Append(dependency).Append('|').Append(ContentHash(dependency)).Append('\n');
            units.Add(path);
            units.UnionWith(closure);
            string key = Hash128.Compute(builder.ToString()).ToString();
            _unitKeys[AssetDatabase.AssetPathToGUID(path)] = key;
            return key;
        }

        private void Expand(string root, HashSet<string> into)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                string path = pending.Pop();
                if (!into.Add(path)) continue;
                bool definition = IsDefinition(path);
                foreach (string dependency in Direct(path))
                    if (!definition || IsDefinition(dependency)) pending.Push(dependency);
            }
        }

        private string[] Direct(string path)
        {
            if (_direct.TryGetValue(path, out var dependencies)) return dependencies;
            dependencies = AssetDatabase.GetDependencies(path, false).Where(dependency => dependency != path && IsInput(dependency)).ToArray();
            _direct.Add(path, dependencies);
            return dependencies;
        }

        private bool IsInput(string path) =>
            !path.StartsWith(_generatedRoot, StringComparison.Ordinal) && !path.StartsWith(LocalGeneratedRoot, StringComparison.Ordinal)
            && !path.EndsWith(".cs", StringComparison.Ordinal) && !path.EndsWith(".asmdef", StringComparison.Ordinal);

        private bool IsDefinition(string path)
        {
            if (_definitionPaths.TryGetValue(path, out bool definition)) return definition;
            var type = AssetDatabase.GetMainAssetTypeAtPath(path);
            definition = type != null && typeof(DefinitionBaseSO).IsAssignableFrom(type);
            _definitionPaths.Add(path, definition);
            return definition;
        }

        private string ContentHash(string path)
        {
            if (_contentHashes.TryGetValue(path, out string hash)) return hash;
            hash = IsDefinition(path)
                ? Hash128.Compute(DefinitionContent(AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(path))).ToString()
                : AssetDatabase.AssetPathToGUID(path) + ":" + AssetDatabase.GetAssetDependencyHash(path);
            _contentHashes.Add(path, hash);
            return hash;
        }

        public static CharacterCatalogInputs Collect()
        {
            var definitions = new List<DefinitionBaseSO>();
            var bodies = new List<BodyDefinitionSO>();
            foreach (string guid in AssetDatabase.FindAssets("t:DefinitionBaseSO"))
            {
                var definition = AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (definition is BodyDefinitionSO body) bodies.Add(body);
                else if (definition != null) definitions.Add(definition);
            }
            return Collect(definitions, bodies);
        }

        public static CharacterCatalogInputs Collect(IReadOnlyList<DefinitionBaseSO> definitions, IReadOnlyList<BodyDefinitionSO> bodies)
        {
            var inputs = new CharacterCatalogInputs();
            inputs.Build(definitions, bodies);
            return inputs;
        }

        private static string DefinitionContent(DefinitionBaseSO definition) => WithoutMember(EditorJsonUtility.ToJson(definition), ThumbnailMember);

        private static string WithoutMember(string json, string member)
        {
            string token = "\"" + member + "\":";
            int start = json.IndexOf(token, StringComparison.Ordinal);
            if (start < 0) return json;
            int end = start + token.Length;
            int depth = 0;
            bool quoted = false;
            for (; end < json.Length; end++)
            {
                char character = json[end];
                if (quoted)
                {
                    if (character == '\\') end++;
                    else if (character == '"') quoted = false;
                    continue;
                }
                if (character == '"') quoted = true;
                else if (character == '{' || character == '[') depth++;
                else if (character == '}' || character == ']')
                {
                    if (depth == 0) break;
                    if (--depth == 0) { end++; break; }
                }
                else if (character == ',' && depth == 0) break;
            }
            return json.Substring(0, start) + json.Substring(end);
        }

        private static HashSet<string> ThumbnailPaths(DefinitionBaseSO definition)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            using var serialized = new SerializedObject(definition);
            var property = serialized.FindProperty(ThumbnailMember);
            if (property == null) return paths;
            var end = property.GetEndProperty();
            while (property.Next(true) && !SerializedProperty.EqualContents(property, end))
                if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue != null)
                    paths.Add(AssetDatabase.GetAssetPath(property.objectReferenceValue));
            return paths;
        }

        private static IEnumerable<string> ExistingPaths(params string[] guids) =>
            guids.Select(PackagePaths.PathOf).Where(path => !string.IsNullOrEmpty(path)
                && !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets)));

        private static IEnumerable<string> AssetPaths(string type) => AssetDatabase.FindAssets("t:" + type).Select(AssetDatabase.GUIDToAssetPath);

        private static List<string> Sorted(IEnumerable<string> paths) =>
            paths.Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToList();
    }
}
