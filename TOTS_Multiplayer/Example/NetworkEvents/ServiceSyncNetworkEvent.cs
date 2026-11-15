using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events {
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
                    writer.Write((byte)ServiceType);
                    writer.Write(Data.Length);
                    writer.Write(Data);
                    return memoryStream.ToArray();
                }
            }
        }
    }
}