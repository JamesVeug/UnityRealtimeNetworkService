using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Service;
using UnityEngine;

namespace RealtimeService.Scripts.Mock {
    public class MockRealtimeService : MonoBehaviour, IRealtimeLayer{
        [Serializable]
        public class MockPlayer : IPlayer {
            public int UniqueID { get; set; }
            public string UserID { get; set; }
            public int ActorID { get; set; }
            public bool IsActive { get; set; }
            public string Name { get; set; }
            public bool IsHost { get; set; }
            public bool IsLocal { get; set; }
            public IRealtimePlayerProperties Properties { get; set; }


            internal static MockPlayer Deserialize(SerializedPlayer serializedPlayer, int localPlayerID, int hostPlayerID) {
                return new MockPlayer {
                    UserID = serializedPlayer.UserID,
                    ActorID = serializedPlayer.ActorID,
                    Name = serializedPlayer.Name,
                    IsHost = serializedPlayer.ActorID == hostPlayerID,
                    IsLocal = serializedPlayer.ActorID == localPlayerID
                };
            }
        }

        [Serializable]
        internal class SerializedPlayer {
            public string UserID;
            public int ActorID;
            public string Name;
        }
        
        [Serializable]
        internal class SerializedRoom {
            public List<SerializedPlayer> Players = new List<SerializedPlayer>();
            public int HostPlayerID;
        }
        
        [Serializable]
        internal class AllNetworkObjectsUpdate {
            public List<SerializedObject> Objects = new List<SerializedObject>();
        }
        
        [Serializable]
        public class SerializedObject : INetworkObject {
            public ulong ID => id;
            public string OwnerID => owner;
            public IEnumerable<KeyValuePair<string, IByteSerializable>> Data => ObjectData.Select(a => new KeyValuePair<string, IByteSerializable>(a.Key, default)); // TODO: FIX default
            
            public ulong id;
            public string owner;
            

            [Serializable]
            public struct SerializedData {
                public string Key;
                public Type Type;
                public byte[] Bytes;
            }
            
            public List<SerializedData> ObjectData = new List<SerializedData>();
        }
        
        public int InstanceID => -1;
        public bool IsConnected => m_Connected;
        public bool LocalPlayerIsHost { get; }
        public int LocalPlayerActorID { get; }
        public List<IPlayer> ActivePlayers => _mMActivePlayers;
        public IRoom CurrentRoom => null;
        public bool HasJoinedRoom { get; }

        public Vector2 Latency = new Vector2(0.005f, 0.1f); // 5ms to 100ms
        public MockRelayServer m_RelayServer;
        
        private int m_LocalPlayerActorID;
        private int m_HostPlayerID;
        private bool m_Connected;
        private IRealtimePlayerProperties m_LocalPlayerProperties;
        
        private readonly List<IPlayer> _mMActivePlayers = new List<IPlayer>();
        
        private readonly List<IRealtimePacketListener> m_ReceivePacketListeners = new List<IRealtimePacketListener>();
        private readonly List<IPlayerChangedListener> m_PlayerChangedListeners = new List<IPlayerChangedListener>();
        private readonly List<IRealtimeConnectionChangedListener> m_ConnectionChangedListeners = new List<IRealtimeConnectionChangedListener>();
        private readonly List<IRealtimeObjectUpdateListener> m_ObjectsUpdatedChangedListeners = new List<IRealtimeObjectUpdateListener>();
        private readonly List<IRoomChangedListener> m_RoomChangedListeners = new List<IRoomChangedListener>();


        public void SetConfig(RealtimeConfig config)
        {
            // TODO
        }

        public IPlayer GetLocalPlayer() {
            return _mMActivePlayers.Find(player => player.ActorID == m_LocalPlayerActorID);
        }
        
        public IPlayer GetHostPlayer() {
            return _mMActivePlayers.Find(player => player.ActorID == m_HostPlayerID);
        }

        public IPlayer GetPlayerByActorID(int actorID)
        {
            throw new NotImplementedException();
        }

