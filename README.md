# UnityRealtimeNetworkService

The network code shared by James Veug's multiplayer mods for Unity games (BepInEx plugins): the transports, their contracts, and the framework for rooms, players and packets. It knows no game. Each mod carries this repository as a git submodule and compiles it against its own game.

Used by: the Tales of the Shire mod (`TOTS_MULTIPLAYER`) and the Against the Storm mod (`ATS_MULTIPLAYER`).

## What is here

| Folder | What | Built as |
|---|---|---|
| `RealtimeService/` | The transport-agnostic contracts: `IRealtimeLayer`, `IPlayer`, `IRoom`, the listener interfaces, `Packet`, `PacketCodes`, `Authority`, `Result`, an in-memory `MockRealtimeService`. `Online/Attributes_Fascade/` stubs Unity-editor attributes so ported code compiles. | `RealtimeService.dll` (C# 7.3) |
| `HostRelayLayer/` | `HostRelayService`: the abstract `IRealtimeLayer` of transports with no server of their own. The host hands out actor IDs, keeps the player list and forwards packets between clients; a transport supplies only its connections and how a room is found. | `HostRelayLayer.dll` (C# 7.3) |
| `DirectServiceLayer/` | `DirectService`: the relay over UDP with LiteNetLib 1.3.1 (MIT, NuGet). No service: the host listens on a port, a room is named and joined by the host's address. | `DirectServiceLayer.dll` + `LiteNetLib.dll` (C# 7.3) |
| `SteamworksNetLayer/` | `SteamService`: the relay over Steam on Steamworks.NET (`com.rlabrecque.steamworks.net`), for a game that ships it and starts Steam itself. A room is a public Steam lobby holding the room's name, the host's Steam ID and the relay protocol's version, found by a lobby search; the games talk over `ISteamNetworkingSockets` by Steam ID (Steam's relay: no address, no open port). Also `IFriendInvites` (rich presence `+connect_lobby`, the overlay's invite dialog, invites, Join Game and a start by Steam) and `IRoomBrowser` (listed lobbies). The mod sets `SteamService.SteamStarted` (whether its game has Steam running: never asked of Steamworks.NET itself) and may set `LobbyKeyPrefix` (default `mp_`). Optional: a mod whose game has no Steamworks.NET leaves it out. | `SteamworksNetLayer.dll` (C# 7.3), built against the game's own Steamworks.NET (`$(GameManaged)`, or `SteamworksNetDll`), which is never shipped |
| `PhotonServiceLayer/` | `PhotonService`: an `IRealtimeLayer` over Exit Games' Photon Cloud (Photon Realtime). Photon's servers keep the room and relay every packet; a room is found by its name, public rooms are listed (`IRoomBrowser`) and regions pinged (`IRegionPinger`, `ILocalPing`). The mod gives its Photon app's id (`RealtimeConfig.AppId`). Optional. | `PhotonServiceLayer.dll` (C# 7.3) |
| `Photon/` | Photon Realtime for Unity, as `PhotonServiceLayer` uses it: the Realtime API's source (`LoadBalancingClient`...) on Photon's client library `PhotonLibs/Photon3Unity3D.dll` (4.1.8.14). Only what a plugin needs: the SDK's editor scripts, demos, WebGL sockets and other platforms' libraries are left out. | `Photon.dll` + `Photon3Unity3D.dll` (C# 7.3) |
| `Framework/` | The framework on top of a layer: `RealtimeManager`, `RealtimeConnectionController` (connect, retry, recover), `PlayerManager`, `RoomManager`, `NetworkEventDispatcher`, `ANetworkService` (sequencing, the join's parked packets), `SnapshotTransfer` (a snapshot in checked pieces), `PacketDatabase`, and the generic network events. | Source, compiled into each mod's plugin |

A transport on a library a game ships is built here against that game's copy and never ships it (`SteamworksNetLayer`). One on a library no game ships brings it (`Photon/`). Still kept in a mod's repository: the Tales of the Shire mod's Steam layer (on Facepunch.Steamworks, which that game ships). That mod also still has its own copy of the Photon layer, from which `Photon/` and `PhotonServiceLayer/` were ported on 2026-12-09 (its `8d3e00a`).

## Using it from a mod

1. Add it as a submodule at the mod repository's root:

   ```
   git submodule add https://github.com/JamesVeug/UnityRealtimeNetworkService.git UnityRealtimeNetworkService
   ```

2. In the mod repository's root `Directory.Build.props`, say which game it is built for (`Game.props` reads these):

   ```xml
   <PropertyGroup>
     <GameManaged>C:\...\MyGame_Data\Managed</GameManaged>   <!-- UniTask.dll is taken from here -->
     <UnityModulesVersion>2021.3.45</UnityModulesVersion>     <!-- the UnityEngine.Modules package of the game's Unity -->
   </PropertyGroup>
   ```

   The mod's `NuGet.Config` needs the BepInEx feed (`https://nuget.bepinex.dev/v3/index.json`), where `UnityEngine.Modules` comes from.

3. In the plugin's project:

   ```xml
   <ItemGroup>
     <ProjectReference Include="..\UnityRealtimeNetworkService\RealtimeService\RealtimeService.csproj" />
     <ProjectReference Include="..\UnityRealtimeNetworkService\HostRelayLayer\HostRelayLayer.csproj" />
     <ProjectReference Include="..\UnityRealtimeNetworkService\DirectServiceLayer\DirectServiceLayer.csproj" />
   </ItemGroup>
   <Import Project="..\UnityRealtimeNetworkService\Framework\Framework.props" />
   ```

   and ship `RealtimeService.dll`, `HostRelayLayer.dll`, `DirectServiceLayer.dll` and `LiteNetLib.dll` beside the plugin.

   For Steam, in a game that ships Steamworks.NET, also reference `SteamworksNetLayer\SteamworksNetLayer.csproj` and ship `SteamworksNetLayer.dll` (never the game's Steamworks.NET). Before adding the `SteamService` component, tell it how the game knows Steam runs, and give its lobbies the mod's keys:

   ```csharp
   SteamService.SteamStarted = () => SteamManager.s_instance != null && SteamManager.s_instance.m_bInitialized; // the game's own check
   SteamService steam = layerObject.AddComponent<SteamService>();
   steam.LobbyKeyPrefix = "mymod_mp_";
   ```

   The layer never starts, stops or pumps Steam: the game's own manager runs `SteamAPI.RunCallbacks` every frame.

   For Photon, reference `PhotonServiceLayer\PhotonServiceLayer.csproj` (it brings `Photon\Photon.csproj`) and ship `PhotonServiceLayer.dll`, `Photon.dll` and `Photon3Unity3D.dll`. Add the `PhotonService` component like the other layers and give it the Photon app's id in the `RealtimeConfig` (`AppId`, from the Photon dashboard: a Realtime app of the mod's own). Photon's client library is Exit Games' and comes under their terms (photonengine.com).

4. Build the framework in code at the plugin's start, as both mods' `Plugin.CreateRealtimeManager` do. The order of `AddComponent` matters: a component finds the others in its `Awake`.

This repository does not build by itself: it has no game. Build it through a mod's solution, or a project of it by its file from inside a mod's checkout (`dotnet build UnityRealtimeNetworkService\PhotonServiceLayer\PhotonServiceLayer.csproj`: MSBuild finds the mod's `Directory.Build.props`), for a layer that mod does not use.

## Rules for changes

- **No game here.** Not a type, not a name, not a path of any game. A game's own packets and services stay in its mod.
- **The games ship different versions of UniTask** (and of Steamworks.NET), and the projects are compiled once per game, each against its own. A call that one game's version lacks is a compile error in that game's mod, so build every mod after a change here. Keep to what all of them have (`UniTask.Yield()`, `UniTask.FromResult`, completion sources): when these projects were still compiled for one game only, `UniTask.Delay`, whose parameters differ between versions, failed at run time in the other (`MissingMethodException`, 2026-11-30).
- The six projects are **C# 7.3**; `Framework/` is compiled by the plugins with a newer language version.
- **No `Directory.Build.props` in this repository**: MSBuild must find the carrying mod's, which names the game.
- A change here changes every mod that carries it. Build each (and run it in its game) before the submodule's commit is moved forward there.
- `PacketCodes` and `ANetworkService.ServiceTypes` still list the Tales of the Shire mod's own codes from 60 up; the Against the Storm mod's are values of the same enums from 150 and 100. Giving each mod its own is open work.

## Where it came from

The code began as a Unity package (`RealtimeService`, in `RealtimeUnityProject`), was ported into the Tales of the Shire mod and grew there. This repository was cut from that mod's history on 2026-11-30 (its commit `46d80c3`): the commits here are that repository's, reduced to these files; the framework's files lived in `TOTS_Multiplayer/Example/` until then.
