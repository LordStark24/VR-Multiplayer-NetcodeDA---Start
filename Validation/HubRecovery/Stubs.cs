// Test doubles for the audited public APIs in MPS 2.5.1 / NGO 3.2.1.
// These tests exercise application control flow, not Unity/Quest or real services.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine
{
    public class Object
    {
        public static readonly Dictionary<Type, object> Objects = new();
        public static T FindFirstObjectByType<T>() where T : class => Objects.TryGetValue(typeof(T), out var v) ? (T)v : null;
        public static T[] FindObjectsByType<T>(FindObjectsSortMode mode) => Array.Empty<T>();
        public static implicit operator bool(Object value) => value is not null;
        public string name = "TestObject";
    }
    public class MonoBehaviour : Object
    {
        public bool isActiveAndEnabled = true;
        public Transform transform = new();
        public CancellationToken destroyCancellationToken => CancellationToken.None;
        public T GetComponent<T>() where T : class => FindFirstObjectByType<T>();
        public int GetEntityId() => 1;
    }
    public class Transform
    {
        public Transform root => this;
        public Vector3 position;
        public Quaternion rotation;
        public void SetPositionAndRotation(Vector3 p, Quaternion r) { position = p; rotation = r; }
    }
    public struct Quaternion { }
    public struct Vector3
    {
        public float x, y, z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new();
    }
    public static class Application
    {
        public static bool isPlaying = true, isFocused = true;
        public static string version = "0.2.9", cloudProjectId = "test", dataPath = "/test/Assets";
        public static CancellationToken exitCancellationToken => CancellationToken.None;
        public static bool CanStreamedLevelBeLoaded(string name) => true;
        public static void Quit() { }
    }
    public static class Time
    {
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static float realtimeSinceStartup => (float)Clock.Elapsed.TotalSeconds;
    }
    public static class Mathf
    {
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Min(float a, float b) => Math.Min(a, b);
        public static int Clamp(int x, int a, int b) => Math.Clamp(x, a, b);
    }
    public static class Random { public static int Range(int a, int b) => a; }
    public static class Debug
    {
        public static readonly List<string> Messages = new();
        public static void Log(object o) { lock (Messages) Messages.Add(o.ToString()); }
        public static void Log(object o, object context) => Log(o);
        public static void LogWarning(object o) => Log(o);
        public static void LogError(object o) => Log(o);
        public static void LogException(Exception e) => Log(e);
    }
    public enum FindObjectsSortMode { None }
    public class GameObject : Object { public void SetActive(bool value) { } }
    public class RequireComponent : Attribute { public RequireComponent(Type t) { } }
    public class SerializeField : Attribute { }
    public class Header : Attribute { public Header(string s) { } }
    public class Tooltip : Attribute { public Tooltip(string s) { } }
    public class RangeAttribute : Attribute { public RangeAttribute(int a, int b) { } }
    public class Min : Attribute { public Min(float a) { } }
    public class ContextMenu : Attribute { public ContextMenu(string s) { } }
}
namespace UnityEditor { public static class EditorApplication { public static bool isPlaying; } }
namespace UnityEngine.Events
{
    public class UnityEvent<T>
    {
        private event Action<T> Event;
        public void Invoke(T v) => Event?.Invoke(v);
        public void AddListener(Action<T> action) => Event += action;
        public void RemoveListener(Action<T> action) => Event -= action;
    }
    public class UnityEvent
    {
        public void AddListener(Action a) { }
        public void RemoveListener(Action a) { }
    }
}
namespace UnityEngine.UI
{
    public class Button
    {
        public bool interactable;
        public UnityEngine.Events.UnityEvent onClick = new();
        public T GetComponentInChildren<T>(bool inactive) where T : new() => new();
    }
}
namespace TMPro { public class TMP_Text { public string text; } }
namespace UnityEngine.SceneManagement
{
    public enum LoadSceneMode { Single }
    public struct Scene { public string name; }
    public class AsyncOperation { public bool isDone = true; }
    public static class SceneManager
    {
        public static string ActiveScene = "Start Scene";
        public static Scene GetActiveScene() => new() { name = ActiveScene };
        public static AsyncOperation LoadSceneAsync(string name, LoadSceneMode mode)
        { ActiveScene = name; return new(); }
    }
}
namespace Unity.Netcode
{
    public class NetworkObject { public bool IsSpawned = true; }
    public class NetworkClient { public NetworkObject PlayerObject; }
    public class NetworkConfig { public object NetworkTransport = new(); }
    public class NetworkManager : UnityEngine.MonoBehaviour
    {
        public static NetworkManager Singleton;
        public bool IsListening, IsConnectedClient, IsClient, ShutdownInProgress;
        public int ShutdownCalls;
        public NetworkConfig NetworkConfig = new();
        public NetworkClient LocalClient;
        public void Shutdown()
        { ShutdownCalls++; IsListening = IsConnectedClient = IsClient = ShutdownInProgress = false; LocalClient = null; }
    }
}
namespace Unity.Services.Core
{
    public enum ServicesInitializationState { Uninitialized, Initializing, Initialized }
    public class InitializationOptions { public void SetProfile(string s) { } }
    public static class UnityServices
    {
        public static ServicesInitializationState State;
        public static Task InitializeAsync(InitializationOptions options)
        { State = ServicesInitializationState.Initialized; return Task.CompletedTask; }
    }
}
namespace Unity.Services.Core.Environments
{
    public static class Extensions
    { public static void SetEnvironmentName(this Unity.Services.Core.InitializationOptions o, string name) { } }
}
namespace Unity.Services.Authentication
{
    public class AuthenticationService
    {
        public static AuthenticationService Instance = new();
        public bool IsSignedIn, IsAuthorized;
        public string PlayerId = "same-player";
        public int SignOutCalls, SignInCalls;
        public void SignOut() { SignOutCalls++; IsSignedIn = IsAuthorized = false; }
        public Task SignInAnonymouslyAsync()
        { SignInCalls++; IsSignedIn = IsAuthorized = true; return Task.CompletedTask; }
    }
}
namespace Unity.Services.Multiplayer
{
    public enum SessionError
    {
        Unknown, NotAuthorized, Forbidden, RateLimitExceeded, NetworkManagerNotInitialized,
        InvalidNetworkConfig, InvalidCreateSessionOptions, InvalidParameter, MissingAssembly,
        TransportComponentMissing, TransportInvalid, SessionTypeAlreadyExists, NotInLobby,
        SessionNotFound, NetworkManagerStartFailed, SessionDeleted
    }
    public class SessionException : Exception
    {
        public SessionError Error { get; }
        public SessionException(string message, SessionError error, Exception innerException = null) : base(message, innerException) { Error = error; }
    }
    public enum VisibilityPropertyOptions { Public, Member, Private }
    public enum PropertyIndex { String1, String2, String3 }
    public class SessionProperty
    {
        public string Value;
        public PropertyIndex Index;
        public SessionProperty(string value, VisibilityPropertyOptions visibility, PropertyIndex index = default) { Value = value; Index = index; }
    }
    public class PlayerProperty { public PlayerProperty(string s, VisibilityPropertyOptions visibility) { } }
    public class Player
    { public string Id = "same-player"; public void SetProperty(string key, PlayerProperty value) { } }
    public enum SessionState { Connected, Disconnected, Deleted }
    public interface ISession
    {
        string Id { get; }
        bool IsHost { get; }
        bool IsMember { get; }
        int MaxPlayers { get; }
        int PlayerCount { get; }
        SessionState State { get; }
        IReadOnlyList<Player> Players { get; }
        Player CurrentPlayer { get; }
        Task LeaveAsync();
        Task SaveCurrentPlayerDataAsync();
    }
    public interface IHostSession : ISession { }
    public interface ISessionInfo
    {
        string Id { get; }
        string Name { get; }
        int AvailableSlots { get; }
        int MaxPlayers { get; }
        bool IsLocked { get; }
        bool HasPassword { get; }
        DateTime Created { get; }
        IReadOnlyDictionary<string, SessionProperty> Properties { get; }
    }
    public class SessionOptions
    {
        public string Name;
        public int MaxPlayers;
        public bool IsPrivate;
        public Dictionary<string, SessionProperty> SessionProperties;
    }
    public static class Extensions
    { public static SessionOptions WithDistributedAuthorityNetwork(this SessionOptions o) => o; }
    public class JoinSessionOptions { }
    public class ReconnectSessionOptions { }
    public enum FilterField { StringIndex1, StringIndex2, StringIndex3, AvailableSlots, IsLocked, HasPassword }
    public enum FilterOperation { Equal, Greater }
    public class FilterOption
    {
        public FilterField Field;
        public string Value;
        public FilterOperation Operation;
        public FilterOption(FilterField field, string value, FilterOperation operation) { Field = field; Value = value; Operation = operation; }
    }
    public enum SortOrder { Ascending, Descending }
    public enum SortField { AvailableSlots, CreationTime }
    public class SortOption { public SortOption(SortOrder order, SortField field) { } }
    public class QuerySessionsOptions
    {
        public int Count;
        public string ContinuationToken;
        public List<FilterOption> FilterOptions;
        public List<SortOption> SortOptions;
    }
    public class QuerySessionsResults
    {
        public string ContinuationToken;
        public IList<ISessionInfo> Sessions = new List<ISessionInfo>();
    }
    public interface IMultiplayerService
    {
        Task<QuerySessionsResults> QuerySessionsAsync(QuerySessionsOptions options, CancellationToken token);
        Task<List<string>> GetJoinedSessionIdsAsync();
        Task<ISession> ReconnectToSessionAsync(string id, ReconnectSessionOptions options, CancellationToken token);
        Task<ISession> JoinSessionByIdAsync(string id, JoinSessionOptions options, CancellationToken token);
        Task<ISession> CreateOrJoinSessionAsync(string id, SessionOptions options, CancellationToken token);
        Task<IHostSession> CreateSessionAsync(SessionOptions options, CancellationToken token);
    }
    public static class MultiplayerService { public static IMultiplayerService Instance; }
}
public class GameVoiceChat
{
    public Task JoinSessionAsync(string id, string name) => Task.CompletedTask;
    public Task LeaveSessionAsync() => Task.CompletedTask;
}
public class ArenaStartPresentation
{
    public int Failed, Completed;
    public void BeginSocialHub() { }
    public void BeginArena() { }
    public void BeginReturn() { }
    public void CompleteSocialHub() { Completed++; }
    public void ShowFailure() { Failed++; }
    public void SetHubConnectionStatus(string s) { }
}
public static class MetaPlayerIdentity { public static Task<string> GetUsernameAsync() => Task.FromResult("Test Name"); }
public static class PlayerDisplayName { public static string Resolve(string id, object v) => "Default"; }
public static class CloudPlayerProgression { public static Task LoadOnceAsync() => Task.CompletedTask; }
public class MansionTravelManager { public bool IsPreparing; public void StartMansion() { } }
public class MansionMatchController
{
    public string name, CurrentPhase;
    public bool IsSpawned, IsOwner;
    public ulong NetworkObjectId, OwnerClientId;
}
public class VRRigReferences : UnityEngine.MonoBehaviour
{
    public static VRRigReferences Instance = new();
    public UnityEngine.Transform head = new();
}
public class SocialHubReturnPoint : UnityEngine.MonoBehaviour { }
public class MansionSpawnPoints { public UnityEngine.Transform[] spawnPoints = { new() }; }
