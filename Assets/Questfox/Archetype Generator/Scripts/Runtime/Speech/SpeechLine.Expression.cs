using UnityEngine;

namespace QFS
{
    public sealed partial class SpeechLine
    {
        // Recorded playback suppresses the idle glances. Build the change of focus from the
        // neighbouring words instead, so a pause and a seek both hold the same expression.
        private void RecordedExpression(float strength, float weight, ref SpeechPose pose)
        {
            float scale = strength * weight;
            var words = _evidence.Words;
            if (words.Count == 0) return;
            int low = 0, high = words.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (words[mid].Start <= Time + 2.4f) low = mid + 1;
                else high = mid;
            }

            for (int i = low - 1; i >= 0; i--)
            {
                float t = Time - words[i].Start;
                if (t > 1.8f) break;
                if (!_wordCues[i].StartsPhrase) continue;
                float gap = words[i].Start - (i == 0 ? 0f : words[i - 1].End);
                if (gap < .2f) continue;
                float side = SpeechCompileSettings.Hash01(_settings.Seed, i) < .5f ? -1f : 1f;
                float lead = Mathf.Min(.45f, gap * .8f);
                float turn = scale * SpeechDirections.Pulse(t + lead, lead + .15f, lead + .37f, lead + 1.8f);
                pose.HeadOffset += new Vector3(side * 6f, .4f, -side * 7.5f) * turn;

                // In a long lead-in, pick up the listener before starting the first word.
                if (i == 0 && gap > 1.4f)
                {
                    // Enter a short wait already looking to the side. Check slightly lower,
                    // blink, then make eye contact while the chin is still on its way back.
                    float ready = 1f - Mathf.InverseLerp(1.9f, 2.4f, gap);
                    float look = Mathf.Lerp(ready, 1f, Mathf.SmoothStep(0f, 1f, (t + 1.4f) / .10f));
                    look *= 1f - Mathf.SmoothStep(0f, 1f, (t + .70f) / .09f);
                    float check = SpeechDirections.Pulse(t + 1.4f, .10f, .70f, .79f);
                    pose.EyeOffset += new Vector2(-side * (27f * look + 8f * check), -4f * look - 9f * check) * scale;
                    float turnIn = ready * (1f - Mathf.SmoothStep(0f, 1f, (t + 1.34f) / .37f));
                    pose.HeadOffset += new Vector3(-side * 13f, -2f, side * 3f) * (scale * turnIn);
                    pose.HeadOffset += new Vector3(-side * 18f, -9f, side * 6f) * (scale * SpeechDirections.Pulse(t + 1.34f, .37f, .73f, 1.19f));
                    pose.Blink = Mathf.Max(pose.Blink, weight * SpeechDirections.Pulse(t + .97f, .07f, .12f, .27f));
                    pose.Brow = Mathf.Max(pose.Brow, .80f * scale * SpeechDirections.Pulse(t + .73f, .20f, .25f, .54f));
                }
                else if (gap > .38f)
                {
                    float away = SpeechDirections.Pulse(t + lead, .08f, lead * .68f, lead);
                    pose.EyeOffset += new Vector2(-side * 14f, -7f) * (scale * away);
                }
            }

            // Leave iris visible above the rising cheek. Relax into the nod between blinks.
            pose.EyeOffset.y += 3.2f * pose.Smile;
            pose.Lids = Mathf.Max(0f, .27f * scale + .21f * pose.Nod - .29f * pose.Brow - .10f * pose.Smile);
            pose.HeadOffset = Vector3.Max(new Vector3(-14f, -8f, -9f), Vector3.Min(pose.HeadOffset, new Vector3(14f, 8f, 9f)));
        }
    }
}
