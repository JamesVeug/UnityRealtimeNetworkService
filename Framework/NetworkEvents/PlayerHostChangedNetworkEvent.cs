using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct PlayerHostChangedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(PlayerHostChangedNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.PlayerHostStatusChangedEvent;
        
        public readonly IPlayer Player;

        public PlayerHostChangedNetworkEvent(IPlayer player) {
            Player = player;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}

