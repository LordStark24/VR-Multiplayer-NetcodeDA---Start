using System.Linq;
using Unity.LiveCapture.ARKitFaceCapture;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class LiveCaptureSetup
    {
        internal const string AssetFolder = "Assets/Archetype Generator Face Capture";
        internal const string MapperPath = AssetFolder + "/Archetype Face Mapper.asset";
        internal const string ActorName = "Live Capture Face Actor";

        internal static ArchetypeFaceMapper Mapper()
        {
            var mapper = AssetDatabase.LoadAssetAtPath<ArchetypeFaceMapper>(MapperPath);
            if (mapper != null) return mapper;
            if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets", "Archetype Generator Face Capture");
            mapper = ScriptableObject.CreateInstance<ArchetypeFaceMapper>();
            AssetDatabase.CreateAsset(mapper, MapperPath);
            return mapper;
        }

        [MenuItem("CONTEXT/CharacterFaceCapture/Set Up Live Capture")]
        private static void SetUpFromMenu(MenuCommand command) => SetUp((CharacterFaceCapture)command.context);

        internal static FaceActor SetUp(CharacterFaceCapture capture)
        {
            var target = Object.FindObjectsByType<LiveCaptureFaceTarget>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(candidate => candidate.Capture == capture);
            FaceActor actor;
            if (target == null)
            {
                var actorObject = new GameObject(ActorName + " (" + capture.name + ")");
                Undo.RegisterCreatedObjectUndo(actorObject, "Set Up Live Capture");
                UnityEditor.SceneManagement.EditorSceneManager.MoveGameObjectToScene(actorObject, capture.gameObject.scene);
                actor = Undo.AddComponent<FaceActor>(actorObject);
                target = Undo.AddComponent<LiveCaptureFaceTarget>(actorObject);
                target.Capture = capture;
                EditorUtility.SetDirty(target);
            }
            else
                actor = target.GetComponent<FaceActor>();
            Undo.RecordObject(actor, "Set Up Live Capture");
            if (!(actor.Mapper is ArchetypeFaceMapper)) actor.SetMapper(Mapper());
            var device = Object.FindObjectsByType<FaceDevice>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(candidate => candidate.Actor == actor);
            if (device == null)
            {
                var deviceObject = new GameObject("ARKit Face Device (" + capture.name + ")");
                Undo.RegisterCreatedObjectUndo(deviceObject, "Set Up Live Capture");
                device = Undo.AddComponent<FaceDevice>(deviceObject);
                Undo.RecordObject(device, "Set Up Live Capture");
                device.Actor = actor;
            }
            EditorUtility.SetDirty(actor);
            EditorUtility.SetDirty(device);
            return actor;
        }
    }
}
