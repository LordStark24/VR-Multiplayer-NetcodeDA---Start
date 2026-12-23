# Social Hub connection recovery

These changes are based on `upgrade/unity-6.7` at commit `4777c29d6bf99d50c82a4f261f1df49e49e70bfe` and the matching ConnectionManager pasted on December 23, 2026. They use the existing Multiplayer Services 2.5.1 and NGO 3.2.1 APIs. No package upgrade, cloud deployment, environment switch, scene replacement or player-data migration is included.

## Apply in Unity

1. Save and commit your current Unity work, including any local avatar/Final IK work, before switching branches or merging this change. Do not discard it.
2. Apply the runtime files together:
   - Replace `Assets/_Project/Scripts/Network Scripts/ConnectionManager.cs`.
   - Add `Assets/_Project/Scripts/Network Scripts/ConnectionManager.Hub.cs` and its `.meta` file beside it.
   - Replace `Assets/_Project/Scripts/Network Scripts/networkUI.cs`.
   - Replace `Assets/_Project/Scripts/Player Scripts/ArenaStartPresentation.cs`.
3. Keep the existing ConnectionManager component and its original `.meta` file. The new file is another part of the same class; do not add another component to a GameObject.
4. Wait for Unity to compile. Fix any compile errors before entering Play Mode. This workspace cannot run Unity or build/install a Quest application.
5. In Start Scene, select the persistent GameObject containing ConnectionManager. Its **Max Player** field controls Social Hubs only. Keep the existing 10-player value for the first recovery tests. Arena capacity remains 10 independently.
6. Confirm test clients use the same Unity Services environment and `Application.version`. Existing environment selection is retained: Editor or `TT_TEST_ENV` uses dev; other builds use production. Do not change the Alpha environment as part of this patch.
7. Check Unity Dashboard Service Usage and billing/service enablement for the active environment; these account settings have not been verified from this workspace.
8. After the checks below pass on Quest, test a hub capacity of 20 with real devices before choosing it for release. Capacity 30 is supported as a setting but has not been performance-tested.

Existing installed builds use the old fixed hub. New clients only discover hubs tagged with the new routing protocol and matching application version. Distribute the tested update to all Alpha participants together. This is discovery compatibility filtering, not a replacement for platform update enforcement or server-side access validation.

## Connection behavior

- Startup, retry, unexpected hub disconnection and return from an arena share one hub discovery/join implementation.
- Public hub queries distinguish hubs from arenas and filter network protocol, app version, free slots, locking and password protection. Directory pages are paced; the search collects at most 300 candidates and prefers the most populated compatible rooms among those results.
- The client tries up to three initial candidates, excluding failed candidates locally for 60 seconds. When time permits it rechecks the directory and tries one newly available candidate before creating one new hub. A directory error is never interpreted as an empty directory. A transient directory error receives one paced retry.
- A cached remote membership can use reconnect. If that membership no longer exists, the client tries a normal join of the same destination. A full/deleted/failed hub can fall back to another candidate. Authorization/configuration errors stop the search; throttled joins receive one short backoff/retry.
- Hub creation uses a service-generated ID. Simultaneous clients can still create separate hubs after the same empty search; the recheck reduces this race but does not provide an atomic global room allocator. Subsequent arrivals prefer populated hubs. Do not automatically move already-connected players just to merge rooms.
- A session handle is not readiness. A hub is revealed only after NGO connects and the local network player spawns. The UI cannot start an arena using an unready session.
- Arena travel keeps the group's coordinated destination ID. Joining an existing arena never creates a replacement arena.
- Leaving an expired/deleted session cannot skip local NGO shutdown. Voice and progression loading do not gate multiplayer readiness. Expired Unity authentication is refreshed while retaining the cached session token/player identity.
- Normal end-of-match acknowledgement tolerates a session disappearing during departure instead of reporting that expected race as an unhandled connection error.
- One automatic recovery starts after an unexpected hub disconnection while the application is focused. A failed recovery shows manual retry instead of looping indefinitely. Arena disconnection continues through the existing interrupted-match return flow.

## Timing and pending operations

Default settings: a 35-second hub-flow budget, a 12-second network attempt, a 5-second directory operation and a 5-second session-leave/local-stop allowance. Cleanup can add time beyond the hub-flow budget. These are cancellation/recovery settings, not measured Quest connection-time guarantees.

Cancellation is passed into the actual SDK calls. Some underlying service work and `ISession.LeaveAsync` can take longer to finish. After a visible timeout, the manager retains exclusive ownership until that operation settles. A late returned session is left and its network is stopped; a second join cannot race it. Retry is unavailable while that cleanup remains pending. If the SDK cannot release a registered session, a restart can still be required; the patch does not claim that service outages or every SDK failure are recoverable in-process.

## Quest acceptance checks before release

| Check | Expected outcome |
| --- | --- |
| Cold launch, no existing hub | Creates one tagged hub; local avatar appears; no duplicate connection attempt. Record stage timings. |
| Two clients with the same version/environment | Second client joins the populated compatible hub; both see one another. |
| Overflow, temporarily use Max Player = 2 | Third client enters another hub. Restore the intended capacity after the test. |
| Space reopens in an existing hub | A new arrival prefers that populated room rather than opening another. Existing connected players stay put. |
| Two clients launch into an empty directory together | They can converge, or briefly create separate rooms; neither gets trapped or starts overlapping network operations. |
| Repeated A / Retry presses during connection | Only one attempt runs. |
| Wi-Fi disabled during joining, then restored | The attempt fails within its configured waiting policy; late work is retired; retry works once cleanup settles. |
| Wi-Fi interrupted in an established hub | One controlled recovery occurs after connectivity returns; otherwise a usable retry screen appears. |
| Quest sleep/resume | No duplicate local rig/NetworkManager, player identity preserved, hub loss handled on focus. |
| Leave a hub for an arena with two players | Both enter the same exact arena; readiness and match start still work. |
| Join a running public arena from a different hub | Correct arena appears in the browser; new hub IDs do not block arena joining. |
| Normal match end and interrupted exit | Return uses discovery; queued progression survives; cloud failures do not hold the match open. |
| App restart after an unsuccessful join | Cached identity/XP preserved; stale membership does not trap reconnect. |
| Old version or other environment present | New clients do not discover those hubs/arenas through the new filters. |
| Capacity 20, real avatars and voice | Measure Quest frame time, memory, network throughput and voice before adopting the larger capacity. |

Capture `[Connection Stage]`, `[Hub Recovery]`, `[Hub Ready]`, `[Hub Failed]` and the first preceding NGO/transport error for any failure. Do not reset player credentials or delete progression to test reconnection.

## Automated application checks

Run from the repository root with .NET SDK 8:

```sh
dotnet run --project Validation/HubRecovery/HubRecovery.csproj -- .
```

This compiles the real ConnectionManager and network UI against narrow API test doubles, parses all changed runtime scripts as C# 9, and runs behavioral checks for selection, overflow races, pagination, transient errors, cancellation, late success, failed/slow cleanup, authentication refresh, arena routing and hub return. The doubles were checked against the downloaded MPS 2.5.1 / NGO 3.2.1 source API. They cannot validate Unity serialization, real service behavior, IL2CPP, headset performance or actual transport connectivity. Do not treat these results as a passed Unity/Quest build.

Friends/party coordination, new local scenes, solo play, store and avatar-system changes are outside this patch.
