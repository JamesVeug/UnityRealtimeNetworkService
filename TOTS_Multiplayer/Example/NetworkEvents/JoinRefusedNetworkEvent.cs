using System.IO;
using System.Text;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// BACKLOG 4.9: the host refuses a joiner's snapshot request (its mod or game build differs from the host's), from the
    /// host to that joiner only, with the reason. The joiner's handshake fails and it leaves the room. Sent by
    /// <c>SyncPacketService</c> itself; handled while the joiner still parks everything else.
    /// </summary>
    public readonly struct JoinRefusedNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.JoinRefused;

        public readonly Packet Packet;
        public readonly string Reason;

        [Preserve]
        public JoinRefusedNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Reason = reader.BaseStream.Position < reader.BaseStream.Length ? reader.ReadString() : "";
        }

        [Preserve]
        public JoinRefusedNetworkEvent(Packet packet, string reason)
        {
            Packet = packet;
            Reason = reason ?? "";
        }

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Reason ?? "");
            }

            return stream.ToArray();
        }
    }
}
