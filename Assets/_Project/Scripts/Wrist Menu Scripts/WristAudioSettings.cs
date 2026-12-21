using System.Collections;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;

// Attach to the local VR Player root, not the network avatar.
public class WristAudioSettings : MonoBehaviour
{
    [SerializeField] private AudioMixer audioMixer;
    [SerializeField] private Toggle muteMicrophone;
    [SerializeField] private Slider voiceVolume;
    [SerializeField] private Slider effectsVolume;
    [SerializeField] private Slider musicVolume;

    private const string Prefix = "TripleThreat.Audio.";
    private GameVoiceChat voice;
    private bool muted;
    private float voiceLevel;
    private float effectsLevel;
    private float musicLevel;

    private void Start()
    {
        muted = PlayerPrefs.GetInt(Prefix + "Muted", 0) != 0;
        voiceLevel = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "Voice", 1f));
        effectsLevel = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "Effects", 0.5f));
        musicLevel = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "Music", 0.2f));

        if (muteMicrophone != null)
        {
            muteMicrophone.SetIsOnWithoutNotify(muted);
            muteMicrophone.onValueChanged.AddListener(SetMuted);
        }
        BindSlider(voiceVolume, voiceLevel, SetVoice);
        BindSlider(effectsVolume, effectsLevel, SetEffects);
        BindSlider(musicVolume, musicLevel, SetMusic);
        ApplyMixer("EffectsVolume", effectsLevel);
        ApplyMixer("MusicVolume", musicLevel);
        StartCoroutine(FindVoice());
    }

    private static void BindSlider(Slider slider, float value,
        UnityEngine.Events.UnityAction<float> callback)
    {
        if (slider == null) return;
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.SetValueWithoutNotify(value);
        slider.onValueChanged.AddListener(callback);
    }

    private IEnumerator FindVoice()
    {
        var interval = new WaitForSecondsRealtime(0.5f);
        while (true)
        {
            if (voice == null)
            {
                voice = FindAnyObjectByType<GameVoiceChat>();
                if (voice != null)
                {
                    voice.SetMicrophoneMuted(muted);
                    voice.SetListeningVolume(voiceLevel);
                }
            }
            yield return interval;
        }
    }

    private void SetMuted(bool value)
    {
        muted = value;
        PlayerPrefs.SetInt(Prefix + "Muted", value ? 1 : 0);
        if (voice != null) voice.SetMicrophoneMuted(value);
    }

    private void SetVoice(float value)
    {
        voiceLevel = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(Prefix + "Voice", voiceLevel);
        if (voice != null) voice.SetListeningVolume(voiceLevel);
    }

    private void SetEffects(float value)
    {
        effectsLevel = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(Prefix + "Effects", effectsLevel);
        ApplyMixer("EffectsVolume", effectsLevel);
    }

    private void SetMusic(float value)
    {
        musicLevel = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(Prefix + "Music", musicLevel);
        ApplyMixer("MusicVolume", musicLevel);
    }

    private void ApplyMixer(string parameter, float value)
    {
        if (audioMixer == null) return;

        value = Mathf.Clamp01(value);

        float maximumDb = parameter == "MusicVolume"
            ? -10f
            : -4f;

        float decibels = value <= 0f
            ? -80f
            : Mathf.Max(
                -80f,
                Mathf.Log10(value) * 20f + maximumDb
            );

        if (!audioMixer.SetFloat(parameter, decibels))
        {
            Debug.LogWarning(
                $"[Audio Settings] Expose and name the mixer parameter '{parameter}'.",
                this);
        }
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) PlayerPrefs.Save();
    }

    private void OnDestroy()
    {
        if (muteMicrophone != null) muteMicrophone.onValueChanged.RemoveListener(SetMuted);
        if (voiceVolume != null) voiceVolume.onValueChanged.RemoveListener(SetVoice);
        if (effectsVolume != null) effectsVolume.onValueChanged.RemoveListener(SetEffects);
        if (musicVolume != null) musicVolume.onValueChanged.RemoveListener(SetMusic);
        PlayerPrefs.Save();
    }
}
