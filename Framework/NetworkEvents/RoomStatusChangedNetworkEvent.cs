using RealtimeService.Scenes;
using RealtimeService.Service;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct RoomStatusChangedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(RoomStatusChangedNetworkEvent));
        }

        public enum EventType {
            Created,
            Joined,
            Left,
        }
        
        public PacketCodes PacketCode => PacketCodes.RoomStatusChangedEvent;
        
        public readonly EventType StatusEventType;
        public readonly Room Room;
        
        public RoomStatusChangedNetworkEvent(RoomChangeType playerEventType, Room room) {
            StatusEventType = playerEventType switch {
                RoomChangeType.Created => EventType.Created,
                RoomChangeType.Joined => EventType.Joined,
                RoomChangeType.Left => EventType.Left,
                _ => EventType.Joined
            };
            Room = room;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}