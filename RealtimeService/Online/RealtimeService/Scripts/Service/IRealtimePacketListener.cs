using System.IO;
using RealtimeService.Scenes;

namespace RealtimeService.Scripts {
    public interface IRealtimePacketListener {
        void OnReceivePacketFromLayer(BinaryReader reader, Packet packet, PacketCodes code);
    }
}