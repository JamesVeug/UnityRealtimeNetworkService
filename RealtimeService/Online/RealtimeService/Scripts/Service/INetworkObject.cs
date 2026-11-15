using System.Collections;
using System.Collections.Generic;

namespace RealtimeService.Scripts {
    public interface INetworkObject {
        ulong ID { get; }
        string OwnerID { get; }
        
        IEnumerable<KeyValuePair<string, IByteSerializable>> Data { get; }
    }
    
    
    public interface IByteSerializable {
        byte[] Serialize();
        void Deserialize(byte[] data);
    }
    
    public class IntSerializable : IByteSerializable {
        private int m_Value;

        public IntSerializable() {
            // Needed to auto create a type when deserializing a NetworkObject from the server
        }
        public IntSerializable(int result) {
            m_Value = result;
        }

        public byte[] Serialize() {
            return System.BitConverter.GetBytes(m_Value);
        }

        public void Deserialize(byte[] data) {
            m_Value = System.BitConverter.ToInt32(data, 0);
        }
    }
}