        public IPlayer GetPlayerByUniqueID(int playerUniqueID)
        {
            return _mMActivePlayers.Find(player => player.UniqueID == playerUniqueID);
        }

        public void SetLocalPlayerDetails(IRealtimePlayerProperties properties) { 
            m_LocalPlayerProperties = properties;
        }

        public void SetRoomProperties(IRealtimeRoomProperties properties)
        {
            // TODO
        }

        public UniTask<Result> CreateRoom(string roomName = null)
        {
            return UniTask.FromResult(Result.Failure(-1, "MockRealtimeService does not support creating rooms."));
        }

        public UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false)
        {
            return UniTask.FromResult(Result.Failure(-1, "MockRealtimeService does not support joining rooms."));
        }

        public UniTask<Result> LeaveRoom(bool becomeInactive = false)
        {
            return UniTask.FromResult(Result.Failure(-1, "MockRealtimeService does not support leaving rooms."));
        }

        public void Log(string message)
        {
            throw new NotImplementedException();
        }

        public void LogWarning(string message)
        {
            throw new NotImplementedException();
        }

        public void LogError(string message)
        {
            throw new NotImplementedException();
        }

        public UniTask<Result> ConnectToServer() {
            if (!m_RelayServer.ServerRunning) {
                Debug.Log("Server is not running!");
                return UniTask.FromResult(Result.Failure(-1, "Server is not running!"));
            }
            
            Dictionary<object, object> playerMetaData = new Dictionary<object, object>();
            // m_LocalPlayerProperties.ToDictionary(playerMetaData);
            m_RelayServer.AddClient(playerMetaData, Latency, OnReceivedPacketFromServer);
            return UniTask.FromResult(Result.Success);
        }
        
        public UniTask<Result> JoinRandomRoom() {
            return UniTask.FromResult(Result.Failure(-1, "MockRealtimeService does not support joining random rooms."));
        }

