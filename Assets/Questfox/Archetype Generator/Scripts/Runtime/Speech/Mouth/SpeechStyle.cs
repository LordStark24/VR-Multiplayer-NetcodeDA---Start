using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Speech Style", fileName = "Speech Style")]
    public sealed class SpeechStyle : ScriptableObject
    {
        [Header("Timing (applies to the next line)")]
        [Min(.1f)] public float Rate = 1f;
        [Min(1f)] public float SpeedLimit = 5.6f;
        [Min(0f)] public float ClosureHold = 1f / 24f;
        [Range(0f, 1f)] public float LabiodentalAmount = 1f;
        [Range(0f, 1f)] public float Variety = .3f;

        [Header("Look (applies every frame)")]
        [Range(0f, 2f)] public float JawAmount = .72f;
        [Range(0f, 2f)] public float LipAmount = .62f;
        [Range(0f, 1f)] public float Articulation = 1f;
        [Range(0, 30)] public int StepRate;
        [Range(0, 8)] public int JawLevels;
        [Range(.1f, 1f)] public float MaxJaw = .8f;

        public static SpeechStyle Create(SpeechStylePreset preset)
        {
            var style = CreateInstance<SpeechStyle>();
            style.name = preset.ToString();
            switch (preset)
            {
                case SpeechStylePreset.Soft:
                    style.JawAmount = .6f;
                    style.LipAmount = .6f;
                    style.Articulation = .7f;
                    style.SpeedLimit = 9f;
                    break;
                case SpeechStylePreset.Cartoon:
                    style.JawAmount = 1.4f;
                    style.LipAmount = 1.2f;
                    style.SpeedLimit = 16f;
                    break;
                case SpeechStylePreset.Anime:
                    style.SpeedLimit = 12f;
                    style.JawAmount = 1f;
                    style.LipAmount = 1f;
                    style.Articulation = 0f;
                    style.StepRate = 8;
                    style.JawLevels = 2;
                    break;
                case SpeechStylePreset.Mumble:
                    style.SpeedLimit = 12f;
                    style.JawAmount = .35f;
                    style.LipAmount = .3f;
                    style.Rate = .9f;
                    break;
            }
            return style;
        }

        public void CopyFrom(SpeechStyle other) => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(other), this);

        public void Blend(SpeechStyle from, SpeechStyle to, float amount)
        {
            float t = Mathf.Clamp01(amount);
            var discrete = t < .5f ? from : to;
            Rate = Mathf.Lerp(from.Rate, to.Rate, t);
            SpeedLimit = Mathf.Lerp(from.SpeedLimit, to.SpeedLimit, t);
            ClosureHold = Mathf.Lerp(from.ClosureHold, to.ClosureHold, t);
            LabiodentalAmount = Mathf.Lerp(from.LabiodentalAmount, to.LabiodentalAmount, t);
            Variety = Mathf.Lerp(from.Variety, to.Variety, t);
            JawAmount = Mathf.Lerp(from.JawAmount, to.JawAmount, t);
            LipAmount = Mathf.Lerp(from.LipAmount, to.LipAmount, t);
            Articulation = Mathf.Lerp(from.Articulation, to.Articulation, t);
            MaxJaw = Mathf.Lerp(from.MaxJaw, to.MaxJaw, t);
            StepRate = discrete.StepRate;
            JawLevels = discrete.JawLevels;
        }
    }
}
