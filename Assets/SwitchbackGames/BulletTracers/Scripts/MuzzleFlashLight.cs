using UnityEngine;

namespace SwitchbackGames.BulletTracers
{
    // Flashes a light out of the muzzle very rapidly each shot
    // Put this on a Spot Light that is a child of the muzzle, make sure it is facing forward, then call Flash() whenever the gun fires
    [RequireComponent(typeof(Light))]
    public class MuzzleFlashLight : MonoBehaviour
    {
        [Tooltip("How long the light stays on")]
        public float duration = 0.06f;
        [Tooltip("Brightness at the start of the flash. Then it will fade to 0 over its duration")]
        public float peakIntensity = 3f;
        [Tooltip("How the brightness fades. Left is the start of the flash, right is the end")]
        public AnimationCurve fade = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);
        [Tooltip("No light appears when the shot hits something closer than this")]
        public float pointBlankDistance = 1f;

        private Light flashLight;
        private float timer;

        void Awake()
        {
            flashLight = GetComponent<Light>();
            flashLight.enabled = false;
        }

        public void Flash()
        {
            // Restarting on every shot means that full-auto keeps it lit and flickering instead of just stacking lights
            timer = duration;
            flashLight.intensity = peakIntensity;
            flashLight.enabled = true;
        }

        // Call this when the shot hit something. Skips the light if the hit is too close.
        public void Flash(float shotDistance)
        {
            if (shotDistance < pointBlankDistance) return;
            Flash();
        }

        void Update()
        {
            if (!flashLight.enabled) return;

            timer -= Time.deltaTime;
            if (timer <= 0f)
            {
                flashLight.enabled = false;
                return;
            }

            flashLight.intensity = peakIntensity * fade.Evaluate(1f - timer / duration);
        }
    }
}