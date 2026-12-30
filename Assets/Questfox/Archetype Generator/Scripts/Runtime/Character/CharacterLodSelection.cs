using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Chooses the level to build first at spawn, before Unity has renderers to select; the LODGroup decides what is drawn.
    internal static class CharacterLodSelection
    {
        private static Camera[] _cameras = new Camera[4];
        private static int _cameraCount;
        private static int _cameraFrame = -1;

        // The most detailed level any enabled camera selects now, with Unity's screen-relative height and quality settings.
        internal static int MostDetailedSelected(IReadOnlyList<float> thresholds, Transform transform, Vector3 localReference, float size)
        {
            int count = Cameras();
            if (count == 0) return 0;
            int selected = thresholds.Count - 1;
            for (int index = 0; index < count; index++)
            {
                if (_cameras[index] == null) continue;
                float height = Height(_cameras[index], transform, localReference, size);
                int level = 0;
                while (level < thresholds.Count - 1 && height < thresholds[level]) level++;
                selected = Mathf.Min(selected, level);
            }
            return Mathf.Max(selected, Mathf.Min(QualitySettings.maximumLODLevel, thresholds.Count - 1));
        }

        private static float Height(Camera camera, Transform transform, Vector3 localReference, float size)
        {
            Vector3 scale = transform.lossyScale;
            float worldSize = size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            float height = camera.orthographic ? worldSize / (2f * camera.orthographicSize)
                : worldSize / (2f * Mathf.Max(Vector3.Distance(camera.transform.position, transform.TransformPoint(localReference)), camera.nearClipPlane)
                    * Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad));
            return height * QualitySettings.lodBias;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCameras()
        {
            System.Array.Clear(_cameras, 0, _cameras.Length);
            _cameraCount = 0;
            _cameraFrame = -1;
        }

        private static int Cameras()
        {
            if (_cameraFrame == Time.frameCount) return _cameraCount;
            if (_cameras.Length < Camera.allCamerasCount) _cameras = new Camera[Camera.allCamerasCount * 2];
            _cameraCount = Camera.GetAllCameras(_cameras);
            _cameraFrame = Time.frameCount;
            return _cameraCount;
        }
    }
}
