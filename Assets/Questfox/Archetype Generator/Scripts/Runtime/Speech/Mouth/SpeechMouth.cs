using System;
using UnityEngine;

namespace QFS
{
    internal static class SpeechMouth
    {
        private static readonly FaceCaptureViseme[] Vowels = { FaceCaptureViseme.Aa, FaceCaptureViseme.E, FaceCaptureViseme.I, FaceCaptureViseme.O, FaceCaptureViseme.U };

        internal static SpeechContactKind Compose(SpeechPerformance performance, float time, SpeechStyle style, SpeechLowering lowering, float[] channels, float[] arkit)
        {
            var presentation = new SpeechPresentation();
            return Compose(performance, time, style, lowering, channels, arkit, ref presentation);
        }

        internal static SpeechContactKind Compose(SpeechPerformance performance, float time, SpeechStyle style, SpeechLowering lowering, float[] channels, float[] arkit, ref SpeechPresentation presentation, bool recorded = false, float singing = 0f, bool male = false)
        {
            var contact = performance.Sample(time, channels, presentation.Select(performance, time));
            switch (contact)
            {
                case SpeechContactKind.Bilabial:
                    Array.Clear(arkit, 0, FaceCaptureShapes.ArKitCount);
                    break;
                case SpeechContactKind.Labiodental:
                    SpeechLabiodentalTarget.Write(channels[(int)FaceCaptureViseme.FF], arkit, male);
                    break;
                default:
                    if (style.StepRate > 0) performance.Sample(Mathf.Floor(time * style.StepRate) / style.StepRate, channels);
                    float ff = channels[(int)FaceCaptureViseme.FF];
                    Shape(style, channels, male);
                    if (singing > 0f) Sing(singing, style, channels);
                    lowering.Lower(channels, arkit);
                    if (recorded && style.StepRate == 0 && style.JawLevels == 0 && style.Articulation > 0f)
                        SpeechLabiodentalTarget.Approach(ff, performance.LabiodentalAmount, arkit, male);
                    break;
            }
            return contact;
        }

        // A sung vowel opens further and rounds more than a spoken one, and stays open for as long as it is held;
        // the consonants stay as they are.
        private static void Sing(float amount, SpeechStyle style, float[] channels)
        {
            float jaw = channels[SpeechPerformance.Jaw], open = Mathf.InverseLerp(.05f, .25f, jaw);
            float voice = .8f * channels[(int)FaceCaptureViseme.RR];
            foreach (var vowel in Vowels)
            {
                voice += channels[(int)vowel];
                float rounding = vowel == FaceCaptureViseme.U ? .60f : vowel == FaceCaptureViseme.O ? .40f : .32f;
                channels[(int)vowel] *= 1f + rounding * Mathf.Min(1.25f, amount);
            }
            // Sustain the vowel on quiet tails. Soften the loudest peaks without
            // flattening them, leaving lip rounding independent of the jaw.
            float held = (.12f + .18f * amount) * Mathf.Min(1f, amount) * Mathf.Clamp01(voice / .45f);
            float target = Mathf.Max(jaw * (1f + .64f * amount * open), held * Mathf.Clamp01(style.JawAmount / .72f));
            float knee = .215f + .18f * amount;
            if (target > knee)
            {
                float excess = target - knee;
                target = Mathf.Lerp(target, knee + excess / (1f + 6f * excess), Mathf.Clamp01(amount / .55f));
            }
            channels[SpeechPerformance.Jaw] = Mathf.Min(style.MaxJaw, target);
        }

        internal static void Shape(SpeechStyle style, float[] channels, bool male = false)
        {
            float jaw = channels[SpeechPerformance.Jaw] * style.JawAmount;
            // The male mouth is wider and its jaw sculpt travels less. Give the
            // small openings more range while easing off near the style's limit.
            if (male)
            {
                jaw += .74f * jaw * (1f - Mathf.Clamp01(jaw)) * style.Articulation;
                channels[(int)FaceCaptureViseme.I] *= 1.65f;
                channels[(int)FaceCaptureViseme.E] *= 1.65f;
                channels[(int)FaceCaptureViseme.O] *= 1.32f;
                channels[(int)FaceCaptureViseme.U] *= 1.48f;
                channels[(int)FaceCaptureViseme.RR] *= 1.40f;
            }
            if (style.JawLevels > 0) jaw = Mathf.Round(Mathf.Clamp01(jaw / style.MaxJaw) * style.JawLevels) / style.JawLevels * style.MaxJaw;
            channels[SpeechPerformance.Jaw] = Mathf.Min(jaw, style.MaxJaw);
            float lips = style.LipAmount * style.Articulation;
            for (int channel = 1; channel < SpeechPerformance.Channels; channel++) channels[channel] *= lips;
        }
    }
}
