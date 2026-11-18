using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events {
    /// <summary>
    /// One service's part of a join snapshot: [service type: byte][the service's sync packet body]. Since G-03 the
    /// parts travel together inside <see cref="SnapshotChunkNetworkEvent"/> pieces and are read back into this struct
    /// on the joiner; a ServiceSync packet on the wire comes only from an older version of the mod.
    /// </summary>
    public readonly struct ServiceSyncNetworkEvent : INetworkEvent
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(ServiceSyncNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.ServiceSync;

        public readonly ANetworkService.ServiceTypes ServiceType;
        public readonly byte[] Data;
        public readonly Packet Packet;

        [Preserve]
        public ServiceSyncNetworkEvent(Packet packet, BinaryReader reader) {
            Packet = packet;
            ServiceType = (ANetworkService.ServiceTypes)reader.ReadByte();
            Data = reader.ReadAllBytes();
        }
        
        [Preserve]
        public ServiceSyncNetworkEvent(Packet packet, ANetworkService.ServiceTypes serviceType, byte[] data) {
            Packet = packet;
            ServiceType = serviceType;
            Data = data;
        }
        
        public byte[] Serialize() {
            using (var memoryStream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                {
                    // The layout the reading constructor expects: the data runs to the end
                    writer.Write((byte)ServiceType);
                    writer.Write(Data);
                    return memoryStream.ToArray();
                }
            }
        }
    }
}