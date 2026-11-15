using System.IO;

namespace RealtimeService.Scripts.utils {
    public static class Utils {
        public static byte[] ReadAllBytes(this BinaryReader stream)
        {
            using (var ms = new MemoryStream())
            {
                stream.BaseStream.CopyTo(ms);
                return ms.ToArray();
            }
        }
    }
}