using System;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct RoomPropertiesChangesNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(RoomPropertiesChangesNetworkEvent));
        }

        private static Action<IRealtimeRoomProperties> m_Broadcast;
        
        public PacketCodes PacketCode => PacketCodes.RoomPropertiesChangedEvent;
        
        public readonly Room Room;
        public readonly IRealtimeRoomProperties Properties;
        
        public RoomPropertiesChangesNetworkEvent(Room room, IRealtimeRoomProperties properties) {
            Room = room;
            Properties = properties;
        }
        
        public static void Broadcast(IRealtimeRoomProperties properties) {
            if (m_Broadcast != null) {
                m_Broadcast.Invoke(properties);
            }
        }
        
        public static void ListenForBroadcasts(Action<IRealtimeRoomProperties> callback) {
            m_Broadcast += callback;
        }
        
        public static void StopListeningForBroadcasts(Action<IRealtimeRoomProperties> callback) {
            m_Broadcast -= callback;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}