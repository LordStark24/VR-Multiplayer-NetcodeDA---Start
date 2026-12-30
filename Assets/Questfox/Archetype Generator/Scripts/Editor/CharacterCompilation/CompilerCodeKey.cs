using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using Assembly = System.Reflection.Assembly;

namespace QFS.CharacterCompilation
{
    internal sealed partial class CompilerCodeKey
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly string[] UnityMessages = { "Awake", "OnEnable", "OnDisable", "OnDestroy", "OnValidate", "Reset" };
        private static readonly Dictionary<string, string> Keys = new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly HashSet<Assembly> _scanned;
        private readonly Type[] _scannedTypes;
        private readonly HashSet<Type> _types = new HashSet<Type>();
        private readonly HashSet<Type> _instantiated = new HashSet<Type>();
        private readonly Dictionary<MethodBase, string> _bodies = new Dictionary<MethodBase, string>();
        private readonly Stack<MethodBase> _pending = new Stack<MethodBase>();
        private readonly Dictionary<MethodBase, MethodBase> _reachedFrom = new Dictionary<MethodBase, MethodBase>();
        private MethodBase _walking;

        internal readonly string Key;

        private CompilerCodeKey(IEnumerable<Type> seeds, IEnumerable<Assembly> scanned)
        {
            _scanned = new HashSet<Assembly>(scanned);
            _scannedTypes = _scanned.SelectMany(assembly => assembly.GetTypes()).ToArray();
            foreach (var type in seeds.SelectMany(WithNested))
            {
                Reach(type);
                foreach (var member in Members(type)) Add(member);
            }
            while (_pending.Count > 0) Walk(_pending.Pop());

            var text = new StringBuilder();
            foreach (string shape in _types.Select(Shape).OrderBy(shape => shape, StringComparer.Ordinal)) text.Append(shape).Append('\n');
            foreach (string body in _bodies.Values.OrderBy(body => body, StringComparer.Ordinal)) text.Append(body).Append('\n');
            Key = Hash128.Compute(text.ToString()).ToString();
        }

        internal static string Catalog => For("catalog", CatalogSeeds);

        internal IEnumerable<MethodBase> Methods => _bodies.Keys;

        internal IEnumerable<Type> Types => _types;

        internal IEnumerable<string> PathTo(MethodBase method)
        {
            var path = new List<string>();
            for (var step = method; step != null && path.Count < 64; _reachedFrom.TryGetValue(step, out step))
                path.Add(Name(step.DeclaringType) + "." + step.Name);
            path.Reverse();
            return path;
        }

        internal static string For(string name, Func<IEnumerable<Type>> seeds)
        {
            if (Keys.TryGetValue(name, out string key)) return key;
            key = Analyse(seeds()).Key;
            Keys.Add(name, key);
            return key;
        }

        internal static CompilerCodeKey Analyse(IEnumerable<Type> seeds) => new CompilerCodeKey(seeds, ScannedAssemblies());

        internal static CompilerCodeKey Analyse(IEnumerable<Type> seeds, IEnumerable<Assembly> scanned) => new CompilerCodeKey(seeds, scanned);

        internal static IEnumerable<Type> CatalogSeeds()
        {
            var importers = ScannedAssemblies().SelectMany(assembly => assembly.GetTypes()).Where(IsImporter);
            return importers.Prepend(typeof(CharacterCatalogCompiler)).Distinct();

            static bool IsImporter(Type type) => typeof(AssetPostprocessor).IsAssignableFrom(type) || typeof(UnityEditor.AssetImporters.ScriptedImporter).IsAssignableFrom(type);
        }

        private void Walk(MethodBase method)
        {
            _walking = method;
            var text = new StringBuilder(Describe(method)).Append('|').Append(method.Attributes).Append('|').Append(method.MethodImplementationFlags);
            AppendAttributes(text, method.GetCustomAttributesData());
            var body = method.GetMethodBody();
            if (body != null)
            {
                foreach (var local in body.LocalVariables)
                {
                    text.Append(" local:").Append(Name(local.LocalType));
                    Instantiate(local.LocalType);
                }
                foreach (var clause in body.ExceptionHandlingClauses) AppendClause(text, clause);
                Instructions(method, body.GetILAsByteArray(), text);
            }
            _bodies[method] = text.ToString();
        }

