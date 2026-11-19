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
            /// <summary>
            /// The player's connection dropped and the room keeps their actor for the room's player TTL (BUG-48). They are
            /// still in the room's player list, shown inactive; a Left follows when the transport lets them go.
            /// </summary>
            Inactive,
        }
        
        public PacketCodes PacketCode => PacketCodes.PlayerStatusChangedEvent;
        
        public readonly EventType PlayerEventType;
        public readonly Player Player;
        
        public PlayerStatusNetworkEvent(PlayerChangeType playerEventType, Player player) {
            PlayerEventType = playerEventType switch {
                PlayerChangeType.Joined => EventType.Joined,
                PlayerChangeType.Left => EventType.Left,
                PlayerChangeType.Inactive => EventType.Inactive,
                _ => throw new System.ArgumentOutOfRangeException(nameof(playerEventType), playerEventType, "no player status event for this change")
            };
            Player = player;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}