        private void OnReceivedPacketFromServer(byte code, byte[] data, int senderActorID) {
            bool senderIsHost = senderActorID == m_HostPlayerID;
            bool receiverIsHost = m_LocalPlayerActorID == m_HostPlayerID;
            IPlayer sender = _mMActivePlayers.Find(a => a.ActorID == senderActorID);
            
            switch (code) {
                case MockRealtimeServicePacketCodes.DISCONNECTED:
                    m_Connected = false;
                    foreach (var listener in m_ConnectionChangedListeners) {
                        listener.OnConnectionChanged(ConnectionResult.Disconnected(ConnectionResult.Reason.ManualConnection, ""));
                    }
                    break;
                case MockRealtimeServicePacketCodes.CONNECTED:
                    m_Connected = true;
                    m_LocalPlayerActorID = BitConverter.ToInt32(data, 0);
                    foreach (var listener in m_ConnectionChangedListeners) {
                        listener.OnConnectionChanged(ConnectionResult.Connected());
                    }
                    break;
                // TODO: Player name/meta data changed so update the services name/meta data.
                case MockRealtimeServicePacketCodes.PLAYER_JOINED:
                    string playerJoinedJSON = System.Text.Encoding.UTF8.GetString(data);
                    SerializedPlayer playerJoinedSerializedPlayer = JsonUtility.FromJson<SerializedPlayer>(playerJoinedJSON);
                    MockPlayer joinedPlayer = MockPlayer.Deserialize(playerJoinedSerializedPlayer, m_LocalPlayerActorID, m_HostPlayerID);
                    _mMActivePlayers.Add(joinedPlayer);
                    foreach (IPlayerChangedListener listener in m_PlayerChangedListeners) {
                        listener.OnPlayerStatusChanged(joinedPlayer, PlayerChangeType.Joined);
                    }
                    break;
                case MockRealtimeServicePacketCodes.PLAYER_LEFT:
                    int leftPlayerID = BitConverter.ToInt32(data, 0);
                    _mMActivePlayers[leftPlayerID] = null;
                    foreach (IPlayerChangedListener listener in m_PlayerChangedListeners) {
                        listener.OnPlayerStatusChanged(new MockPlayer {ActorID = leftPlayerID}, PlayerChangeType.Left);
                    }
                    break;
                // case MockRealtimeServicePacketCodes.PLAYER_NAME_CHANGED:
                //     string changedPlayerJSON = System.Text.Encoding.UTF8.GetString(data);
                //     SerializedPlayer changedSerializedPlayer = JsonUtility.FromJson<SerializedPlayer>(changedPlayerJSON);
                //     MockPlayer changedPlayer = m_Players.Find(a => a.ID == changedSerializedPlayer.ID);
                //     if (changedPlayer != null) {
                //         changedPlayer.Name = changedSerializedPlayer.Name;
                //         foreach (IPlayerChangedListener listener in m_PlayerChangedListeners) {
                //             listener.OnPlayerChanged(changedPlayer, IPlayerChangedListener.ChangeType.Changed);
                //         }
                //     } else {
                //         Debug.Log("Player not found: " + changedSerializedPlayer.ID);
                //     }
                //     break;
                case MockRealtimeServicePacketCodes.HOST_CHANGED:
                    m_HostPlayerID = BitConverter.ToInt32(data, 0);
                    foreach (MockPlayer player2 in _mMActivePlayers) {
                        bool wasHost = player2.IsHost;
                        bool newIsHost = player2.ActorID == m_HostPlayerID;
                        if(wasHost != newIsHost) {
                            player2.IsHost = newIsHost;
                            foreach (IPlayerChangedListener listener in m_PlayerChangedListeners) {
                                listener.OnHostStatusChanged(player2);
                            }
                        }
                    }
                    break;
                case MockRealtimeServicePacketCodes.ROOM_UPDATE:
                    string roomUpdateJSON = System.Text.Encoding.UTF8.GetString(data);
                    SerializedRoom roomUpdate = JsonUtility.FromJson<SerializedRoom>(roomUpdateJSON);
                    _mMActivePlayers.Clear();
                    m_HostPlayerID = roomUpdate.HostPlayerID;
                    foreach (SerializedPlayer updatedRoomPlayer in roomUpdate.Players) {
                        MockPlayer player = MockPlayer.Deserialize(updatedRoomPlayer, m_LocalPlayerActorID, m_HostPlayerID);
                        _mMActivePlayers.Add(player);
                    }
                    foreach (IPlayerChangedListener listener in m_PlayerChangedListeners) {
                        listener.OnPlayerListChanged(_mMActivePlayers);
                    }
                    break;
                case MockRealtimeServicePacketCodes.NETWORK_OBJECT_CREATED:
                    bool successfulCreate = false;
                    foreach (IRealtimeObjectUpdateListener listener in m_ObjectsUpdatedChangedListeners) {
                        successfulCreate |= listener.OnObjectCreated(data, sender, senderIsHost, receiverIsHost);
                    }
                    // Send to everyone else.
                    break;
                case MockRealtimeServicePacketCodes.NETWORK_OBJECT_DESTROYED:
                    bool successfulDestroy = false;
                    ulong destroyedID = BitConverter.ToUInt64(data, 0);
                    foreach (IRealtimeObjectUpdateListener listener in m_ObjectsUpdatedChangedListeners) {
                        successfulDestroy |= listener.OnObjectDestroyed(destroyedID, sender, senderIsHost);
                    }
                    // Send to everyone else.
                    break;
                case MockRealtimeServicePacketCodes.NETWORK_OBJECT_UPDATED:
                    bool successful = false;
                    foreach (IRealtimeObjectUpdateListener listener in m_ObjectsUpdatedChangedListeners) {
                        successful |= listener.OnObjectUpdated(data, sender, senderIsHost);
                    }
                    // Send to everyone else.
                    break;
                case MockRealtimeServicePacketCodes.CUSTOM:
                    BinaryReader reader = new BinaryReader(new MemoryStream(data));
                    PacketCodes packetCode = (PacketCodes)reader.ReadUInt16();
                    // Packet packet = new Packet(packetCode, sender, 0);
                    
                    foreach (IRealtimePacketListener listener in m_ReceivePacketListeners) {
                        // listener.OnReceivePacketFromLayer(packet, senderIsHost, receiverIsHost);
                    }
                    break;
            }
        }

