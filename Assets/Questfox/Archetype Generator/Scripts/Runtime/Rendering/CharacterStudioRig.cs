using System;
using UnityEngine;
#if QFS_SRP_CORE
using UnityEngine.Rendering;
#endif

namespace QFS
{
    [ExecuteAlways]
    [AddComponentMenu("")]
    internal sealed class CharacterStudioRig : MonoBehaviour
    {
        [Serializable]
        internal sealed class LightBaseline
        {
            public Light Light;
            public bool UseOwnShadowBias;
        }

        [SerializeField] internal LightBaseline[] Lights = Array.Empty<LightBaseline>();
        [SerializeField] internal bool ContinuousEnvironment;
        [SerializeField] internal Camera[] Cameras = Array.Empty<Camera>();
        [SerializeField] private Color _skyTop = new Color(0.05179f, 0.15051f, 0.44554f);
        [SerializeField] private Color _skyMiddle = new Color(0.38009f, 0.47226f, 0.49780f);
        [SerializeField] private Color _skyBottom = new Color(0.07069f, 0.00868f, 0.03901f);
#if QFS_SRP_CORE
        private GameObject _environmentObject;
        internal Volume Environment { get; private set; }
#endif

        private void OnEnable()
        {
#if UNITY_EDITOR
            if (UnityEditor.EditorUtility.IsPersistent(this)) return;
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(gameObject.scene)
                && UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage()?.scene != gameObject.scene) return;
#endif
            if (CharacterRenderPipeline.Kind == CharacterPipelineKind.Unsupported) return;
            Prepare();
            // URP scene cameras keep their authored state (MSAA/HDR); only HDRP needs the owned frame settings.
            if (CharacterRenderPipeline.Kind != CharacterPipelineKind.HighDefinition) return;
            foreach (var camera in Cameras)
                if (camera != null) CharacterRenderPipeline.Configure(camera, CharacterCapturePolicy.Opaque, camera.clearFlags == CameraClearFlags.Skybox);
        }

        internal void Prepare()
        {
            CharacterRenderPipeline.RequireSupported();
            foreach (var baseline in Lights)
                if (baseline.Light != null) CharacterRenderPipeline.ApplyLight(baseline);
#if QFS_SRP_CORE
            if (Environment == null && CharacterRenderPipeline.Kind == CharacterPipelineKind.HighDefinition)
            {
                var profile = CharacterRenderPipeline.CreateEnvironment(_skyTop, _skyMiddle, _skyBottom);
                _environmentObject = new GameObject("QFS owned environment") { hideFlags = HideFlags.HideAndDontSave };
                _environmentObject.transform.SetParent(transform, false);
                Environment = _environmentObject.AddComponent<Volume>();
                Environment.isGlobal = true;
                Environment.priority = 100f;
                Environment.sharedProfile = profile;
                Environment.enabled = ContinuousEnvironment;
            }
#endif
        }

        internal static CharacterStudioRig CreateItemRig(Transform parent)
        {
            var root = new GameObject("QFS item lighting") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(parent, false);
            root.SetActive(false);
            var rig = root.AddComponent<CharacterStudioRig>();
            rig.Lights = new LightBaseline[3];
            var angles = new[] { new Vector3(30, 30, 0), new Vector3(15, -45, 0), new Vector3(10, 160, 0) };
            var intensities = new[] { 1f, 0.4f, 0.6f };
            var colors = new[] { Color.white, new Color(.85f, .9f, 1), new Color(1, .95f, .9f) };
            for (int i = 0; i < rig.Lights.Length; i++)
            {
                var light = new GameObject("Item light " + i).AddComponent<Light>();
                light.transform.SetParent(root.transform, false);
                light.transform.localRotation = Quaternion.Euler(angles[i]);
                light.type = LightType.Directional;
                light.intensity = intensities[i];
                light.color = colors[i];
                light.enabled = false;
                rig.Lights[i] = new LightBaseline { Light = light };
            }
            root.SetActive(true);
            return rig;
        }

        private void OnDisable()
        {
#if QFS_SRP_CORE
            if (Environment != null) CharacterRenderPipeline.DestroyEnvironment(Environment.sharedProfile);
            if (_environmentObject != null) RuntimeObjects.Destroy(_environmentObject);
            Environment = null;
            _environmentObject = null;
#endif
        }
    }
}
