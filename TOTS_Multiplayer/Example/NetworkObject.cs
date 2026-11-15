using RealtimeService.Scripts;
using System;
using System.Collections.Generic;
using System.IO;

namespace RealtimeService {
    [Serializable]
    public class NetworkObject : INetworkObject {
        public ulong ID => m_ID;
        // An object that was deserialized or copied has no IPlayer yet, only the owner ID that came with it
        public string OwnerID => m_Owner != null ? m_Owner.UserID : m_OwnerID;
        public IPlayer Owner {
            get => m_Owner;
            set {
                m_Owner = value;
                if (value != null) {
                    m_OwnerID = value.UserID;
                }
            }
        }

        public IEnumerable<KeyValuePair<string, IByteSerializable>> Data => m_Data;
        
        private ulong m_ID;
        private string m_OwnerID;
        private IPlayer m_Owner;
        private Dictionary<string, IByteSerializable> m_Data = new Dictionary<string, IByteSerializable>();
        
        public NetworkObject() {
            m_ID = 0;
            m_OwnerID = "";
        }
        
        public NetworkObject(INetworkObject networkObject) {
            m_ID = networkObject.ID;
            m_OwnerID = networkObject.OwnerID;
            foreach (var data in networkObject.Data) {
                m_Data.Add(data.Key, data.Value);
            }
        }

        public NetworkObject(byte[] bytes) {
            Deserialize(bytes);
        }

        public void Update(INetworkObject networkObject) {
            m_Data.Clear();
            m_OwnerID = networkObject.OwnerID;
            foreach (var data in networkObject.Data) {
                m_Data[data.Key] = data.Value;
            }
        }
        
        public void SetData(string key, IByteSerializable value) {
            m_Data[key] = value;
        }

        public byte[] Serialize() {
            MemoryStream stream = new MemoryStream();
            using (var sw = new BinaryWriter(stream))
            {
                sw.Write(m_ID);
                sw.Write(m_OwnerID);
                sw.Write(m_Data.Count);
                foreach (KeyValuePair<string, IByteSerializable> pair in m_Data) {
                    sw.Write(pair.Key);
                    sw.Write(pair.Value.GetType().AssemblyQualifiedName);
                    byte[] serialize = pair.Value.Serialize();
                    sw.Write(serialize.Length);
                    sw.Write(serialize);
                }
            }
            
            return stream.ToArray();
        }

        public void Deserialize(byte[] data) {
            using (var memStream = new MemoryStream(data)) {
                using (BinaryReader bin = new BinaryReader(memStream)) {
                    Deserialize(bin);
                }
            }
        }
        
        public void Deserialize(BinaryReader bin) {
            m_ID = bin.ReadUInt64();
            m_OwnerID = bin.ReadString();
            int count = bin.ReadInt32();
            for (int i = 0; i < count; i++) {
                string key = bin.ReadString();
                string type = bin.ReadString();
                byte[] bytes = bin.ReadBytes(bin.ReadInt32());

                // The type name comes off the network. Only ever construct something that is a value type
                // of ours (a concrete IByteSerializable); anything else would run an arbitrary constructor.
                Type valueType = Type.GetType(type, false);
                if (valueType == null || valueType.IsAbstract || valueType.IsInterface ||
                    !typeof(IByteSerializable).IsAssignableFrom(valueType)) {
                    UnityEngine.Debug.LogWarning($"NetworkObject {m_ID}: ignoring value '{key}' of unsupported type '{type}'");
                    continue;
                }

                IByteSerializable value = (IByteSerializable)Activator.CreateInstance(valueType);
                value.Deserialize(bytes);
                m_Data[key] = value;
            }
        }
    }
}