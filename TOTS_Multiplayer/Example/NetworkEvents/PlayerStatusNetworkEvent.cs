using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct PlayerStatusNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(PlayerStatusNetworkEvent));
        }

        public enum EventType {
            Joined,
            Left,
        }
        
        public PacketCodes PacketCode => PacketCodes.PlayerStatusChangedEvent;
        
        public readonly EventType PlayerEventType;
        public readonly Player Player;
        
        public PlayerStatusNetworkEvent(PlayerChangeType playerEventType, Player player) {
            PlayerEventType = playerEventType switch {
                PlayerChangeType.Joined => EventType.Joined,
                PlayerChangeType.Left => EventType.Left,
                _ => EventType.Joined
            };
            Player = player;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}