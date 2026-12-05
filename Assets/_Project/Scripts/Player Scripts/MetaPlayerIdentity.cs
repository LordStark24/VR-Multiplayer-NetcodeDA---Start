using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

// Called by ConnectionManager; this is not a component to attach to an object.
// Define TT_META_PLATFORM only for Meta Quest builds. Editor and other platforms
// use the game's existing generated name without calling the Meta SDK.
public static class MetaPlayerIdentity
{
    public static ulong MetaUserId { get; private set; }

#if TT_META_PLATFORM && UNITY_ANDROID && !UNITY_EDITOR
    private static Task<string> usernameTask;
    private static bool platformVerified;
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState()
    {
        MetaUserId = 0;
#if TT_META_PLATFORM && UNITY_ANDROID && !UNITY_EDITOR
        usernameTask = null;
        platformVerified = false;
#endif
    }

    public static Task<string> GetUsernameAsync()
    {
#if TT_META_PLATFORM && UNITY_ANDROID && !UNITY_EDITOR
        if (usernameTask == null || usernameTask.IsFaulted || usernameTask.IsCanceled)
            usernameTask = LoadUsernameAsync();
        return usernameTask;
#else
        return Task.FromResult<string>(null);
#endif
    }

#if TT_META_PLATFORM && UNITY_ANDROID && !UNITY_EDITOR
    private static async Task<string> LoadUsernameAsync()
    {
        // Entitlement errors deliberately propagate to ConnectionManager's
        // existing connection-failure handler. They are not username failures.
        if (!platformVerified)
        {
            await VerifyPlatformAsync();
            platformVerified = true;
        }

        try
        {
            var completion = new TaskCompletionSource<string>();
            Oculus.Platform.Users.GetLoggedInUser().OnComplete(message =>
            {
                if (message.IsError)
                {
                    completion.TrySetException(new InvalidOperationException(
                        "Meta username request failed: " + message.GetError().Message));
                    return;
                }

                if (message.Data == null)
                {
                    completion.TrySetResult(null);
                    return;
                }

                MetaUserId = message.Data.ID;
                // OculusID is the Meta username/alias. DisplayName is a
                // separate field and is not guaranteed by GetLoggedInUser.
                completion.TrySetResult(message.Data.OculusID);
            });

            string username = await WithTimeout(completion.Task, 8000, "username lookup");
            if (string.IsNullOrWhiteSpace(username))
            {
                Debug.LogWarning("[Meta Profile] No username returned. Using the default name. Check User Profile access in Meta Data Use Checkup.");
                return null;
            }

            return LimitUtf8(username.Trim(), 60);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Meta Profile] " + exception.Message + " Using the default name.");
            return null;
        }
    }

    private static async Task VerifyPlatformAsync()
    {
        var completion = new TaskCompletionSource<bool>();

        void CheckEntitlement()
        {
            try
            {
                Oculus.Platform.Entitlements.IsUserEntitledToApplication().OnComplete(message =>
                {
                    if (message.IsError)
                        completion.TrySetException(new InvalidOperationException(
                            "Meta entitlement verification failed: " + message.GetError().Message));
                    else
                        completion.TrySetResult(true);
                });
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }

        if (Oculus.Platform.Core.IsInitialized())
        {
            CheckEntitlement();
        }
        else
        {
            // Uses the Meta Quest App ID in Meta Platform Settings.
            Oculus.Platform.Core.AsyncInitialize().OnComplete(message =>
            {
                if (message.IsError)
                    completion.TrySetException(new InvalidOperationException(
                        "Meta Platform initialization failed: " + message.GetError().Message));
                else
                    CheckEntitlement();
            });
        }

        await WithTimeout(completion.Task, 8000, "initialization/entitlement verification");
    }

    private static async Task<T> WithTimeout<T>(Task<T> operation, int milliseconds, string label)
    {
        // Observe a possible late fault after the timeout; late callbacks never
        // change the selected name or start a multiplayer connection.
        _ = operation.ContinueWith(task => { _ = task.Exception; },
            TaskContinuationOptions.OnlyOnFaulted);
        if (await Task.WhenAny(operation, Task.Delay(milliseconds)) != operation)
            throw new TimeoutException("Meta " + label + " timed out.");
        return await operation;
    }

    private static string LimitUtf8(string value, int maxBytes)
    {
        int index = 0;
        int byteCount = 0;
        while (index < value.Length)
        {
            int chars = char.IsHighSurrogate(value[index]) &&
                index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]) ? 2 : 1;
            int bytes = Encoding.UTF8.GetByteCount(value.Substring(index, chars));
            if (byteCount + bytes > maxBytes) break;
            byteCount += bytes;
            index += chars;
        }
        return value.Substring(0, index);
    }
#endif
}
