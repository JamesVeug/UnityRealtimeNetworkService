using System;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct PlayerPropertiesChangedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(PlayerPropertiesChangedNetworkEvent));
        }

        private static Action<IRealtimePlayerProperties> m_Broadcast;
        
        public PacketCodes PacketCode => PacketCodes.PlayerPropertiesChangedEvent;
        
        public readonly Player Player;
        public readonly IRealtimePlayerProperties Properties;

        public PlayerPropertiesChangedNetworkEvent(Player player, IRealtimePlayerProperties properties) {
            Player = player;
            Properties = properties;
        }
        
        public static void Broadcast(IRealtimePlayerProperties properties) {
            if (m_Broadcast != null) {
                m_Broadcast.Invoke(properties);
            }
        }
        
        public static void ListenForBroadcasts(Action<IRealtimePlayerProperties> callback) {
            m_Broadcast += callback;
        }
        
        public static void StopListeningForBroadcasts(Action<IRealtimePlayerProperties> callback) {
            m_Broadcast -= callback;
        }

        public byte[] Serialize()
        {
            return null;
        }
    }
}