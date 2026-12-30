using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    // Unity stores a blend shape vertex only when its position, normal or tangent delta is at least 1e-5 long in the
    // mesh's own units; the model importer and Mesh.AddBlendShapeFrame both drop the shorter ones. The women's body FBX
    // keeps its meshes at a hundredth of their size (file unit centimetres, node scale 100), so there 1e-5 is 1 mm and
    // every shape-key move under 1 mm is lost on import. For the keys listed below the moves are read back from the
    // file itself, and each vertex whose move is under the limit gets a normal delta along its own normal: that only
    // lengthens the normal, which shading normalises away, and it makes Unity keep the vertex. Every other key, the
    // base mesh and every other model import exactly as before.
    internal sealed class ShapeKeyPrecisionImporter : AssetPostprocessor
    {
        private const float StorageLimit = 1e-5f;      // Unity's per-vertex blend shape limit, mesh units
        private const float AnchorLength = 2e-5f;      // normal delta that keeps a short move; along the normal, so invisible
        private const float SmallestMove = 1e-8f;      // moves below this (0.001 mm on the women's body) stay dropped

        private struct Target
        {
            public string Guid, Mesh; public string[] Keys;
            public Target(string guid, string mesh, params string[] keys) { Guid = guid; Mesh = mesh; Keys = keys; }
        }

        // The women's body FBX (CH_F_all_Parts_Cuts.fbx): the lip-seam fix of 1.4.0 lives in moves under 1 mm.
        private static readonly Target[] Targets =
        {
            new Target("a47a02ee8682af742ad2bdb74b91b702", "CH_F_Head_Cut", "FC_Mouth_thickLip", "FC_Mouth_Smile"),
        };

        // Stays 1: a new version makes every model in the buyer's project import again (see CaptureShapeImport).
        public override uint GetVersion() => 1;

        private void OnPostprocessModel(GameObject root)
        {
            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            CaptureShapeImport.Import(root, guid, context);
            foreach (var target in Targets)
            {
                if (target.Guid != guid) continue;
                try { Restore(root, target); }
                catch (Exception failure) { Debug.LogWarning($"{assetPath}: shape keys of {target.Mesh} kept as Unity imported them ({failure.Message})."); }
            }
        }

        private void Restore(GameObject root, Target target)
        {
            Mesh mesh = null;
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer.sharedMesh != null && renderer.sharedMesh.name == target.Mesh) mesh = renderer.sharedMesh;
            if (mesh == null) throw new InvalidOperationException("mesh not found");

            var file = FbxShapes.Read(assetPath, target.Mesh);
            int n = mesh.vertexCount;
            var positions = mesh.vertices;
            var normals = mesh.normals;
            if (normals.Length != n) throw new InvalidOperationException("mesh has no normals");

            // Unity's vertices are the file's control points, scaled and mirrored in x; find each one's point.
            float scale = Extent(positions, 1) / Extent(file.Points, 1);
            float decade = Mathf.Pow(10f, Mathf.Round(Mathf.Log10(scale)));
            if (Mathf.Abs(scale / decade - 1f) < 1e-4f) scale = decade;
            var sourceOf = new int[n];
            var unityDelta = new Vector3[n];
            int[] sign = { -1, 1 };
            string mapping = null;
            foreach (int sx in sign)
            {
                if (!Map(positions, file.Points, scale, sx, sourceOf)) continue;
                // Moves Unity kept are copied exactly, so they tell a mirrored mapping from the true one on a symmetric mesh.
                bool agrees = true;
                foreach (string key in target.Keys)
                {
                    int shape = mesh.GetBlendShapeIndex(key);
                    if (shape < 0 || !file.Deltas.TryGetValue(key, out var deltas)) throw new InvalidOperationException("key " + key + " missing");
                    mesh.GetBlendShapeFrameVertices(shape, mesh.GetBlendShapeFrameCount(shape) - 1, unityDelta, null, null);
                    for (int v = 0; v < n && agrees; v++)
                    {
                        if (unityDelta[v] == Vector3.zero) continue;
                        var d = deltas[sourceOf[v]];
                        var mine = new Vector3((float)(sx * d.x * scale), (float)(d.y * scale), (float)(d.z * scale));
                        agrees = (mine - unityDelta[v]).magnitude <= 1e-2f * unityDelta[v].magnitude;
                    }
                }
                if (agrees) { mapping = sx < 0 ? "mirrored" : "plain"; ApplyMapping(mesh, target, file, sourceOf, scale, sx, normals); break; }
            }
            if (mapping == null) throw new InvalidOperationException("the file's points do not match the imported vertices");
        }

        private static void ApplyMapping(Mesh mesh, Target target, FbxShapes file, int[] sourceOf, float scale, int sx, Vector3[] normals)
        {
            int n = mesh.vertexCount, count = mesh.blendShapeCount;
            var names = new string[count];
            var weights = new float[count][];
            var dv = new Vector3[count][][]; var dn = new Vector3[count][][]; var dt = new Vector3[count][][];
            for (int c = 0; c < count; c++)
            {
                names[c] = mesh.GetBlendShapeName(c);
                int frames = mesh.GetBlendShapeFrameCount(c);
                weights[c] = new float[frames]; dv[c] = new Vector3[frames][]; dn[c] = new Vector3[frames][]; dt[c] = new Vector3[frames][];
                for (int f = 0; f < frames; f++)
                {
                    weights[c][f] = mesh.GetBlendShapeFrameWeight(c, f);
                    dv[c][f] = new Vector3[n]; dn[c][f] = new Vector3[n]; dt[c][f] = new Vector3[n];
                    mesh.GetBlendShapeFrameVertices(c, f, dv[c][f], dn[c][f], dt[c][f]);
                }
            }
            foreach (string key in target.Keys)
            {
                int c = Array.IndexOf(names, key);
                if (weights[c].Length != 1) throw new InvalidOperationException("key " + key + " has in-between frames");
                var deltas = file.Deltas[key];
                var p = dv[c][0]; var q = dn[c][0];
                for (int v = 0; v < n; v++)
                {
                    var d = deltas[sourceOf[v]];
                    var move = new Vector3((float)(sx * d.x * scale), (float)(d.y * scale), (float)(d.z * scale));
                    float length = move.magnitude;
                    if (length < SmallestMove) { p[v] = Vector3.zero; continue; }
                    p[v] = move;
                    if (length < StorageLimit && q[v].magnitude < StorageLimit && dt[c][0][v].magnitude < StorageLimit)
                        q[v] += normals[v].normalized * AnchorLength;
                }
            }
            mesh.ClearBlendShapes();
            for (int c = 0; c < count; c++)
                for (int f = 0; f < weights[c].Length; f++)
                    mesh.AddBlendShapeFrame(names[c], weights[c][f], dv[c][f], AnyNonZero(dn[c][f]) ? dn[c][f] : null, AnyNonZero(dt[c][f]) ? dt[c][f] : null);
        }

        private static bool AnyNonZero(Vector3[] values)
        {
            foreach (var value in values) if (value != Vector3.zero) return true;
            return false;
        }

        private static float Extent(Vector3[] points, int axis)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var p in points) { min = Mathf.Min(min, p[axis]); max = Mathf.Max(max, p[axis]); }
            return max - min;
        }

        private static float Extent(Vector3d[] points, int axis)
        {
            double min = double.MaxValue, max = double.MinValue;
            foreach (var p in points) { double value = axis == 0 ? p.x : axis == 1 ? p.y : p.z; min = Math.Min(min, value); max = Math.Max(max, value); }
            return (float)(max - min);
        }

        // Each vertex to the control point at its place; false when one has none, or two are equally near.
        private static bool Map(Vector3[] positions, Vector3d[] points, float scale, int sx, int[] sourceOf)
        {
            // the imported vertices sit within ~1e-6 of the mesh's height of their points; points are ~1e-3 of it apart
            double tolerance = 2e-5 * Extent(positions, 1);
            var cells = new Dictionary<(long, long, long), List<int>>();
            double cell = tolerance * 8;
            for (int i = 0; i < points.Length; i++)
            {
                var key = Cell(sx * points[i].x * scale, points[i].y * scale, points[i].z * scale, cell);
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                list.Add(i);
            }
            for (int v = 0; v < positions.Length; v++)
            {
                var c = Cell(positions[v].x, positions[v].y, positions[v].z, cell);
                int best = -1, ties = 0; double bestDistance = tolerance;
                for (long x = c.Item1 - 1; x <= c.Item1 + 1; x++)
                    for (long y = c.Item2 - 1; y <= c.Item2 + 1; y++)
                        for (long z = c.Item3 - 1; z <= c.Item3 + 1; z++)
                        {
                            if (!cells.TryGetValue((x, y, z), out var list)) continue;
                            foreach (int i in list)
                            {
                                double dx = sx * points[i].x * scale - positions[v].x, dy = points[i].y * scale - positions[v].y, dz = points[i].z * scale - positions[v].z;
                                double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                                if (distance < bestDistance) { bestDistance = distance; best = i; ties = 0; }
                                else if (distance == bestDistance) ties++;
                            }
                        }
                if (best < 0 || ties > 0) return false;
                sourceOf[v] = best;
            }
            return true;
        }

        private static (long, long, long) Cell(double x, double y, double z, double size) =>
            ((long)Math.Floor(x / size), (long)Math.Floor(y / size), (long)Math.Floor(z / size));

        internal struct Vector3d { public double x, y, z; }

        // Just enough of the binary FBX format (7.x) to read one mesh's control points and its shape keys' moves.
        internal sealed class FbxShapes
        {
            public Vector3d[] Points;
            public readonly Dictionary<string, Vector3d[]> Deltas = new Dictionary<string, Vector3d[]>();

            private sealed class Node
            {
                public string Name; public List<object> Props = new List<object>(); public List<Node> Children = new List<Node>();
                public Node Child(string name) { foreach (var c in Children) if (c.Name == name) return c; return null; }
            }

            public static FbxShapes Read(string path, string meshName)
            {
                byte[] b = File.ReadAllBytes(path);
                if (b.Length < 27 || Encoding.ASCII.GetString(b, 0, 20) != "Kaydara FBX Binary  ") throw new InvalidDataException("not a binary FBX");
                uint version = BitConverter.ToUInt32(b, 23);
                bool wide = version >= 7500;
                var top = new List<Node>();
                long o = 27;
                while (o < b.Length)
                {
                    var node = ReadNode(b, ref o, wide);
                    if (node == null) break;
                    top.Add(node);
                }
                Node objects = null, connections = null;
                foreach (var t in top) { if (t.Name == "Objects") objects = t; if (t.Name == "Connections") connections = t; }
                if (objects == null || connections == null) throw new InvalidDataException("no objects");

                var byId = new Dictionary<long, Node>();
                foreach (var obj in objects.Children) if (obj.Props.Count > 0 && obj.Props[0] is long id) byId[id] = obj;
                var children = new Dictionary<long, List<long>>();
                foreach (var c in connections.Children)
                {
                    if (c.Name != "C" || c.Props.Count < 3 || (string)c.Props[0] != "OO") continue;
                    long child = (long)c.Props[1], parent = (long)c.Props[2];
                    if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<long>();
                    list.Add(child);
                }
                string NameOf(Node node) { var s = (string)node.Props[1]; int cut = s.IndexOf('\0'); return cut < 0 ? s : s.Substring(0, cut); }
                string ClassOf(Node node) => node.Props.Count > 2 ? node.Props[2] as string : null;
                IEnumerable<Node> Kids(long id) { if (children.TryGetValue(id, out var list)) foreach (var k in list) if (byId.TryGetValue(k, out var node)) yield return node; }

                Node model = null;
                foreach (var obj in objects.Children) if (obj.Name == "Model" && NameOf(obj) == meshName) model = obj;
                if (model == null) throw new InvalidDataException("model " + meshName + " not in the file");
                Node geometry = null;
                foreach (var k in Kids((long)model.Props[0])) if (k.Name == "Geometry" && ClassOf(k) == "Mesh") geometry = k;
                if (geometry == null) throw new InvalidDataException("no geometry");

                var result = new FbxShapes { Points = ReadPoints(geometry.Child("Vertices")) };
                foreach (var deformer in Kids((long)geometry.Props[0]))
                {
                    if (deformer.Name != "Deformer" || ClassOf(deformer) != "BlendShape") continue;
                    foreach (var channel in Kids((long)deformer.Props[0]))
                    {
                        if (ClassOf(channel) != "BlendShapeChannel") continue;
                        Node shape = null; int shapes = 0;
                        foreach (var s in Kids((long)channel.Props[0])) if (s.Name == "Geometry" && ClassOf(s) == "Shape") { shape = s; shapes++; }
                        if (shapes != 1) continue;
                        var indexes = (int[])shape.Child("Indexes").Props[0];
                        var moves = ReadPoints(shape.Child("Vertices"));
                        var dense = new Vector3d[result.Points.Length];
                        for (int i = 0; i < indexes.Length; i++) dense[indexes[i]] = moves[i];
                        result.Deltas[NameOf(channel)] = dense;
                    }
                }
                return result;
            }

            private static Vector3d[] ReadPoints(Node node)
            {
                var values = node.Props[0] as double[] ?? throw new InvalidDataException("vertices are not doubles");
                var points = new Vector3d[values.Length / 3];
                for (int i = 0; i < points.Length; i++) points[i] = new Vector3d { x = values[3 * i], y = values[3 * i + 1], z = values[3 * i + 2] };
                return points;
            }

            private static Node ReadNode(byte[] b, ref long o, bool wide)
            {
                long end, props;
                if (wide) { end = (long)BitConverter.ToUInt64(b, (int)o); props = (long)BitConverter.ToUInt64(b, (int)o + 8); o += 24; }
                else { end = BitConverter.ToUInt32(b, (int)o); props = BitConverter.ToUInt32(b, (int)o + 4); o += 12; }
                if (end == 0) return null;
                int nameLength = b[o++];
                var node = new Node { Name = Encoding.ASCII.GetString(b, (int)o, nameLength) };
                o += nameLength;
                for (long p = 0; p < props; p++) node.Props.Add(ReadProp(b, ref o));
                while (o < end)
                {
                    var child = ReadNode(b, ref o, wide);
                    if (child == null) break;
                    node.Children.Add(child);
                }
                o = end;
                return node;
            }

            private static object ReadProp(byte[] b, ref long o)
            {
                char type = (char)b[o++];
                int at = (int)o;
                switch (type)
                {
                    case 'Y': o += 2; return BitConverter.ToInt16(b, at);
                    case 'C': o += 1; return b[at] != 0;
                    case 'I': o += 4; return BitConverter.ToInt32(b, at);
                    case 'F': o += 4; return BitConverter.ToSingle(b, at);
                    case 'D': o += 8; return BitConverter.ToDouble(b, at);
                    case 'L': o += 8; return BitConverter.ToInt64(b, at);
                    case 'S': case 'R':
                    {
                        int length = BitConverter.ToInt32(b, at); o += 4 + length;
                        return type == 'S' ? (object)Encoding.UTF8.GetString(b, at + 4, length) : null;
                    }
                    case 'f': case 'd': case 'l': case 'i': case 'b':
                    {
                        int count = BitConverter.ToInt32(b, at), encoding = BitConverter.ToInt32(b, at + 4), length = BitConverter.ToInt32(b, at + 8);
                        o += 12 + length;
                        if (type != 'd' && type != 'i') return null;   // only these two are needed
                        int size = type == 'd' ? 8 : 4;
                        byte[] raw;
                        if (encoding == 1)
                        {
                            raw = new byte[count * size];
                            // zlib: two header bytes, then a deflate stream
                            using var stream = new DeflateStream(new MemoryStream(b, at + 12 + 2, length - 2), CompressionMode.Decompress);
                            int read = 0;
                            while (read < raw.Length) { int got = stream.Read(raw, read, raw.Length - read); if (got <= 0) throw new InvalidDataException("short array"); read += got; }
                        }
                        else { raw = new byte[count * size]; Buffer.BlockCopy(b, at + 12, raw, 0, raw.Length); }
                        if (type == 'd') { var values = new double[count]; Buffer.BlockCopy(raw, 0, values, 0, raw.Length); return values; }
                        var ints = new int[count]; Buffer.BlockCopy(raw, 0, ints, 0, raw.Length); return ints;
                    }
                    default: throw new InvalidDataException("unknown property type " + type);
                }
            }
        }
    }
}
