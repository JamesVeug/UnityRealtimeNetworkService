using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct NetworkObjectDestroyedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(NetworkObjectDestroyedNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.NetworkObjectDestroy;

        public ulong ID { get; }
        
        public NetworkObjectDestroyedNetworkEvent(Packet packet, BinaryReader reader) {
            ID = reader.ReadUInt64();
        }

        public NetworkObjectDestroyedNetworkEvent(ulong id) {
            ID = id;
        }

        public static void Broadcast(ulong id) {
            // byte[] data = Serialize(id);
            // BroadcastNetworkEvent.Broadcast(PacketCodes.NetworkObjectDestroy, data);
        }

        public byte[] Serialize() {
            return System.BitConverter.GetBytes(ID);
        }
    }
}