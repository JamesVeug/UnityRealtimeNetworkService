using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct NetworkObjectUpdatedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(NetworkObjectUpdatedNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.NetworkObjectUpdate;
        public NetworkObject Object { get; }
        
        public NetworkObjectUpdatedNetworkEvent(Packet packet, BinaryReader reader) {
            Object = new NetworkObject();
            Object.Deserialize(reader);
        }

        public NetworkObjectUpdatedNetworkEvent(NetworkObject objectData) {
            Object = objectData;
        }

        public static void Broadcast(NetworkObject objectData) {
            // byte[] data = objectData.Serialize();
            // BroadcastNetworkEvent.Broadcast(PacketCodes.NetworkObjectUpdate, data);
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}