        public UniTask<Result> Disconnect() {
            m_RelayServer.RemovePlayer(m_LocalPlayerActorID);
            return UniTask.FromResult(Result.Success);
        }

        public void AddOnReceivePacketListener(IRealtimePacketListener listener) {
            m_ReceivePacketListeners.Add(listener);
        }

        public void RemoveOnReceivePacketListener(IRealtimePacketListener listener) {
            m_ReceivePacketListeners.Remove(listener);
        }
        
        public void SendNetworkObjectPacketToHost(byte code, byte[] data) {
            if(code != MockRealtimeServicePacketCodes.NETWORK_OBJECT_CREATED && 
               code != MockRealtimeServicePacketCodes.NETWORK_OBJECT_DESTROYED && 
               code != MockRealtimeServicePacketCodes.NETWORK_OBJECT_UPDATED) {
                Debug.Log("Invalid packet code for network object: " + code);
                return;
            }
            
            int[] players = {m_HostPlayerID};
            m_RelayServer.OnPlayerWantsToSendPacket(m_LocalPlayerActorID, code, data, players);
        }
        
        public void SendCustomPacket(PacketCodes code, byte[] data, int player, int sequenceID = 0, int originallyFromActorID = 0) {
            int[] players = {player};
            SendCustomPacket(code, data, players);
        }

        public void SendCustomPacket(PacketCodes code, byte[] data, int[] players, int sequenceID = 0, int originallyFromActorID = 0) {
            byte[] packed = new byte[data.Length + sizeof(ushort)];
            BitConverter.GetBytes((ushort)code).CopyTo(packed, 0);
            data.CopyTo(packed, sizeof(ushort));
            m_RelayServer.OnPlayerWantsToSendPacket(m_LocalPlayerActorID, MockRealtimeServicePacketCodes.CUSTOM, packed, players);
        }

        public void BroadcastPacket(PacketCodes code, byte[] data, bool includeLocalPlayer, int sequenceID, int originallyFromActorID = 0) {
            byte[] packed = new byte[data.Length + sizeof(ushort)];
            BitConverter.GetBytes((ushort)code).CopyTo(packed, 0);
            data.CopyTo(packed, sizeof(ushort));
            m_RelayServer.OnPlayerWantsToSendBackToAllPlayers(m_LocalPlayerActorID, MockRealtimeServicePacketCodes.CUSTOM, packed, includeLocalPlayer);
        }

        // The mock relay never loses anything, so an unreliable packet travels like any other
        public void SendUnreliablePacket(PacketCodes code, byte[] data, int[] actorIDs, int originallyFromActorID = 0) {
            if (actorIDs == null) {
                BroadcastPacket(code, data, false, 0, originallyFromActorID);
            } else {
                SendCustomPacket(code, data, actorIDs, 0, originallyFromActorID);
            }
        }

        public void AddOnPlayerChangedListener(IPlayerChangedListener listener) {
            m_PlayerChangedListeners.Add(listener);
        }

        public void RemoveOnPlayerChangedListener(IPlayerChangedListener listener) {
            m_PlayerChangedListeners.Remove(listener);
        }
        
        public void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener) {
            m_ConnectionChangedListeners.Add(listener);
        }
        
        public void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener) {
            m_ConnectionChangedListeners.Remove(listener);
        }
        
        public void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener) {
            m_ObjectsUpdatedChangedListeners.Add(listener);
        }
        
        public void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener) {
            m_ObjectsUpdatedChangedListeners.Remove(listener);
        }
        
        public void AddOnRoomChangedListener(IRoomChangedListener listener) {
            m_RoomChangedListeners.Add(listener);
        }
        
        public void RemoveOnRoomChangedListener(IRoomChangedListener listener) {
            m_RoomChangedListeners.Remove(listener);
        }
    }
}