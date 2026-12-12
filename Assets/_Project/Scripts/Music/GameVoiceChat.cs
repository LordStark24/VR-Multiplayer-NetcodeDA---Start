using System;
using System.Threading;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Vivox;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

// Put this on the same persistent GameObject as ConnectionManager.
public class GameVoiceChat : MonoBehaviour
{
    private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    private bool initialized;
    private bool loggedIn;
    private bool microphoneMuted;
    private float listeningVolume = 1f;
    private string joinedChannel;
    private int requestVersion;

    public async Task JoinSessionAsync(string sessionId, string displayName)
    {
        if (ConnectionManager.ActiveServicesEnvironment == "dev")
            return;

        int version = ++requestVersion;
        await gate.WaitAsync();
        try
        {
            if (this == null || !Application.isPlaying ||
                version != requestVersion || string.IsNullOrEmpty(sessionId))
                return;

            if (!AuthenticationService.Instance.IsSignedIn)
                throw new InvalidOperationException("Unity Authentication must finish before voice login.");

            if (!await RequestAudioPermissionsAsync())
            {
                Debug.LogWarning("[Voice] Microphone permission was not granted. Voice was not joined.");
                return;
            }

            if (this == null || !Application.isPlaying || version != requestVersion)
                return;

            if (!initialized)
            {
                await VivoxService.Instance.InitializeAsync();
                initialized = true;
            }

            if (!loggedIn)
            {
                await VivoxService.Instance.LoginAsync(new LoginOptions
                {
                    DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Player" : displayName
                });
                loggedIn = true;
            }

            if (this == null || !Application.isPlaying || version != requestVersion)
                return;

            string channel = "ttvr_" + sessionId;
            if (joinedChannel == channel)
                return;

            await LeaveCurrentChannelAsync();
            await VivoxService.Instance.JoinGroupChannelAsync(channel, ChatCapability.AudioOnly);
            joinedChannel = channel;

            // A leave request might have arrived while the join was pending.
            if (version != requestVersion)
            {
                await LeaveCurrentChannelAsync();
                return;
            }

            ApplyListeningVolume();
            await ApplyMicrophoneMuteAsync();
            Debug.Log($"[Voice] Joined session channel: {channel}");
        }
        catch (Exception exception)
        {
            // Voice failure must not fail the multiplayer connection.
            Debug.LogWarning($"[Voice] Could not join voice: {exception.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task LeaveSessionAsync()
    {
        ++requestVersion;
        await gate.WaitAsync();
        try
        {
            await LeaveCurrentChannelAsync();
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[Voice] Could not leave voice: {exception.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task LeaveCurrentChannelAsync()
    {
        if (!loggedIn || string.IsNullOrEmpty(joinedChannel))
            return;

        await VivoxService.Instance.LeaveChannelAsync(joinedChannel);
        Debug.Log($"[Voice] Left session channel: {joinedChannel}");
        joinedChannel = null;
    }

    // Suitable for a UI Toggle's On Value Changed (bool) event.
    public async void SetMicrophoneMuted(bool muted)
    {
        microphoneMuted = muted;
        await gate.WaitAsync();
        try
        {
            await ApplyMicrophoneMuteAsync();
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[Voice] Could not change microphone mute: {exception.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    // 0 = muted, 1 = normal voice volume. Applied again after joining.
    public void SetListeningVolume(float value)
    {
        listeningVolume = Mathf.Clamp01(value);
        ApplyListeningVolume();
    }

    private void ApplyListeningVolume()
    {
        if (!loggedIn)
            return;

        try
        {
            if (listeningVolume <= 0f)
            {
                VivoxService.Instance.MuteOutputDevice();
                return;
            }

            float decibels = Mathf.Clamp(20f * Mathf.Log10(listeningVolume), -50f, 0f);
            VivoxService.Instance.SetOutputDeviceVolume(Mathf.RoundToInt(decibels));
            VivoxService.Instance.UnmuteOutputDevice();
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[Voice] Could not change listening volume: {exception.Message}");
        }
    }

    private Task ApplyMicrophoneMuteAsync()
    {
        if (!loggedIn || string.IsNullOrEmpty(joinedChannel))
            return Task.CompletedTask;

        return VivoxService.Instance.SetChannelTransmissionModeAsync(
            microphoneMuted ? TransmissionMode.None : TransmissionMode.Single,
            joinedChannel);
    }

    private async Task<bool> RequestAudioPermissionsAsync()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!await RequestPermissionAsync(Permission.Microphone))
            return false;

        using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
        {
            if (version.GetStatic<int>("SDK_INT") >= 31)
            {
                if (!await RequestPermissionAsync("android.permission.BLUETOOTH_CONNECT"))
                    return false;
            }
        }
#else
        await Task.CompletedTask;
#endif
        return true;
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private async Task<bool> RequestPermissionAsync(string permission)
    {
        if (Permission.HasUserAuthorizedPermission(permission))
            return true;

        var result = new TaskCompletionSource<bool>();
        var callbacks = new PermissionCallbacks();
        callbacks.PermissionGranted += _ => result.TrySetResult(true);
        callbacks.PermissionDenied += _ => result.TrySetResult(false);
        callbacks.PermissionDeniedAndDontAskAgain += _ => result.TrySetResult(false);
        Permission.RequestUserPermission(permission, callbacks);

        await Task.WhenAny(result.Task, Task.Delay(60000));
        return Permission.HasUserAuthorizedPermission(permission);
    }
#endif
}
