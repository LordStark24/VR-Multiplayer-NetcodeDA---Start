using System.Collections;
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public class SceneMusicPlaylist : MonoBehaviour
{
    [SerializeField] private AudioClip[] tracks;
    [SerializeField] private bool shuffle = true;
    [SerializeField] private bool waitForMatchStart;
    [SerializeField] private MansionMatchController matchController;

    [SerializeField, Min(0f)] private float fadeInSeconds = 2f;

    private AudioSource musicSource;
    private float trackVolume;
    private bool applicationPaused;

    private void Awake()
    {
        musicSource = GetComponent<AudioSource>();
        trackVolume = musicSource.volume;
        musicSource.playOnAwake = false;
        musicSource.loop = false;
        musicSource.spatialBlend = 0f;
    }

    private void OnEnable()
    {
        StartCoroutine(PlayPlaylist());
    }

    private IEnumerator PlayPlaylist()
    {
        // Collect valid entries so an empty playlist cannot spin indefinitely.
        var validTracks = new System.Collections.Generic.List<AudioClip>();
        if (tracks != null)
            foreach (var track in tracks)
                if (track != null && !validTracks.Contains(track))
                    validTracks.Add(track);

        if (validTracks.Count == 0)
        {
            Debug.LogWarning("[Music] Assign at least one playlist track.", this);
            yield break;
        }

        if (waitForMatchStart)
        {
            if (matchController == null)
            {
                Debug.LogWarning("[Music] Assign the arena Match Controller when Wait For Match Start is enabled.", this);
                yield break;
            }

            // Use the network match phase rather than a separate local delay.
            while (matchController != null &&
                (!matchController.IsSpawned ||
                 matchController.CurrentPhase != MansionMatchController.MatchPhase.Playing))
            {
                yield return null;
            }

            if (matchController == null)
                yield break;
        }

        int index = 0;
        bool initialTrack = true;
        AudioClip previousTrack = null;
        while (true)
        {
            yield return new WaitUntil(() => !applicationPaused);
            if (shuffle && index == 0)
                ShuffleTracks(validTracks, previousTrack);

            musicSource.clip = validTracks[index];
            previousTrack = musicSource.clip;
            musicSource.volume = initialTrack && fadeInSeconds > 0f ? 0f : trackVolume;
            musicSource.Play();
            yield return null;
            if (initialTrack)
            {
                yield return FadeIn();
                initialTrack = false;
            }
            yield return new WaitWhile(() =>
                applicationPaused || AudioListener.pause || musicSource.isPlaying);
            index = (index + 1) % validTracks.Count;
        }
    }

    private IEnumerator FadeIn()
    {
        float duration = Mathf.Max(0f, fadeInSeconds);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (applicationPaused || AudioListener.pause)
            {
                yield return null;
                continue;
            }

            if (!musicSource.isPlaying)
                yield break;

            elapsed += Time.unscaledDeltaTime;
            musicSource.volume = Mathf.Lerp(0f, trackVolume,
                Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration)));
            yield return null;
        }

        musicSource.volume = trackVolume;
    }

    private static void ShuffleTracks(
        System.Collections.Generic.List<AudioClip> playlist, AudioClip previousTrack)
    {
        for (int i = playlist.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            AudioClip temp = playlist[i];
            playlist[i] = playlist[j];
            playlist[j] = temp;
        }

        // Avoid repeating the last song at the start of the next cycle.
        if (playlist.Count > 1 && playlist[0] == previousTrack)
        {
            int j = Random.Range(1, playlist.Count);
            AudioClip temp = playlist[0];
            playlist[0] = playlist[j];
            playlist[j] = temp;
        }
    }

    // This is an explicit interrupted-match stop, not a fade between songs.
    public void FadeOutForInterruptedMatch(float duration = 2f)
    {
        if (!waitForMatchStart || musicSource == null)
            return;
        StopAllCoroutines();
        StartCoroutine(FadeOutAndStop(Mathf.Max(0f, duration)));
    }

    private IEnumerator FadeOutAndStop(float duration)
    {
        float initialVolume = musicSource.volume;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            musicSource.volume = Mathf.Lerp(initialVolume, 0f,
                Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration)));
            yield return null;
        }
        musicSource.Stop();
        musicSource.volume = trackVolume;
    }

    private void OnApplicationPause(bool paused)
    {
        applicationPaused = paused;
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        if (musicSource != null)
        {
            musicSource.Stop();
            musicSource.volume = trackVolume;
        }
    }
}
