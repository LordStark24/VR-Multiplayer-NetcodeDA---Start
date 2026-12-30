using System;
using System.Collections.Generic;
using UnityEngine;
#if QFS_SRP_CORE
using UnityEngine.Rendering;
#endif
#if QFS_HDRP
using UnityEngine.Rendering.HighDefinition;
#endif

namespace QFS
{
    internal sealed class CharacterCaptureScope : IDisposable
    {
        private readonly List<(Light light, bool enabled)> _lights = new List<(Light, bool)>();
#if QFS_SRP_CORE
        private readonly List<(Volume volume, bool enabled)> _volumes = new List<(Volume, bool)>();
#endif
#if QFS_HDRP
        private readonly List<(HDAdditionalLightData light, bool preserve)> _shadows = new List<(HDAdditionalLightData, bool)>();
#endif

        internal CharacterCaptureScope(Camera camera, GameObject owner)
        {
            try
            {
                foreach (var rig in owner.GetComponentsInChildren<CharacterStudioRig>(true)) rig.Prepare();
                var planes = GeometryUtility.CalculateFrustumPlanes(camera);
                // FindObjectsByType skips DontSave objects such as other owners' rigs and environments.
                foreach (var light in Resources.FindObjectsOfTypeAll<Light>())
                {
                    if (!light.gameObject.scene.IsValid() || !light.gameObject.activeInHierarchy) continue;
                    bool own = light.transform.IsChildOf(owner.transform);
                    if (!own && (!light.enabled || light.type != LightType.Directional
                        && !GeometryUtility.TestPlanesAABB(planes, LightBounds(light)))) continue;
                    _lights.Add((light, light.enabled));
#if QFS_HDRP
                    if (!own && CharacterRenderPipeline.Kind == CharacterPipelineKind.HighDefinition
                        && light.TryGetComponent<HDAdditionalLightData>(out var data))
                    {
                        _shadows.Add((data, data.preserveCachedShadow));
                        data.preserveCachedShadow = true;
                    }
#endif
                    light.enabled = own;
                }
#if QFS_SRP_CORE
                foreach (var volume in Resources.FindObjectsOfTypeAll<Volume>())
                {
                    if (!volume.gameObject.scene.IsValid() || !volume.gameObject.activeInHierarchy) continue;
                    _volumes.Add((volume, volume.enabled));
                    volume.enabled = volume.transform.IsChildOf(owner.transform);
                }
#endif
            }
            catch { Dispose(); throw; }
        }

        private static Bounds LightBounds(Light light)
        {
            float radius = light.range;
            if (light.useBoundingSphereOverride)
            {
                var sphere = light.boundingSphereOverride;
                // HDRP box and area lights can extend beyond range; enclose their offset native sphere too.
                radius = Mathf.Max(radius, new Vector3(sphere.x, sphere.y, sphere.z).magnitude + sphere.w);
            }
            return new Bounds(light.transform.position, Vector3.one * (2f * radius));
        }

        public void Dispose()
        {
            foreach (var state in _lights) if (state.light != null) state.light.enabled = state.enabled;
            _lights.Clear();
#if QFS_HDRP
            foreach (var state in _shadows) if (state.light != null) state.light.preserveCachedShadow = state.preserve;
            _shadows.Clear();
#endif
#if QFS_SRP_CORE
            foreach (var state in _volumes) if (state.volume != null) state.volume.enabled = state.enabled;
            _volumes.Clear();
#endif
        }
    }
}
