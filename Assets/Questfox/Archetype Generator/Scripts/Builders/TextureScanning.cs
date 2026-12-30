using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class TextureScanning : MonoBehaviour
    {
        [Header("Texture & Scan Settings")]
        public Texture2D textureToScan;

        [Tooltip("Pixel value threshold to consider a pixel 'lit' (0-255).")]
        [Range(0, 255)]
        public byte pixelValueThreshold = 255;

        [Tooltip("Minimum number of pixels in a channel to consider it 'used'.")]
        public int minPixelsForUse = 1;

        [HideInInspector] public bool usesR;
        [HideInInspector] public bool usesG;
        [HideInInspector] public bool usesB;

        /// <summary>
        /// Scans the texture and sets the channel usage flags.
        /// </summary>
        public void ScanTexture()
        {
            usesR = usesG = usesB = false;

            if (textureToScan == null)
            {
                Debug.LogWarning("No texture assigned to scan.");
                return;
            }

            Color32[] pixels = textureToScan.GetPixels32();

            int rCount = 0, gCount = 0, bCount = 0;

            foreach (var p in pixels)
            {
                if (p.r >= pixelValueThreshold) rCount++;
                if (p.g >= pixelValueThreshold) gCount++;
                if (p.b >= pixelValueThreshold) bCount++;

                // Early exit if all channels exceeded threshold
                if (rCount >= minPixelsForUse &&
                    gCount >= minPixelsForUse &&
                    bCount >= minPixelsForUse)
                    break;
            }

            usesR = rCount >= minPixelsForUse;
            usesG = gCount >= minPixelsForUse;
            usesB = bCount >= minPixelsForUse;

            int numChannels = (usesR ? 1 : 0) + (usesG ? 1 : 0) + (usesB ? 1 : 0);
            Debug.Log($"Scan Result - R: {usesR}, G: {usesG}, B: {usesB}, Total Channels: {numChannels}");
        }
    }
}
