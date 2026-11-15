using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct LobbyNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(LobbyNetworkEvent));
        }
        
        public PacketCodes PacketCode => PacketCodes.LobbyEvent;

        public readonly bool JoinedLobby;
        public readonly ILobby Lobby;
        
        public LobbyNetworkEvent(bool joinedLobby, ILobby lobby) {
            JoinedLobby = joinedLobby;
            Lobby = lobby;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}