        private void Follow(MemberInfo member, OpCode code)
        {
            switch (member)
            {
                case MethodBase method:
                    Reach(method.DeclaringType);
                    foreach (var argument in GenericArguments(method)) Instantiate(argument);
                    if (code == OpCodes.Newobj) Instantiate(method.DeclaringType);
                    Add(method);
                    break;
                case FieldInfo field:
                    Reach(field.DeclaringType);
                    break;
                case Type type:
                    Instantiate(type);
                    break;
            }
        }

        private void Add(MethodBase method)
        {
            if (method == null || !IsScanned(method.DeclaringType)) return;
            var definition = method.Module.ResolveMethod(method.MetadataToken);
            if (_bodies.ContainsKey(definition)) return;
            _bodies[definition] = null;
            if (_walking != null) _reachedFrom[definition] = _walking;
            _pending.Push(definition);
        }

        private void Reach(Type type)
        {
            var definition = Definition(type);
            if (definition == null || !IsScanned(definition) || !_types.Add(definition)) return;
            Add(definition.TypeInitializer);
            Reach(definition.BaseType);
            Reach(definition.DeclaringType);
            foreach (var field in definition.GetFields(Declared))
            {
                Reach(field.FieldType);
                if (IsSerialized(field) && !typeof(UnityEngine.Object).IsAssignableFrom(Definition(field.FieldType) ?? typeof(object))) Instantiate(field.FieldType);
            }
        }

        private void Instantiate(Type type)
        {
            if (type == null) return;
            if (type.HasElementType)
            {
                Instantiate(type.GetElementType());
                return;
            }
            if (type.IsGenericType && !type.IsGenericTypeDefinition)
                foreach (var argument in type.GetGenericArguments()) Instantiate(argument);
            var definition = Definition(type);
            if (definition == null || !IsScanned(definition) || !_instantiated.Add(definition)) return;
            Reach(definition);
            foreach (var constructor in definition.GetConstructors(Declared)) Add(constructor);
            for (var inherited = definition; IsScanned(inherited); inherited = Definition(inherited.BaseType))
                foreach (var method in inherited.GetMethods(Declared))
                    if (method.IsVirtual || IsUnityMessage(definition, method)) Add(method);
            foreach (var subclass in Subclasses(definition)) Instantiate(subclass);
        }

        private IEnumerable<Type> Subclasses(Type type) =>
            _scannedTypes.Where(candidate => candidate != type && !candidate.IsInterface && type.IsAssignableFrom(candidate));

        private bool IsScanned(Type type) => type != null && _scanned.Contains(type.Assembly);

        private static bool IsUnityMessage(Type type, MethodInfo method) =>
            typeof(UnityEngine.Object).IsAssignableFrom(type) && Array.IndexOf(UnityMessages, method.Name) >= 0 && method.GetParameters().Length == 0;

        private static bool IsSerialized(FieldInfo field) =>
            !field.IsStatic && !field.IsNotSerialized
            && (field.IsPublic || field.IsDefined(typeof(SerializeField), false) || field.IsDefined(typeof(SerializeReference), false));

        private static Type Definition(Type type)
        {
            while (type != null && type.HasElementType) type = type.GetElementType();
            if (type == null || type.IsGenericParameter) return null;
            return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        }

        private static IEnumerable<Type> GenericArguments(MethodBase method)
        {
            var arguments = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
            var declaring = method.DeclaringType;
            return declaring != null && declaring.IsGenericType ? arguments.Concat(declaring.GetGenericArguments()) : arguments;
        }

        private static IEnumerable<MethodBase> Members(Type type) =>
            type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

        private static IEnumerable<Type> WithNested(Type type) => new[] { type }.Concat(type.GetNestedTypes(Declared).SelectMany(WithNested));

        private static HashSet<Assembly> ScannedAssemblies()
        {
            string scripts = PackagePaths.Root + "/Scripts/";
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.Editor))
                if (assembly.sourceFiles.Any(file => file.StartsWith(scripts, StringComparison.Ordinal))) names.Add(assembly.name);
            return new HashSet<Assembly>(AppDomain.CurrentDomain.GetAssemblies().Where(assembly => names.Contains(assembly.GetName().Name)));
        }
    }
}
