using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS.CharacterCompilation
{
    internal static class BodySkinGeometryCompiler
    {
        internal static int SelectChannels(IEnumerable<Mesh> variants)
        {
            var used = new bool[4];
            foreach (var mesh in variants)
                for (int uv = 1; uv <= 3; uv++)
                    used[uv] |= mesh.HasVertexAttribute((VertexAttribute)((int)VertexAttribute.TexCoord0 + uv));
            if (!used[1] && !used[2]) return 1;
            if (!used[1] && !used[3]) return 2;
            if (!used[2] && !used[3]) return 3;
            return 0;
        }

        internal static bool IsBodySurface(Mesh mesh, Transform[] bones)
        {
            float body = 0f, head = 0f;
            using var weights = mesh.GetAllBoneWeights();
            foreach (var influence in weights)
            {
                if (influence.boneIndex >= bones.Length || bones[influence.boneIndex] == null) continue;
                if (Region(bones[influence.boneIndex].name) == 0) head += influence.weight;
                else body += influence.weight;
            }
            return body > head;
        }

        internal static void Compile(CompiledPartGeometry geometry, Matrix4x4 sourceToRoot, Transform root, Transform[] bones, Vector3 handBackAxis = default)
        {
            var mesh = geometry.SourceMesh;
            if (!mesh.isReadable) throw new InvalidOperationException(mesh.name + ": body skin mesh is not readable");
            var positions = mesh.vertices;
            var normals = mesh.normals;
            if (normals.Length != positions.Length) throw new InvalidOperationException(mesh.name + ": body skin normals are missing");
            geometry.BodySkinPositions = new Vector3[positions.Length];
            geometry.BodySkinSurface = new Vector4[positions.Length];
            var normalMatrix = sourceToRoot.inverse.transpose;
            var handNormals = new Vector3[bones.Length];
            var distal = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null || Region(bones[i].name) != 3) continue;
                var hand = bones[i];
                while (hand != null && !hand.name.EndsWith("hand", StringComparison.OrdinalIgnoreCase)) hand = hand.parent;
                if (hand != null && handBackAxis.sqrMagnitude > 0f)
                    handNormals[i] = (root.worldToLocalMatrix * hand.localToWorldMatrix).inverse.transpose.MultiplyVector(handBackAxis).normalized;
                distal[i] = IsDistalFinger(bones[i].name);
            }
            using var counts = mesh.GetBonesPerVertex();
            using var weights = mesh.GetAllBoneWeights();
            if (counts.Length != positions.Length) throw new InvalidOperationException(mesh.name + ": body skin weights are missing");
            // Rest positions go through the bind poses. Clothing that carries skin (legs in a skirt, arms in a top) is often
            // imported with its own axes and units, so its renderer transform alone does not reach rig millimetres.
            var bindposes = mesh.bindposes;
            Matrix4x4[] skin = null, skinNormals = null;
            if (bindposes.Length == bones.Length)
            {
                skin = new Matrix4x4[bones.Length];
                skinNormals = new Matrix4x4[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    skin[i] = bones[i] != null ? root.worldToLocalMatrix * bones[i].localToWorldMatrix * bindposes[i] : sourceToRoot;
                    skinNormals[i] = skin[i].inverse.transpose;
                }
            }
            int offset = 0;
            for (int vertex = 0; vertex < positions.Length; vertex++)
            {
                Vector3 position = Vector3.zero, normal = Vector3.zero;
                float total = 0f;
                if (skin != null)
                    for (int j = 0; j < counts[vertex]; j++)
                    {
                        var influence = weights[offset + j];
                        if (influence.boneIndex >= skin.Length || influence.weight <= 0f) continue;
                        position += influence.weight * skin[influence.boneIndex].MultiplyPoint3x4(positions[vertex]);
                        normal += influence.weight * skinNormals[influence.boneIndex].MultiplyVector(normals[vertex]);
                        total += influence.weight;
                    }
                if (total > 1e-4f)
                {
                    position /= total;
                    normal = normal.normalized;
                }
                else
                {
                    position = sourceToRoot.MultiplyPoint3x4(positions[vertex]);
                    normal = normalMatrix.MultiplyVector(normals[vertex]).normalized;
                }
                Vector4 region = Vector4.zero;
                float eligible = 0f;
                float crease = 0f;
                for (int j = 0; j < counts[vertex]; j++)
                {
                    var influence = weights[offset++];
                    if (influence.boneIndex >= bones.Length || bones[influence.boneIndex] == null)
                        throw new InvalidOperationException(mesh.name + ": body skin has a missing weighted bone");
                    var bone = bones[influence.boneIndex];
                    string name = bone.name.ToLowerInvariant();
                    int kind = Region(name);
                    region[kind] += influence.weight;
                    if (kind == 3)
                    {
                        float dorsal = Mathf.InverseLerp(.35f, .75f, Vector3.Dot(normal, handNormals[influence.boneIndex]));
                        dorsal = dorsal * dorsal * (3f - 2f * dorsal);
                        if (!distal[influence.boneIndex]) eligible += influence.weight * dorsal;
                        if (!distal[influence.boneIndex] && !name.EndsWith("hand", StringComparison.Ordinal))
                        {
                            Vector3 joint = root.worldToLocalMatrix.MultiplyPoint3x4(bone.position);
                            Vector3 axis = root.worldToLocalMatrix.MultiplyVector(bone.up).normalized;
                            float along = Vector3.Dot(position - joint, axis);
                            float band = Mathf.Exp(-along * along / .000016f);
                            float fold = Mathf.Exp(-(along - .005f) * (along - .005f) / .000009f);
                            crease += influence.weight * dorsal * (1.4f * band - .35f * fold);
                        }
                    }
                    else if (kind != 0 && !name.Contains("foot") && !name.Contains("toe")) eligible += influence.weight;
                    if ((name.Contains("forearm") || name.Contains("lowerarm") || name.Contains("calf") || name.Contains("shin")) && bone.parent != null)
                    {
                        Vector3 joint = root.worldToLocalMatrix.MultiplyPoint3x4(bone.position);
                        Vector3 parent = root.worldToLocalMatrix.MultiplyPoint3x4(bone.parent.position);
                        Vector3 axis = (joint - parent).normalized;
                        float along = Vector3.Dot(position - joint, axis);
                        float band = Mathf.Exp(-along * along / .000225f);
                        crease += influence.weight * band * (1f - Mathf.Abs(Vector3.Dot(normal, axis)));
                    }
                }
                int code = 0;
                for (int i = 1; i <= 3; i++) if (region[i] > region[code]) code = i;
                eligible = code == 0 ? 0f : Mathf.Clamp01(eligible);
                float sun = Mathf.Clamp01(.3f + .45f * Mathf.Max(0f, normal.y) + .25f * Mathf.Abs(normal.x));
                if (code == 1) sun *= .65f;
                geometry.BodySkinPositions[vertex] = position * 1000f;
                geometry.BodySkinSurface[vertex] = new Vector4(code, eligible, sun * eligible, -.12f * crease * eligible);
            }
        }

        private static int Region(string name)
        {
            name = name.ToLowerInvariant();
            if (name.Contains("head") || name.Contains("neck") || name.Contains("jaw") || name.Contains("eye")) return 0;
            if (name.Contains("hand") || name.Contains("thumb") || name.Contains("index") || name.Contains("middle") || name.Contains("ring") || name.Contains("pinky") || name.Contains("little")) return 3;
            if (name.Contains("arm") || name.Contains("shoulder") || name.Contains("leg") || name.Contains("foot") || name.Contains("toe")
                || name.Contains("calf") || name.Contains("shin") || name.Contains("thigh") || name.Contains("elbow") || name.Contains("knee")) return 2;
            return 1;
        }

        private static bool IsDistalFinger(string boneName)
        {
            string name = boneName.ToLowerInvariant();
            string[] fingers = { "thumb", "index", "middle", "ring", "pinky", "little" };
            foreach (string finger in fingers)
            {
                int start = name.IndexOf(finger, StringComparison.Ordinal);
                if (start < 0) continue;
                for (int i = start + finger.Length; i < name.Length; i++)
                    if (char.IsDigit(name[i]))
                    {
                        int segment = 0;
                        while (i < name.Length && char.IsDigit(name[i])) segment = Math.Min(3, segment * 10 + name[i++] - '0');
                        return segment >= 3;
                    }
                return true;
            }
            return false;
        }
    }
}
