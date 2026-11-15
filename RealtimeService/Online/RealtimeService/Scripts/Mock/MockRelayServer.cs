using System;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using System.Text;
using Random = UnityEngine.Random;

namespace RealtimeService.Scripts.Mock {
    
    public class MockRelayServer : MonoBehaviour{
        [Serializable]
        public class QueuedPacket {
            public int SenderActorID;
            public byte PacketCode;
            public byte[] Data;
            public float Latency;
        }

        [Serializable]
        public class InternalPlayer {
            public string ID;
            public Vector2 Latency;
            public Action<byte, byte[], int> OnReceivePacket;
            public List<QueuedPacket> QueuedPackets = new List<QueuedPacket>();
            public bool Connected;
            public Dictionary<object, object> Properties;
        }

        [Serializable]
        private class SerializedPlayer {
            public string ID;
            public Dictionary<object,object> Properties;

            public SerializedPlayer(InternalPlayer internalPlayer) {
                ID = internalPlayer.ID;
                Properties = new Dictionary<object, object>(internalPlayer.Properties);
            }

            public byte[] Serialize() {
                string json = JsonUtility.ToJson(this);
                byte[] data = Encoding.UTF8.GetBytes(json);
                return data;
            }
        }

        [Serializable]
        private class SerializedRoom {
            public List<SerializedPlayer> Players = new List<SerializedPlayer>();
            public List<SerializedObjects> Objects = new List<SerializedObjects>();
            public int HostPlayerID;
        }
        
        [Serializable]
        public class SerializedObjects {
            public ulong ID;

            [Serializable]
            public struct Data {
                public string Key;
                public Type Type;
                public object Value;
            }
            
            public List<Data> ObjectData = new List<Data>();
        }
        
        public bool ServerRunning => m_ServerRunning;
        public int TotalPlayers => m_Clients.Count;

        private int m_TotalPlayersAdded = 0;
        
        public List<InternalPlayer> m_Clients = new List<InternalPlayer>();
        public bool m_ServerRunning;
        public int m_HostPlayerID;


        private void Update() {
            if (!m_ServerRunning) {
                return;
            }

            foreach (InternalPlayer player in m_Clients) {
                for (int i = player.QueuedPackets.Count - 1; i >= 0; i--) {
                    QueuedPacket queuedPacket = player.QueuedPackets[i];
                    queuedPacket.Latency -= Time.deltaTime;
                    if (queuedPacket.Latency > 0) {
                        continue;
                    }

                    player.QueuedPackets.RemoveAt(i);
                    player.OnReceivePacket(
                        queuedPacket.PacketCode,
                        queuedPacket.Data,
                        queuedPacket.SenderActorID
                    );
                }
            }
        }
        
        public void StartServer() {
            m_ServerRunning = true;
            m_Clients.Clear();
        }

        public void StopServer() {
            m_ServerRunning = false;
            foreach (InternalPlayer player in m_Clients) {
                player.OnReceivePacket(
                    MockRealtimeServicePacketCodes.DISCONNECTED,
                    null,
                    -1
                );
            }
        }
        
        public void AddClient(Dictionary<object, object> properties, Vector2 latency, Action<byte, byte[], int> onReceivePacketFromServer) {
            InternalPlayer joinedPlayer = new InternalPlayer {
                ID = (++m_TotalPlayersAdded).ToString(),
                Properties = properties,
                Latency = latency,
                OnReceivePacket = onReceivePacketFromServer,
                Connected = true,
            };
            m_Clients.Add(joinedPlayer);
            int actorID = m_Clients.Count - 1;
            
            
            // Tell the player they connected and send them their ID so they know which player they are
            byte[] connectedData = BitConverter.GetBytes(actorID);
            joinedPlayer.OnReceivePacket(MockRealtimeServicePacketCodes.CONNECTED, connectedData, -1);
            
            // Send the player state of the room
            SerializedRoom serializedRoom = new SerializedRoom {
                Players = m_Clients.Select(player => new SerializedPlayer(player)).ToList(),
                HostPlayerID = m_HostPlayerID
            };
            byte[] roomData = Encoding.UTF8.GetBytes(JsonUtility.ToJson(serializedRoom));
            joinedPlayer.OnReceivePacket(MockRealtimeServicePacketCodes.ROOM_UPDATE, roomData, -1);
            
            // Tell everyone the player joined
            SerializedPlayer joinedPlayerSerializedData = new SerializedPlayer(joinedPlayer);
            byte[] data = joinedPlayerSerializedData.Serialize();

            BroadCast(-1, MockRealtimeServicePacketCodes.PLAYER_JOINED, data, actorID);
            
            // Change the host
            UpdateHost();
        }

        public void RemovePlayer(int actorID) {
            m_Clients[actorID].Connected = false;
            
            // Tell the player they were disconnected
            m_Clients[actorID].OnReceivePacket(MockRealtimeServicePacketCodes.DISCONNECTED, null, -1);
            
            // Change the host
            UpdateHost();
            
            // Tell everyone the player left
            SerializedPlayer serializedPlayer = new SerializedPlayer(m_Clients[actorID]);
            BroadCast(-1, MockRealtimeServicePacketCodes.PLAYER_LEFT, serializedPlayer.Serialize());
        }

        private void UpdateHost() {
            if(m_Clients.Count == 0) {
                m_HostPlayerID = -1;
                // Don't broadcast anything -- No one is connected!
            }
            else if (m_HostPlayerID >= 0 && m_HostPlayerID < m_Clients.Count && m_Clients[m_HostPlayerID].Connected)
            {
                // Host is still connected, no need to change
                return;
            }
            // Find a new host
            m_HostPlayerID = m_Clients.FindIndex(player => player.Connected);
            if (m_HostPlayerID < 0) {
                // No connected players, reset host
                m_HostPlayerID = -1;
                return;
            }
            
            // Notify all players of the new host
            byte[] data = BitConverter.GetBytes(m_HostPlayerID);
            BroadCast(-1, MockRealtimeServicePacketCodes.HOST_CHANGED, data);
        }

        public void OnPlayerWantsToSendPacket(int senderActorID, byte code, byte[] data, int[] players)
        {
            for (var i = 0; i < m_Clients.Count; i++)
            {
                var player = m_Clients[i];
                if (players.Contains(i))
                {
                    player.QueuedPackets.Add(new QueuedPacket
                    {
                        SenderActorID = senderActorID,
                        PacketCode = code,
                        Data = data,
                        Latency = Random.Range(player.Latency.x, player.Latency.y)
                    });
                }
            }
        }
        
        public void OnPlayerWantsToSendBackToAllPlayers(int senderActorID, byte code, byte[] data, bool includeLocalPlayer) {
            int[] exceptPlayers = includeLocalPlayer ? null : new[] {senderActorID};
            BroadCast(senderActorID, code, data, exceptPlayers);
        }

        private void BroadCast(int senderActorID, byte code, byte[] data, params int[] exceptPlayers)
        {
            for (var i = 0; i < m_Clients.Count; i++)
            {
                var player = m_Clients[i];
                if (exceptPlayers != null && Array.IndexOf(exceptPlayers, i) >= 0)
                {
                    continue;
                }

                player.QueuedPackets.Add(new QueuedPacket
                {
                    SenderActorID = senderActorID,
                    PacketCode = code,
                    Data = data,
                    Latency = Random.Range(player.Latency.x, player.Latency.y)
                });
            }
        }
    }

}