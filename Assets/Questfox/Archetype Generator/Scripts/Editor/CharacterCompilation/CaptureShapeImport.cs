using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    // The face capture shapes of the stock heads. They are sculpted on the heads' own points and kept in data files next
    // to this script, not in the body FBX files: exporting those again could reorder vertices and change normals or skin
    // weights that every character, item and reduced level is built on. The model importer adds the shapes to the head
    // mesh, so everything after it sees them as if the FBX had carried them.
    //
    // This is not an AssetPostprocessor of its own, and ShapeKeyPrecisionImporter, which calls it, keeps its version: a new
    // model postprocessor or a new version makes Unity import every model of the buyer's project again. When this code
    // changes its result, change the user data in the two body FBX .meta files instead; new data files are followed by
    // themselves.
    internal static class CaptureShapeImport
    {
        private const string Probe = "jawOpen";
        private const float MaxPointError = 1e-4f;      // metres; the imported vertices sit within 1e-6 of their points
        private const string Repair = "Import the Archetype Generator package again, or right-click the model and choose Reimport.";

        private struct Head
        {
            public string Model, Mesh, Data;
            public Head(string model, string mesh, string data) { Model = model; Mesh = mesh; Data = data; }
        }

        private static readonly Head[] Heads =
        {
            new Head("a47a02ee8682af742ad2bdb74b91b702", "CH_F_Head_Cut", "4c1f0b7a92de4635b8f3a6d07e5c2914"),
            new Head("bda4db09a21334819b1929a2ab879e1b", "CH_M_Head_Cut", "9e62d3c84ba7415f8d10f5b3c67a2e08"),
        };

        internal static void Import(GameObject root, string modelGuid, AssetImportContext context)
        {
            foreach (var head in Heads)
            {
                if (head.Model != modelGuid) continue;
                context.DependsOnSourceAsset(new GUID(head.Data));
                try { Add(root, head); }
                catch (Exception failure)
                {
                    context.LogImportError($"{context.assetPath}: the face capture shapes were not added to {head.Mesh}, so this body cannot be driven by face capture. {Repair} ({failure.Message})");
                }
            }
        }

        // An import that ran before these scripts were compiled (a script error elsewhere in the project, for example)
        // leaves a head without its shapes, and nothing would import it again. True when a model was imported again here.
        internal static bool RestoreMissing()
        {
            bool restored = false;
            foreach (var head in Heads)
            {
                string path = AssetDatabase.GUIDToAssetPath(head.Model);
                string tried = "QFS.CaptureShapeImport." + head.Model;
                if (string.IsNullOrEmpty(path) || SessionState.GetBool(tried, false) || !Lacks(path, head.Mesh)) continue;
                SessionState.SetBool(tried, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.DontDownloadFromCacheServer);
                restored = true;
            }
            return restored;
        }

        private static bool Lacks(string path, string meshName)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is Mesh mesh && mesh.name == meshName) return mesh.GetBlendShapeIndex(Probe) < 0;
            return false;
        }

        private static void Add(GameObject root, Head head)
        {
            Mesh mesh = null;
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer.sharedMesh != null && renderer.sharedMesh.name == head.Mesh) mesh = renderer.sharedMesh;
            if (mesh == null) throw new InvalidOperationException("mesh not found");
            if (mesh.GetBlendShapeIndex(Probe) >= 0) return;      // a replaced FBX that brings its own shapes

            string dataPath = AssetDatabase.GUIDToAssetPath(head.Data);
            if (string.IsNullOrEmpty(dataPath) || !File.Exists(dataPath)) throw new FileNotFoundException("the shape data file is missing");
            var data = ShapeData.Read(dataPath);
            var vertices = mesh.vertices;
            var source = Match(vertices, data.Rest, out float scale);

            var scratch = new Mesh { indexFormat = mesh.indexFormat, vertices = vertices, subMeshCount = mesh.subMeshCount };
            try
            {
                for (int submesh = 0; submesh < mesh.subMeshCount; submesh++) scratch.SetTriangles(mesh.GetTriangles(submesh), submesh);
                var rest = Normals(scratch, vertices);
                foreach (var shape in data.Shapes) AddFrame(mesh, scratch, vertices, rest, shape, source, scale);
            }
            finally { UnityEngine.Object.DestroyImmediate(scratch); }
        }

        private static void AddFrame(Mesh mesh, Mesh scratch, Vector3[] vertices, Vector3[] restNormals, Shape shape, int[] source, float scale)
        {
            int n = vertices.Length;
            var move = new Vector3[n];
            for (int v = 0; v < n; v++) move[v] = scale * Mirrored(shape.Moves[source[v]]);

            // Normals are the difference between the recomputed normals of the moved and the still head.
            var baseline = restNormals;
            var moved = new Vector3[n];
            for (int v = 0; v < n; v++) moved[v] = vertices[v] + move[v];
            if (IsCorrectiveOnDesign(mesh, shape.Name, out int pose, out int design))
            {
                // This shape only corrects its pose on a designed face. Measured alone on the still head it can fold a lid or
                // a lip and shade it dark, so its normals are taken where it is seen: on the design with the pose applied.
                var designMoves = new Vector3[n];
                var poseMoves = new Vector3[n];
                var poseNormals = new Vector3[n];
                mesh.GetBlendShapeFrameVertices(design, mesh.GetBlendShapeFrameCount(design) - 1, designMoves, null, null);
                mesh.GetBlendShapeFrameVertices(pose, 0, poseMoves, poseNormals, null);
                for (int v = 0; v < n; v++) moved[v] = vertices[v] + designMoves[v];
                baseline = Normals(scratch, moved);
                for (int v = 0; v < n; v++)
                {
                    baseline[v] += poseNormals[v];
                    moved[v] += poseMoves[v] + move[v];
                }
            }
            var normals = Normals(scratch, moved);
            for (int v = 0; v < n; v++) normals[v] -= baseline[v];

            // A frame before 100 is stored at full strength and scaled here, normals included, so up to that weight the
            // shape moves and shades in a straight line.
            if (shape.Weight < 100)
                for (int v = 0; v < n; v++)
                {
                    move[v] *= shape.Weight * .01f;
                    normals[v] *= shape.Weight * .01f;
                }
            mesh.AddBlendShapeFrame(shape.Name, shape.Weight, move, normals, null);
        }

        private static bool IsCorrectiveOnDesign(Mesh mesh, string name, out int pose, out int design)
        {
            pose = design = -1;
            int plus = name.IndexOf('+');
            if (plus < 0) return false;
            string posed = name.Substring(0, plus);
            if (posed != "eyeBlinkLeft" && posed != "eyeBlinkRight" && posed != "mouthRollLower" && posed != "mouthShrugUpper") return false;
            pose = mesh.GetBlendShapeIndex(posed);
            design = mesh.GetBlendShapeIndex(name.Substring(plus + 1));
            return pose >= 0 && design >= 0;
        }

        private static Vector3[] Normals(Mesh scratch, Vector3[] vertices)
        {
            scratch.vertices = vertices;
            scratch.RecalculateNormals();
            return scratch.normals;
        }

        // Unity mirrors x on import, scales the file's points to its own units and splits vertices at seams. The same vertex
        // order can't be relied on between Unity versions, so each vertex is matched to the sculpted point at its place.
        private static int[] Match(Vector3[] vertices, Vector3[] points, out float scale)
        {
            var mirrored = Array.ConvertAll(points, Mirrored);
            var mesh = BoundsOf(vertices);
            var data = BoundsOf(mirrored);
            scale = (mesh.size.x / data.size.x + mesh.size.y / data.size.y + mesh.size.z / data.size.z) / 3f;
            Vector3 offset = mesh.center - scale * data.center;
            for (int i = 0; i < mirrored.Length; i++) mirrored[i] = scale * mirrored[i] + offset;

            var source = new int[vertices.Length];
            float worst = 0f;
            for (int v = 0; v < vertices.Length; v++)
            {
                float nearest = float.MaxValue;
                for (int i = 0; i < mirrored.Length; i++)
                {
                    float distance = (mirrored[i] - vertices[v]).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    source[v] = i;
                }
                worst = Mathf.Max(worst, nearest);
            }
            worst = Mathf.Sqrt(worst) / scale;
            if (!(worst <= MaxPointError))
                throw new InvalidDataException("the head is not the one the shapes were made for, points are up to " + (worst * 1000f).ToString("0.##", CultureInfo.InvariantCulture) + " mm apart");
            return source;
        }

        private static Vector3 Mirrored(Vector3 v) => new Vector3(-v.x, v.y, v.z);

        private static Bounds BoundsOf(Vector3[] points)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points) bounds.Encapsulate(point);
            return bounds;
        }

        private struct Shape
        {
            public string Name; public int Weight; public Vector3[] Moves;
        }

        // Little-endian: "FCTD", version, point count, frame count, the still head's points in metres, then per frame the
        // name's length, the name in UTF-8 and one move per point. "name@40" is the frame at weight 40; without it, 100.
        private sealed class ShapeData
        {
            public Vector3[] Rest;
            public readonly List<Shape> Shapes = new List<Shape>();

            public static ShapeData Read(string path)
            {
                using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "FCTD" || reader.ReadInt32() != 1) throw new InvalidDataException("unknown shape data format");
                int points = reader.ReadInt32(), frames = reader.ReadInt32();
                var data = new ShapeData { Rest = ReadPoints(reader, points) };
                for (int frame = 0; frame < frames; frame++)
                {
                    string name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
                    int weight = 100, at = name.LastIndexOf('@');
                    if (at >= 0)
                    {
                        weight = int.Parse(name.Substring(at + 1), CultureInfo.InvariantCulture);
                        if (weight <= 0 || weight >= 100) throw new InvalidDataException("invalid frame weight in " + name);
                        name = name.Substring(0, at);
                    }
                    data.Shapes.Add(new Shape { Name = name, Weight = weight, Moves = ReadPoints(reader, points) });
                }
                return data;
            }

            private static Vector3[] ReadPoints(BinaryReader reader, int count)
            {
                var points = new Vector3[count];
                for (int i = 0; i < count; i++) points[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                return points;
            }
        }
    }
}
