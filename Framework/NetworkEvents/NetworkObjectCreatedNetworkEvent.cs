using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct NetworkObjectCreatedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(NetworkObjectCreatedNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.NetworkObjectCreate;

        public NetworkObject Object { get; }
        
        public NetworkObjectCreatedNetworkEvent(Packet packet, BinaryReader reader) {
            Object = new NetworkObject();
            Object.Deserialize(reader);
        }

        public NetworkObjectCreatedNetworkEvent(NetworkObject objectData) {
            Object = objectData;
        }

        public static void Broadcast(NetworkObject value) {
            // byte[] data = value.Serialize();
            // BroadcastNetworkEvent.Broadcast(PacketCodes.NetworkObjectCreate, data);
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}