using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using System.Text;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace QFS
{
    internal sealed class MagicaInputSignature
    {
        public readonly string Canonical;
        public readonly Hash128 Hash;

        private MagicaInputSignature(string canonical)
        {
            Canonical = canonical;
            Hash = Hash128.Compute(canonical);
        }

        public static MagicaInputSignature Build(
            Mesh sourceMesh,
            IReadOnlyList<float> lockedShapeValues,
            string parametersJson,
            Vector3 rootLocalScale,
            Matrix4x4 initRendererLocalToWorld)
        {
            var builder = new StringBuilder();
            builder.Append("mesh:");
            if (sourceMesh != null)
            {
                foreach (var vertex in sourceMesh.vertices) { Float(builder, vertex.x); Float(builder, vertex.y); Float(builder, vertex.z); }
                foreach (var bindpose in sourceMesh.bindposes) for (int i = 0; i < 16; i++) Float(builder, bindpose[i]);
                for (int submesh = 0; submesh < sourceMesh.subMeshCount; submesh++)
                    foreach (int index in sourceMesh.GetIndices(submesh)) builder.Append(index).Append(',');
                using var counts = sourceMesh.GetBonesPerVertex();
                using var weights = sourceMesh.GetAllBoneWeights();
                foreach (byte count in counts) builder.Append(count).Append(',');
                foreach (var weight in weights) { builder.Append(weight.boneIndex).Append(':'); Float(builder, weight.weight); }
            }
            builder.Append(":v").Append(sourceMesh != null ? sourceMesh.vertexCount : 0);
            builder.Append(":t").Append(sourceMesh != null ? (int)sourceMesh.indexFormat : 0);
            builder.Append('|');

            string[] lockedNames = { "BC_Fatness", "BC_Waist_Wide", "BC_Hips_Wide", "BC_Butt_Big" };
            for (int i = 0; i < lockedNames.Length && i < lockedShapeValues.Count; i++)
            { builder.Append(lockedNames[i]).Append('='); Float(builder, lockedShapeValues[i]); }
            builder.Append('|');

            builder.Append("json:").Append(parametersJson).Append('|').Append(Application.unityVersion).Append('|').Append(PlayerPlatform())
                .Append('|').Append(typeof(MagicaCloth2.MagicaCloth).Assembly.GetName().Version);
            builder.Append("|scale:"); Float(builder, rootLocalScale.x); Float(builder, rootLocalScale.y); Float(builder, rootLocalScale.z);
            builder.Append("|init:"); for (int i = 0; i < 16; i++) Float(builder, initRendererLocalToWorld[i]);
            return new MagicaInputSignature(builder.ToString());
        }

        public override string ToString() => Hash.ToString();

        [ThreadStatic] private static StringBuilder ReusedBuilder;

        public static MagicaInputSignature Build(CharacterPhysicsRequest request, PhysicsDefinition definition)
        {
            var catalog = CharacterContent.LoadCatalog();
            request.ResolveLegacySources(catalog, definition);
            var chunks = StaticText(definition);
            int capacity = 256 + chunks.Prefix.Length + chunks.Tail.Length;
            var builder = ReusedBuilder ?? (ReusedBuilder = new StringBuilder(capacity));
            builder.Clear();
            if (builder.Capacity < capacity) builder.Capacity = capacity;
            builder.Append(catalog.Bodies[request.BodyIndex].DefinitionId).Append('|').Append(chunks.Prefix);
            foreach (var source in request.SourcesFor(definition))
            {
                builder.Append('|').Append(catalog.Parts[source.PartIndex].PartGuid).Append(':').Append(source.LevelKey).Append(':').Append(source.GeometrySignature);
                var renderer = source.Renderer;
                if (renderer == null) throw new InvalidOperationException("Physics descriptor " + definition.DefinitionId + " requires renderer part " + source.PartIndex + "/" + source.LevelKey + " absent from body " + request.BodyIndex);
                var matrix = RelativeMatrix(PlacementSpace(request, renderer), renderer.transform);
                for (int i = 0; i < 16; i++) Float(builder, matrix[i]);
            }
            builder.Append("|rootScale:");
            var rootScale = HierarchyScale(request.ActorRoot);
            Float(builder, rootScale.x); Float(builder, rootScale.y); Float(builder, rootScale.z);
            builder.Append("|cloth|").Append(chunks.Tail);
            builder.Append('|').Append(request.RigRestSignatureProvider != null ? request.RigRestSignatureProvider(definition) : request.RigRestSignature);
            string canonical = builder.ToString();
            var signature = new MagicaInputSignature(canonical);
            return signature;
        }

        private static Transform PlacementSpace(CharacterPhysicsRequest request, Renderer renderer)
        {
            var shell = request.RigAnimator != null ? request.RigAnimator.transform : null;
            return shell != null && renderer.transform.IsChildOf(shell) ? shell : request.ActorRoot;
        }

        private static Matrix4x4 RelativeMatrix(Transform space, Transform target)
        {
            if (!target.IsChildOf(space)) return space.worldToLocalMatrix * target.localToWorldMatrix;
            var matrix = Matrix4x4.identity;
            for (var node = target; node != space; node = node.parent)
                matrix = Matrix4x4.TRS(node.localPosition, node.localRotation, node.localScale) * matrix;
            return matrix;
        }

        private static Vector3 HierarchyScale(Transform root)
        {
            var scale = Vector3.one;
            for (var node = root; node != null; node = node.parent) scale = Vector3.Scale(scale, node.localScale);
            return scale;
        }

        private sealed class DefinitionChunks
        {
            public readonly string Prefix;
            public readonly string Tail;
            public readonly object[] Stamp;
            public DefinitionChunks(string prefix, string tail, object[] stamp) { Prefix = prefix; Tail = tail; Stamp = stamp; }
        }

        private static readonly ConditionalWeakTable<PhysicsDefinition, DefinitionChunks> DefinitionStaticText = new ConditionalWeakTable<PhysicsDefinition, DefinitionChunks>();
        private static readonly ConcurrentDictionary<PhysicsDefinition, Task> WarmTasks = new ConcurrentDictionary<PhysicsDefinition, Task>();
        private static string _environmentIdentity;

        private static string EnvironmentIdentity()
            => _environmentIdentity ?? (_environmentIdentity = Application.unityVersion + '|' + PlayerPlatform() + '|' + typeof(MagicaCloth2.MagicaCloth).Assembly.GetName().Version);

        internal static void WarmStaticText(PhysicsDefinition definition)
        {
            if (DefinitionStaticText.TryGetValue(definition, out _)) return;
            var environment = EnvironmentIdentity();
#if UNITY_WEBGL && !UNITY_EDITOR
            // WebGL cannot run the thread-pool task that StaticText would otherwise wait for.
            DefinitionStaticText.GetValue(definition, candidate => BuildStaticText(candidate, environment));
#else
            WarmTasks.TryAdd(definition, Task.Run(() => DefinitionStaticText.GetValue(definition, candidate => BuildStaticText(candidate, environment))));
#endif
        }

        private static DefinitionChunks StaticText(PhysicsDefinition definition)
        {
            var stamp = StampOf(definition);
            if (DefinitionStaticText.TryGetValue(definition, out var chunks) && ChunksMatch(chunks, stamp)) return chunks;
            if (WarmTasks.TryRemove(definition, out var task)) { try { task.GetAwaiter().GetResult(); } catch (Exception) { } }
            var rebuilt = BuildStaticText(definition, EnvironmentIdentity());
            DefinitionStaticText.Remove(definition);
            DefinitionStaticText.Add(definition, rebuilt);
            return rebuilt;
        }

        private static object[] StampOf(PhysicsDefinition d) => new object[]
        {
            d.SourcePrefabGuid, d.ClothPath, d.ParametersJson, d.ClothLocalPosition, d.ClothLocalRotation, d.ClothLocalScale,
            d.SelectionPositions, d.SelectionAttributes, d.SelectionMaxConnectionDistance, d.SelectionUserEdit,
            d.RootBoneNames, d.CustomSkinningBoneNames, d.RealignBoneName, d.RealignToBone, d.RealignLocalPosition, d.RealignLocalRotation, d.RealignLocalScale
        };

        private static bool ChunksMatch(DefinitionChunks chunks, object[] stamp)
        {
            if (chunks.Stamp.Length != stamp.Length) return false;
            for (int index = 0; index < stamp.Length; index++)
                if (!object.Equals(chunks.Stamp[index], stamp[index])) return false;
            return true;
        }

        private static DefinitionChunks BuildStaticText(PhysicsDefinition definition, string environment)
        {
            var prefix = new StringBuilder();
            prefix.Append(definition.SourcePrefabGuid).Append('|').Append(definition.ClothPath).Append('|').Append(definition.ParametersJson)
                .Append('|').Append(environment);
            var tail = new StringBuilder();
            Float(tail, definition.ClothLocalPosition.x); Float(tail, definition.ClothLocalPosition.y); Float(tail, definition.ClothLocalPosition.z);
            Float(tail, definition.ClothLocalRotation.x); Float(tail, definition.ClothLocalRotation.y); Float(tail, definition.ClothLocalRotation.z); Float(tail, definition.ClothLocalRotation.w);
            Float(tail, definition.ClothLocalScale.x); Float(tail, definition.ClothLocalScale.y); Float(tail, definition.ClothLocalScale.z);
            foreach (var position in definition.SelectionPositions) { Float(tail, position.x); Float(tail, position.y); Float(tail, position.z); }
            foreach (byte attribute in definition.SelectionAttributes) tail.Append(attribute).Append(',');
            Float(tail, definition.SelectionMaxConnectionDistance);
            tail.Append(definition.SelectionUserEdit);
            foreach (string name in definition.RootBoneNames) tail.Append('|').Append(name);
            foreach (string name in definition.CustomSkinningBoneNames) tail.Append('|').Append(name);
            tail.Append('|').Append(definition.RealignBoneName).Append('|').Append(definition.RealignToBone);
            Float(tail, definition.RealignLocalPosition.x); Float(tail, definition.RealignLocalPosition.y); Float(tail, definition.RealignLocalPosition.z);
            Float(tail, definition.RealignLocalRotation.x); Float(tail, definition.RealignLocalRotation.y); Float(tail, definition.RealignLocalRotation.z); Float(tail, definition.RealignLocalRotation.w);
            Float(tail, definition.RealignLocalScale.x); Float(tail, definition.RealignLocalScale.y); Float(tail, definition.RealignLocalScale.z);
            return new DefinitionChunks(prefix.ToString(), tail.ToString(), StampOf(definition));
        }

        private static void Float(StringBuilder builder, float value)
        {
            Span<char> text = stackalloc char[32];
            GeometryKey.CanonicalFloat(value).TryFormat(text, out int length, "R".AsSpan(), CultureInfo.InvariantCulture);
            builder.Append(text.Slice(0, length)).Append(',');
        }
        private static RuntimePlatform PlayerPlatform() => Application.platform == RuntimePlatform.WindowsEditor ? RuntimePlatform.WindowsPlayer
            : Application.platform == RuntimePlatform.OSXEditor ? RuntimePlatform.OSXPlayer
            : Application.platform == RuntimePlatform.LinuxEditor ? RuntimePlatform.LinuxPlayer : Application.platform;
    }
}
