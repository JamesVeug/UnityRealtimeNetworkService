using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using ExitGames.Client.Photon;
using Photon.Realtime;
using RealtimeService.Scenes;
using RealtimeService.Service;
using UnityEngine;
using ErrorCode = Photon.Realtime.ErrorCode;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace RealtimeService.Scripts.PhotonService {
    [RequireComponent(typeof(ConnectionHandler))]
    public partial class PhotonService : MonoBehaviour, IRealtimeLayer, IConnectionCallbacks, IMatchmakingCallbacks, IInRoomCallbacks
    {
        private static int TOTAL_SERVICES = 0;
        
        public int InstanceID => m_instanceID;
        public bool IsConnected => m_LoadBalancingClient != null && m_LoadBalancingClient.IsConnectedAndReady;
        // Photon makes another player master client when the host leaves; that player is not the host (no host migration).
        public bool LocalPlayerIsHost => m_LoadBalancingClient != null && m_LoadBalancingClient.LocalPlayer.IsMasterClient && !m_HostLeft;
        public int LocalPlayerActorID => m_LoadBalancingClient != null ? m_LoadBalancingClient.LocalPlayer.ActorNumber : -1;
        public bool HasJoinedRoom => m_LoadBalancingClient != null && m_LoadBalancingClient.InRoom;
        public List<IPlayer> ActivePlayers => m_ActivePlayers;
        public IRoom CurrentRoom => m_CurrentRoom;
        
        private readonly List<IRealtimePacketListener> m_ReceivePacketListeners = new List<IRealtimePacketListener>();
        private readonly List<IPlayerChangedListener> m_PlayerChangedListeners = new List<IPlayerChangedListener>();
        private readonly List<IRealtimeConnectionChangedListener> m_ConnectionChangedListeners = new List<IRealtimeConnectionChangedListener>();
        private readonly List<IRealtimeObjectUpdateListener> m_ObjectsUpdatedChangedListeners = new List<IRealtimeObjectUpdateListener>();
        private readonly List<IRoomChangedListener> m_RoomChangedListeners = new List<IRoomChangedListener>();

        private Action<Result> onInternalJoinRoomResult;
        private Action<Result> onInternalConnectResult;    // completes a pending ConnectToServer
        private Action<Result> onInternalDisconnectResult; // completes a pending Disconnect
        private Action<Result> onInternalLeaveRoomResult;
        
        private int m_instanceID = 0;
        private RealtimeConfig m_Config;
        
        private IRoom m_CurrentRoom = null;
        
        private List<IPlayer> m_ActivePlayers = new List<IPlayer>();
        private Dictionary<int, IPlayer> m_AllPlayers = new Dictionary<int, IPlayer>();
        private int m_NextPlayerUniqueID = 1; // Unique ID for players, starts at 1
        private Dictionary<string, int> m_PlayerUserIDToUniqueID = new Dictionary<string, int> ();
        private IPlayer m_LocalPlayer = null;
        private IPlayer m_HostPlayer = null;

        // Set when the host left the room this player is in; the room is over for it and it is on its way out.
        private bool m_HostLeft = false;

        // Players who dropped and are kept inactive for the room's player TTL (60 s): the game was told they left at once,
        // so their later final leave is not told again (and a rejoin as the same actor is an ordinary join)
        private readonly HashSet<int> m_ReportedGone = new HashSet<int>();

        // A join that must not make this game the host: a client's join or rejoin (JoinRoom without createIfNotExists).
        // Joined as the master client means the host is not in the room (it dropped and has not come back yet): left quietly.
        private bool m_JoiningAsClient;
        private bool m_QuietLeave;

        // Leaving because the host dropped: the drop is reported once out of the room, before the room's Left (OnLeftRoom)
        private bool m_LeavingForHostDrop;

        // A host creating a room whose name a room left over from an earlier session still has (kept for the room's TTLs): it
        // joins it and hosts it, but only when nobody is active in it (it is its master); otherwise the name is in use
        private bool m_JoiningLeftover;

        /// <summary>The error code of a client's join refused because the host is not in the room (it may be on its way back).</summary>
        public const int ErrorHostNotInRoom = -40;

        // Photon calls OnLeftRoom before OnDisconnected when the connection is lost in a room. The room's Left is then raised
        // after the connection listeners have heard of the drop (BACKLOG 4.4), so a drop is never taken for a leave: the
        // connection controller would otherwise take it for the host ending the room (4.3a) and forget the room it must rejoin.
        private bool m_LeftRoomByDrop;

        // Test aid (BACKLOG 4.4, multiplayer_test_drop): until then every connect fails at once, as with no network
        private DateTime m_SimulatedOutageUntilUtc = DateTime.MinValue;

        private MyLoadBalancingClient m_LoadBalancingClient = null;
        private ConnectionHandler m_ConnectionHandler = null;
        private IRealtimePlayerProperties m_LocalPlayerProperties = null;

        // The local ping is republished to the room only when it has moved by at least this much
        private const long PingPublishThresholdMs = 10;
        private long m_LastPublishedPing = -1000;

        private void Awake()
        {
            m_instanceID = ++TOTAL_SERVICES;
        }

        public void Update()
        {
            if (m_LoadBalancingClient != null)
            {
                m_LoadBalancingClient.Service();
            }

            ServiceRegionPing(); // 5.9 part 3, PhotonService.Browsing.cs
        }

        public void SetConfig(RealtimeConfig config)
        {
            m_Config = config;
        }

        public IPlayer GetLocalPlayer()
        {
            return m_LocalPlayer;
        }

        public IPlayer GetHostPlayer()
        {
            return m_HostPlayer;
        }
        
        public IPlayer GetPlayerByActorID(int actorID)
        {
            for (int i = 0; i < m_ActivePlayers.Count; i++)
            {
                if (m_ActivePlayers[i].ActorID == actorID)
                {
                    return m_ActivePlayers[i];
                }
            }
            return null;
        }

        public IPlayer GetPlayerByUniqueID(int playerUniqueID)
        {
            m_AllPlayers.TryGetValue(playerUniqueID, out IPlayer v);
            return v;
        }

        private Hashtable ActorPropertiesToHashTable(IRealtimePlayerProperties properties)
        {
            Hashtable hashtable = new Hashtable();
            if(properties.HasProperty(PlayerPropertyTypes.UserID))
                hashtable[(byte)PhotonActorProperties.UserId] = properties.UserID;
            
            if(properties.HasProperty(PlayerPropertyTypes.IsActive))
                hashtable[(byte)PhotonActorProperties.IsInactive] = !properties.IsActive;
            
            if(properties.HasProperty(PlayerPropertyTypes.TextColor))
                hashtable["TextColor"] = "#" + ColorUtility.ToHtmlStringRGB(properties.TextColor);
            
            if(properties.HasProperty(PlayerPropertyTypes.Ping))
                hashtable["PING"] = properties.Ping;
            
            if(properties.HasProperty(PlayerPropertyTypes.UniqueID))
                hashtable["UID"] = properties.UniqueID;
            
            return hashtable;
        }

        public void SetLocalPlayerDetails(IRealtimePlayerProperties properties)
        {
            m_LocalPlayerProperties = properties;
            if (m_LoadBalancingClient != null)
            {
                if(properties.TryGetProperty(PlayerPropertyTypes.Name, out string playerName))
                    m_LoadBalancingClient.LocalPlayer.NickName = playerName;

                
                Hashtable hashtable = ActorPropertiesToHashTable(properties);
                if (hashtable.Count > 0)
                {
                    m_LoadBalancingClient.LocalPlayer.SetCustomProperties(hashtable);

                    string details = "";
                    foreach (var prop in hashtable)
                    {
                        if (prop.Key is byte)
                        {
                            details += $"{prop.Key}({(PhotonActorProperties)prop.Key}): {prop.Value}, ";
                        }
                        else
                        {
                            details += $"{prop.Key}: {prop.Value}, ";
                        }
                    }
                }
            }
        }
        
        private Hashtable RoomPropertiesToHashTable(IRealtimeRoomProperties properties)
        {
            Hashtable hashtable = new Hashtable();

            if (properties.HasMaxPlayers)
                hashtable["MaxPlayers"] = properties.MaxPlayers;
            if (properties.HasIsVisible)
                hashtable["IsVisible"] = properties.IsVisible;
            if (properties.HasIsOpen)
                hashtable["IsOpen"] = properties.IsOpen;
            if (properties.HasMasterClientId)
                hashtable["MasterClientId"] = properties.MasterClientId;
            if (properties.HasPlayerCount)
                hashtable["PlayerCount"] = properties.PlayerCount;
            if (properties.HasPlayerTtl)
                hashtable["PlayerTtl"] = properties.PlayerTtl;
            if (properties.HasEmptyRoomTtl)
                hashtable["EmptyRoomTtl"] = properties.EmptyRoomTtl;

            return hashtable;
        }

        public void SetRoomProperties(IRealtimeRoomProperties properties)
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot set room properties, not connected to server.");
                return;
            }

            if (m_CurrentRoom == null)
            {
                LogError("No current room to set properties for.");
                return;
            }
            
            // NOTE: Can not change the name of room once its made

            Hashtable hashtable = RoomPropertiesToHashTable(properties);

            if (!m_LoadBalancingClient.CurrentRoom.SetCustomProperties(hashtable))
            {
                Log("Failed to set room properties.");
            }
        }

        // How long an operation waits for Photon's callback before it is reported as failed
        private const float OperationTimeoutSeconds = 30f;

        /// <summary>
        /// Polls until isWaiting returns false. Returns false if OperationTimeoutSeconds passed first,
        /// so a callback that never comes cannot hang the caller. Polls in real time: the game's time stands still while it
        /// is paused (its pause menu in no room), and an operation started then (a region change in the Mods tab) must still
        /// end (BUG-81).
        /// </summary>
        private static async UniTask<bool> WaitForCallback(Func<bool> isWaiting)
        {
            float deadline = Time.realtimeSinceStartup + OperationTimeoutSeconds;
            while (isWaiting())
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    return false;
                }

                await UniTask.Delay(100, ignoreTimeScale: true);
            }

            return true;
        }

        private static Result TimedOut(string operation)
        {
            return Result.Failure(-1, $"Timed out after {OperationTimeoutSeconds} seconds waiting for Photon to answer: {operation}");
        }

        /// <summary>
        /// Test aid (BACKLOG 4.4): loses every packet of the current connection (Photon's own <c>SimulateConnectionLoss</c>), so
        /// the client times out as with a real drop (Photon's disconnect timeout, about 10 s), and fails every connect until
        /// <paramref name="seconds"/> have passed from now, as with no network. Returns false when not connected.
        /// </summary>
        public bool SimulateDrop(float seconds)
        {
            m_SimulatedOutageUntilUtc = DateTime.UtcNow.AddSeconds(Math.Max(0f, seconds));
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnected)
            {
                return false;
            }

            LogWarning($"Test aid: simulating a lost connection (every packet lost; connects fail for {seconds:0.#} s).");
            m_LoadBalancingClient.SimulateConnectionLoss(true);
            return true;
        }

        /// <summary>Seconds left of a simulated outage (multiplayer_test_drop), 0 when none.</summary>
        public double SimulatedOutageSecondsLeft => Math.Max(0, (m_SimulatedOutageUntilUtc - DateTime.UtcNow).TotalSeconds);

        public async UniTask<Result> ConnectToServer()
        {
            if (SimulatedOutageSecondsLeft > 0)
            {
                await UniTask.Delay(500, ignoreTimeScale: true);
                LogWarning($"Test aid: connect failed, simulated network loss for {SimulatedOutageSecondsLeft:0.0} s more.");
                return Result.Failure(-1, "Simulated network loss (test aid)");
            }

            m_LeftRoomByDrop = false;
            m_LoadBalancingClient = new MyLoadBalancingClient(m_instanceID);
            m_LoadBalancingClient.AddCallbackTarget(this);
            SetLocalPlayerDetails(m_LocalPlayerProperties);

            // Connect with the player's own user ID. Without one Photon's server makes up a new ID at every
            // connection, and per-player save data filed under it could never be matched again (BUG-42).
            // A user ID is fixed for the life of a connection, so it has to be set here, before connecting.
            string userID;
            if (m_LocalPlayerProperties != null
                && m_LocalPlayerProperties.TryGetProperty(PlayerPropertyTypes.UserID, out userID)
                && !string.IsNullOrWhiteSpace(userID))
            {
                m_LoadBalancingClient.AuthValues = new AuthenticationValues(userID.Trim());
                Log($"Connecting with user ID {userID.Trim()}.");
            }
            else
            {
                LogWarning("No user ID set: Photon's server will make one up for this connection only.");
            }

            AppSettings appSettings = new AppSettings();
            appSettings.AppIdRealtime = m_Config.AppId;
            appSettings.FixedRegion = m_Config.FixedRegion;
            // appSettings.Protocol = ConnectionProtocol.Tcp; // UDP by default

            if (!m_LoadBalancingClient.ConnectUsingSettings(appSettings))
            {
                LogError("Error while connecting to Photon server. Reason: " + m_LoadBalancingClient.DebugReturnString);
                return Result.Failure(-1, "Error while connecting to Photon server. Reason: " + m_LoadBalancingClient.DebugReturnString);
            }
            m_LoadBalancingClient.EventReceived += OnEventReceived;
            Log("Connecting to server.");

            // Wait for the connection
            Result connectionResult = default;
            bool waitingForConnection = true;
            void ConnectionChanged(Result result)
            {
                Log($"Connection changed: {result}");
                waitingForConnection = false;
                connectionResult = result;
            }
            
            onInternalConnectResult += ConnectionChanged;
            bool connectAnswered = await WaitForCallback(() => waitingForConnection);
            onInternalConnectResult -= ConnectionChanged;
            if (!connectAnswered)
            {
                // Give up on this client so a late callback from it cannot be mistaken for a later attempt's
                MyLoadBalancingClient abandoned = m_LoadBalancingClient;
                m_LoadBalancingClient = null;
                if (abandoned != null)
                {
                    abandoned.EventReceived -= OnEventReceived;
                    abandoned.RemoveCallbackTarget(this);
                    abandoned.Disconnect();
                }

                connectionResult = TimedOut("connect");
            }

            if (!connectionResult)
            {
                LogError($"Failed to connect to Photon server: {connectionResult.Message}");
                return connectionResult;
            }

            // Setup connection
            m_ConnectionHandler = GetComponent<ConnectionHandler>();
            if (m_ConnectionHandler != null)
            {
                m_ConnectionHandler.Client = m_LoadBalancingClient;
                m_ConnectionHandler.StartFallbackSendAckThread();
            }

            
            Log("Connected to Photon server successfully.");
            return Result.Success;
        }

        private void OnEventReceived(EventData eventData)
        {
            string parameters = "";
            
            // See PhotonParameterCode for what each code means
            // if (eventData.Parameters != null)
            // {
            //     foreach (var param in eventData.Parameters)
            //     {
            //         byte key = param.Key;
            //         parameters += $"{key}({(PhotonParameterCode)key}): {param.Value}, ";
            //     }
            // }
            
            
            PhotonEventCode code = (PhotonEventCode)eventData.Code;
            if (code == PhotonEventCode.AppStats || code == PhotonEventCode.Join)
            {
                return;
            }
            
            Player localPlayer = m_LoadBalancingClient.LocalPlayer;
            IPlayer sender = GetPhotonPlayerByActorID(eventData.Sender);
            // Log($"Event received: {eventData.Code}({code}) from player {sender?.Name} with data: {eventData.CustomData} and parameters: {parameters}");
            if (code == PhotonEventCode.CUSTOM)
            {
                if (eventData.CustomData is byte[] data && data.Length >= PacketHeaderSize)
                {
                    // See Pack for the layout
                    BinaryReader reader = new BinaryReader(new MemoryStream(data));
                    PacketCodes packetCode = (PacketCodes)reader.ReadByte();
                    TrafficCounter.CountReceived(packetCode, data.Length);
                    int sequenceID = reader.ReadInt32();
                    int middleManActorID = reader.ReadInt32();

                    // eventData.Sender is stamped by the Photon server and can be trusted.
                    // The original-sender field is written by the sending client and cannot.
                    if (sender == null)
                    {
                        LogWarning($"Ignoring custom event with code: {packetCode} from unknown actor {eventData.Sender}");
                        return;
                    }

                    // Only the host relays packets on behalf of other players, so the field is honoured
                    // only on packets that really came from the host. From anyone else the packet is
                    // attributed to the player who sent it, whatever the header claims.
                    IPlayer originalSender = sender;
                    if (middleManActorID != 0 && middleManActorID != eventData.Sender)
                    {
                        if (sender.IsHost)
                        {
                            IPlayer relayedFor = GetPhotonPlayerByActorID(middleManActorID);
                            if (relayedFor != null)
                            {
                                originalSender = relayedFor;
                            }
                            else
                            {
                                LogError($"Received custom event with invalid original sender actor ID: {middleManActorID}");
                            }
                        }
                        else
                        {
                            LogWarning($"Player {sender.Name} (actor {eventData.Sender}) sent {packetCode} claiming to be actor {middleManActorID}. Only the host relays; treating it as their own packet.");
                        }
                    }

                    if (FrequentPackets.ShouldLog(packetCode))
                    {
                        Log($"Received custom event with code: {packetCode} from player {sender.Name} (Actor ID: {eventData.Sender})");
                    }

                    Packet packet = new Packet(GetLocalPlayer(), sender, sequenceID, originalSender);
                    foreach (IRealtimePacketListener listener in m_ReceivePacketListeners) {
                        listener.OnReceivePacketFromLayer(reader, packet, packetCode);
                    }
                }
                else
                {
                    LogError($"Received custom event with invalid data with code: {eventData.Code}({code})");
                }
            }
            else if (code == PhotonEventCode.PING)
            {
                // No longer sent: ping is taken from the transport's own round-trip time (see Ping).
                // Ignored rather than reported as unsupported, in case a player runs an older build.
            }
            else if (code == PhotonEventCode.PropertiesChanged)
            {
                // A room's change comes with target actor 0 and the room's properties in the same parameter as a player's
                // (5.9 part 3 changes a hosted room's listing while players are in it); OnRoomPropertiesUpdate passes it on
                object target;
                int TargetActorNr = eventData.Parameters.TryGetValue((byte)PhotonParameterCode.TargetActorNr, out target) && target is int actor ? actor : 0;
                if (TargetActorNr == 0)
                {
                    return;
                }

                if (eventData.Parameters.TryGetValue((byte)PhotonParameterCode.Properties, out var actorPropertiesChanged))
                {
                    // Affected player : TargetActorNr
                    IPlayer affectedPlayer = GetPhotonPlayerByActorID(TargetActorNr);
                    if (affectedPlayer == null)
                    {
                        return; // not (or no longer) in this room's list
                    }

                    PhotonPlayerProperties photonProperties = new PhotonPlayerProperties((Hashtable)actorPropertiesChanged);
                    // Log($"Player properties changed for {sender.Name} with properties: {photonProperties}");
                    foreach (IPlayerChangedListener listener in m_PlayerChangedListeners)
                    {
                        listener.OnPlayerPropertiesChanged(affectedPlayer, photonProperties);
                    }
                }
                else if (eventData.Parameters.TryGetValue((byte)PhotonParameterCode.GameProperties, out var roomPropertiesChanged))
                {
                    PhotonRoomProperties photonProperties = new PhotonRoomProperties((Hashtable)roomPropertiesChanged);
                    foreach (IRoomChangedListener listener in m_RoomChangedListeners)
                    {
                        listener.OnRoomPropertiesChanged(m_CurrentRoom, photonProperties);
                    }
                }
            }
            else
            {
                LogWarning($"Received unsupported event code: {eventData.Code}({code})");
                
            }
        }

        private IPlayer GetPhotonPlayerByActorID(int senderActorID)
        {
            return m_ActivePlayers.FirstOrDefault(a=>a.ActorID == senderActorID);
        }

        public async UniTask<Result> Disconnect()
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnected)
            {
                LogWarning("Not connected to Photon server, nothing to disconnect from.");
                return Result.Success;
            }
            
            bool waitingForDisconnect = true;
            Result disconnectResult = default;
            void OnDisconnectEvent(Result result)
            {
                waitingForDisconnect = false;
                disconnectResult = result;
            }
            
            Log("Disconnecting from Photon server...");
            onInternalDisconnectResult += OnDisconnectEvent;
            m_LoadBalancingClient.Disconnect();
            bool disconnectAnswered = await WaitForCallback(() => waitingForDisconnect);
            onInternalDisconnectResult -= OnDisconnectEvent;
            if (!disconnectAnswered)
            {
                disconnectResult = TimedOut("disconnect");
            }
            
            if (!disconnectResult)
            {
                LogError($"Failed to disconnect from Photon server: {disconnectResult.Message}");
                return disconnectResult;
            }
            
            
            Log("Disconnected from Photon server successfully.");
            return Result.Success;
        }

        public void AddOnReceivePacketListener(IRealtimePacketListener listener)
        {
            if (listener == null || m_ReceivePacketListeners.Contains(listener))
            {
                return;
            }
            m_ReceivePacketListeners.Add(listener);
        }

        public void RemoveOnReceivePacketListener(IRealtimePacketListener listener)
        {
            if (listener == null || !m_ReceivePacketListeners.Contains(listener))
            {
                return;
            }
            m_ReceivePacketListeners.Remove(listener);
        }

        public void SendCustomPacket(PacketCodes code, byte[] data, int actorID, int sequenceID = 0, int originallyFromActorID = 0)
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot send packet, not connected to server.");
                return;
            }

            if (actorID <= 0)
            {
                LogError("Actor ID must be greater than 0.");
                return;
            }

            Player targetPlayer = m_LoadBalancingClient.CurrentRoom.GetPlayer(actorID);
            if (targetPlayer == null)
            {
                LogError($"Player with Actor ID {actorID} not found in the room.");
                return;
            }
            
            RaiseEventOptions options = new RaiseEventOptions
            {
                TargetActors = new[] { actorID }
            };
            
            byte[] packed = Pack(code, sequenceID, originallyFromActorID, data);
            TrafficCounter.CountSent(code, packed.Length);

            if (FrequentPackets.ShouldLog(code))
            {
                Log("Sending custom packet with code: " + code + " to actor ID: " + actorID);
            }
            m_LoadBalancingClient.OpRaiseEvent((byte)PhotonEventCode.CUSTOM, packed, options, SendOptions.SendReliable);
        }

        public void SendCustomPacket(PacketCodes code, byte[] data, int[] actorIDs, int sequenceID = 0, int originallyFromActorID = 0)
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot send packet, not connected to server.");
                return;
            }

            if (actorIDs == null || actorIDs.Length == 0)
            {
                LogError("Actor IDs array cannot be null or empty.");
                return;
            }

            RaiseEventOptions options = new RaiseEventOptions
            {
                TargetActors = actorIDs
            };

            byte[] packed = Pack(code, sequenceID, originallyFromActorID, data);

            TrafficCounter.CountSent(code, packed.Length);

            m_LoadBalancingClient.OpRaiseEvent((byte)PhotonEventCode.CUSTOM, packed, options, SendOptions.SendReliable);
        }

        // Unreliable packets travel on their own channel, so they never wait behind a reliable packet that is being
        // resent (a snapshot piece, say). Photon peers have two channels by default; reliable packets use 0.
        private const byte UnreliableChannel = 1;

        private static readonly SendOptions s_SendUnreliable = new SendOptions
        {
            DeliveryMode = DeliveryMode.Unreliable,
            Channel = UnreliableChannel,
        };

        public void SendUnreliablePacket(PacketCodes code, byte[] data, int[] actorIDs, int originallyFromActorID = 0)
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady || !m_LoadBalancingClient.InRoom)
            {
                return; // nobody to send it to; the next one will do
            }

            if (actorIDs != null && actorIDs.Length == 0)
            {
                return;
            }

            RaiseEventOptions options = actorIDs == null
                ? new RaiseEventOptions { Receivers = ReceiverGroup.Others }
                : new RaiseEventOptions { TargetActors = actorIDs };

            byte[] packed = Pack(code, 0, originallyFromActorID, data);
            TrafficCounter.CountSent(code, packed.Length);
            if (!m_LoadBalancingClient.OpRaiseEvent((byte)PhotonEventCode.CUSTOM, packed, options, s_SendUnreliable) &&
                FrequentPackets.ShouldLog(code))
            {
                LogWarning($"Could not send unreliable packet with code: {code}");
            }
        }

        // 1 byte packet code + 4 byte sequence ID + 4 byte original sender actor ID
        private const int PacketHeaderSize = 9;

        /// <summary>
        /// Builds the wire format of a game packet:
        /// [packet code: 1 byte][sequence ID: int32][original sender actor ID: int32][payload].
        /// Integers are little-endian, as BinaryReader reads them. The payload may be empty.
        /// </summary>
        private static byte[] Pack(PacketCodes code, int sequenceID, int originallyFromActorID, byte[] data)
        {
            int dataLength = data != null ? data.Length : 0;

            byte[] packed = new byte[PacketHeaderSize + dataLength];
            packed[0] = (byte)code;
            WriteInt32(packed, 1, sequenceID);
            WriteInt32(packed, 5, originallyFromActorID);
            if (dataLength > 0)
            {
                Buffer.BlockCopy(data, 0, packed, PacketHeaderSize, dataLength);
            }

            return packed;
        }

        private static void WriteInt32(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        public void BroadcastPacket(PacketCodes code, byte[] data, bool includeLocalPlayer, int sequenceID, int originallyFromActorID = 0)
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot broadcast packet, not connected to server.");
                return;
            }

            RaiseEventOptions options = new RaiseEventOptions
            {
                Receivers = includeLocalPlayer ? ReceiverGroup.All : ReceiverGroup.Others
            };

            byte[] packed = Pack(code, sequenceID, originallyFromActorID, data);

            TrafficCounter.CountSent(code, packed.Length);

            bool sent = m_LoadBalancingClient.OpRaiseEvent((byte)PhotonEventCode.CUSTOM, packed, options, SendOptions.SendReliable);
            if (!sent)
            {
                LogError($"Failed to send broadcast packet with code: {code}");
            }
            else if (FrequentPackets.ShouldLog(code))
            {
                Log($"Broadcast packet sent with code: {code}");
            }
        }

        public void AddOnPlayerChangedListener(IPlayerChangedListener listener)
        {
            if (listener == null || m_PlayerChangedListeners.Contains(listener))
            {
                return;
            }
            m_PlayerChangedListeners.Add(listener);
        }

        public void RemoveOnPlayerChangedListener(IPlayerChangedListener listener)
        {
            if (listener == null || !m_PlayerChangedListeners.Contains(listener))
            {
                return;
            }
            m_PlayerChangedListeners.Remove(listener);
        }

        public void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
        {
            if (listener == null || m_ConnectionChangedListeners.Contains(listener))
            {
                return;
            }
            m_ConnectionChangedListeners.Add(listener);
        }

        public void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
        {
            if (listener == null || !m_ConnectionChangedListeners.Contains(listener))
            {
                return;
            }
            m_ConnectionChangedListeners.Remove(listener);
        }

        public void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
        {
            if (listener == null || m_ObjectsUpdatedChangedListeners.Contains(listener))
            {
                return;
            }
            m_ObjectsUpdatedChangedListeners.Add(listener);
        }

        public void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
        {
            if (listener == null || !m_ObjectsUpdatedChangedListeners.Contains(listener))
            {
                return;
            }
            m_ObjectsUpdatedChangedListeners.Remove(listener);
        }
        
        public void AddOnRoomChangedListener(IRoomChangedListener listener)
        {
            if (listener == null || m_RoomChangedListeners.Contains(listener))
            {
                return;
            }
            m_RoomChangedListeners.Add(listener);
        }
        
        public void RemoveOnRoomChangedListener(IRoomChangedListener listener)
        {
            if (listener == null || !m_RoomChangedListeners.Contains(listener))
            {
                return;
            }
            m_RoomChangedListeners.Remove(listener);
        }

        /// <param name="roomName">Name for the room; a random one when null or empty. Fails if the name is taken.</param>
        public async UniTask<Result> CreateRoom(string roomName = null)
        {
            m_JoiningAsClient = false; // the host's own room: it is its master
            await WaitForLobbyJoinToEnd(); // BUG-77
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot create room, not connected to server.");
                return Result.Failure(-1, "Not connected to server.");
            }
            
            bool waiting = true;
            Result joinResult = default;
            void OnJoinRandomRoomEvent(Result result)
            {
                waiting = false;
                joinResult = result;
            }
            
            // Create room since we expect it to not exist
            var newRoomArgs = CreateNewRoomParams(roomName);
            Log("Creating room : " + newRoomArgs.RoomName);
            if (!m_LoadBalancingClient.OpCreateRoom(newRoomArgs))
            {
                LogError( $"Failed to create room: {newRoomArgs.RoomName}");
                return Result.Failure(-1, $"Create room: {newRoomArgs.RoomName}");
            }
            
            onInternalJoinRoomResult += OnJoinRandomRoomEvent;
            bool createAnswered = await WaitForCallback(() => waiting);
            onInternalJoinRoomResult -= OnJoinRandomRoomEvent;
            if (!createAnswered)
            {
                joinResult = TimedOut("create room");
            }

            if (!joinResult.Successful && joinResult.ErrorCode == ErrorCode.GameIdAlreadyExists)
            {
                // A room of that name is still kept (its players left or dropped within the room's TTLs, 60 s): taken over
                // when nobody is active in it (OnJoinedRoom refuses it otherwise), with this game's settings
                Log($"Room {newRoomArgs.RoomName} still exists (left over from an earlier session): hosting it if nobody is in it.");
                m_JoiningLeftover = true;
                try
                {
                    joinResult = await JoinRoom(newRoomArgs.RoomName, createIfNotExists: true);
                }
                finally
                {
                    m_JoiningLeftover = false;
                }

                if (joinResult.Successful && m_LoadBalancingClient != null && m_LoadBalancingClient.InRoom)
                {
                    Room room = m_LoadBalancingClient.CurrentRoom;
                    room.MaxPlayers = m_Config.MaxPlayers;
                    room.IsOpen = true;
                    HostedRoomListing listing = m_HostedListing ?? new HostedRoomListing();
                    m_HostedListing = new HostedRoomListing { Public = !listing.Public }; // every value differs: all applied
                    SetHostedRoomListing(listing);
                }
            }

            if (!joinResult.Successful)
            {
                LogError($"Failed to create room: {newRoomArgs.RoomName}. [{joinResult.ErrorCode}] {joinResult.Message}");
                return joinResult;
            }
            
            Log( $"Created room: {newRoomArgs.RoomName}");
            return joinResult;
        }
        
        public async UniTask<Result> JoinRandomRoom()
        {
            await WaitForLobbyJoinToEnd(); // BUG-77
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot join random room, not connected to server.");
                return Result.Failure(-1, "Not connected to server.");
            }

            bool waiting = true;
            Result joinResult = default;
            void OnJoinRandomRoomEvent(Result result)
            {
                waiting = false;
                joinResult = result;
            }

            if (!m_LoadBalancingClient.OpJoinRandomRoom())
            {
                LogError("Failed to join random room. Reason: " + m_LoadBalancingClient.DebugReturnString);
                return Result.Failure(-1, "Failed to join random room. Reason: " + m_LoadBalancingClient.DebugReturnString);
            }
            
            onInternalJoinRoomResult += OnJoinRandomRoomEvent;
            bool joinAnswered = await WaitForCallback(() => waiting);
            onInternalJoinRoomResult -= OnJoinRandomRoomEvent;
            if (!joinAnswered)
            {
                joinResult = TimedOut("join random room");
                LogError(joinResult.Message);
            }

            return joinResult;
        }

        // Which operation a JoinRoom step sends
        private enum JoinStep
        {
            Join,
            Create,
            Rejoin,
        }

        // How many operations one JoinRoom may send: join, create, then join again if somebody else created it first
        private const int MaxJoinSteps = 3;

        /// <summary>
        /// Joins the room. One request: this layer does not retry a failure, RealtimeConnectionController decides
        /// whether to ask again (BUG-52). A few answers call for a different operation instead, sent at once:
        /// the room does not exist and the caller asked for it to be created; somebody created it first (join it);
        /// this user is still in it as an inactive player (rejoin as that actor).
        /// </summary>
        public async UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false)
        {
            m_JoiningAsClient = !createIfNotExists;
            await WaitForLobbyJoinToEnd(); // BUG-77
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot join room, not connected to server.");
                return Result.Failure(-1, "Not connected to server.");
            }

            bool waiting = true;
            Result joinResult = default;
            void OnJoinRoomEvent(Result result)
            {
                waiting = false;
                joinResult = result;
            }

            JoinStep step = JoinStep.Join;
            for (int stepsLeft = MaxJoinSteps; stepsLeft > 0; stepsLeft--)
            {
                if (m_LoadBalancingClient == null)
                {
                    joinResult = Result.Failure(-1, $"Disconnected while joining room {roomName}.");
                    break;
                }

                // Each step waits for its own answer
                waiting = true;
                joinResult = default;

                bool sent;
                switch (step)
                {
                    case JoinStep.Create:
                        Log($"Room {roomName} does not exist. Creating it.");
                        sent = m_LoadBalancingClient.OpCreateRoom(CreateNewRoomParams(roomName));
                        break;
                    case JoinStep.Rejoin:
                        Log($"Rejoining room: {roomName}");
                        sent = m_LoadBalancingClient.OpRejoinRoom(roomName);
                        break;
                    default:
                        Log($"Joining room: {roomName}");
                        sent = m_LoadBalancingClient.OpJoinRoom(new EnterRoomParams { RoomName = roomName });
                        if (!sent && m_LoadBalancingClient.State == ClientState.Joined)
                        {
                            // This happens. NO idea why
                            return Result.Success;
                        }
                        break;
                }

                if (!sent)
                {
                    string why = $"Could not send the {step} operation for room {roomName}: {m_LoadBalancingClient.DebugReturnString}";
                    LogError(why);
                    return Result.Failure(-1, why);
                }

                // Wait for response from Photon
                onInternalJoinRoomResult += OnJoinRoomEvent;
                bool joinAnswered = await WaitForCallback(() => waiting);
                onInternalJoinRoomResult -= OnJoinRoomEvent;
                if (!joinAnswered)
                {
                    // The operation may still be in flight, so do not start another one on top of it
                    joinResult = TimedOut($"join room {roomName}");
                    break;
                }

                if (joinResult.Successful)
                {
                    break;
                }

                if (step == JoinStep.Join && joinResult.ErrorCode == ErrorCode.GameDoesNotExist && createIfNotExists)
                {
                    step = JoinStep.Create;
                }
                else if (step == JoinStep.Create && joinResult.ErrorCode == ErrorCode.GameIdAlreadyExists)
                {
                    step = JoinStep.Join;
                }
                else if (step == JoinStep.Join && joinResult.ErrorCode == ErrorCode.JoinFailedFoundInactiveJoiner)
                {
                    step = JoinStep.Rejoin;
                }
                else
                {
                    break;
                }
            }

            m_JoiningAsClient = false;
            if (!joinResult.Successful)
            {
                LogError( $"[{joinResult.ErrorCode}] {joinResult.Message}");
            }

            return joinResult;
        }

        /// <summary>
        /// Photon's answers to a join or create that the same request would get again a second later,
        /// so RealtimeConnectionController is told not to retry them (BUG-52).
        /// </summary>
        private static bool IsPermanentRoomError(short returnCode)
        {
            switch (returnCode)
            {
                case ErrorCode.GameDoesNotExist:
                case ErrorCode.GameFull:
                case ErrorCode.GameClosed:
                case ErrorCode.GameIdAlreadyExists:
                case ErrorCode.JoinFailedPeerAlreadyJoined:
                case ErrorCode.JoinFailedWithRejoinerNotFound:
                case ErrorCode.JoinFailedFoundExcludedUserId:
                    return true;
                default:
                    return false;
            }
        }

        private static Result RoomFailure(short returnCode, string message)
        {
            return IsPermanentRoomError(returnCode)
                ? Result.PermanentFailure(returnCode, message)
                : Result.Failure(returnCode, message);
        }

        /// <param name="roomName">Name for the new room; a random 5 character name when null or empty</param>
        private EnterRoomParams CreateNewRoomParams(string roomName = null)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                roomName = Guid.NewGuid().ToString().Substring(0, 5);
            }

            EnterRoomParams newRoomArgs = new EnterRoomParams
            {
                RoomName = roomName,
                RoomOptions = new RoomOptions
                {
                    PublishUserId = true,
                    EmptyRoomTtl = m_Config.EmptyRoomTTL * 1000,
                    PlayerTtl = m_Config.PlayerTTL * 1000,
                    MaxPlayers = m_Config.MaxPlayers // Set your desired max players
                }
            };

            // Private (the default): not listed and never handed out by random matchmaking, so a room can only be joined by
            // name and the name works as the invitation. Public: in every room list of the region (5.9 part 3).
            ApplyHostedListing(newRoomArgs.RoomOptions);
            return newRoomArgs;
        }

        public void OnConnected()
        {
            Log("Connected");
        }

        public void OnConnectedToMaster()
        {
            Log("Connected to Photon Master server.");
            // Optionally, join a lobby or create/join a room here
            ConnectionResult connectionResult = ConnectionResult.Connected();
            if(onInternalConnectResult != null)
            {
                onInternalConnectResult.Invoke(Result.Success);
            }
            
            foreach (var listener in m_ConnectionChangedListeners)
            {
                listener.OnConnectionChanged(connectionResult);
            }
        }

        public void OnDisconnected(DisconnectCause cause)
        {
            LogWarning($"Disconnected from Photon server. Cause: {cause}");
            ConnectionResult.Reason reason = ConvertDisconnectToReason(cause);
            string message = m_LoadBalancingClient.DebugReturnString;
            ConnectionResult connectionResult = ConnectionResult.Disconnected(reason, message);
            
            m_LoadBalancingClient = null;
            m_ConnectionHandler = null;

            // A disconnect fails a connect that is still waiting, and completes a disconnect that was asked for
            if(onInternalConnectResult != null)
            {
                onInternalConnectResult.Invoke(Result.Failure((int)cause, $"Disconnected before the connection completed. Cause: {cause}. {message}"));
            }

            if(onInternalDisconnectResult != null)
            {
                onInternalDisconnectResult.Invoke(Result.Success);
            }

            // ...and a join or create that is still waiting, which would otherwise wait out its timeout
            if (onInternalJoinRoomResult != null)
            {
                onInternalJoinRoomResult.Invoke(Result.Failure((int)cause, $"Disconnected while joining or creating a room. Cause: {cause}. {message}"));
            }
            
            foreach (var listener in m_ConnectionChangedListeners)
            {
                listener.OnConnectionChanged(connectionResult);
            }

            if (m_LeftRoomByDrop)
            {
                // The room went with the connection (OnLeftRoom came first): its Left goes out now, after the drop
                m_LeftRoomByDrop = false;
                FinishLeftRoom();
            }
        }

        private ConnectionResult.Reason ConvertDisconnectToReason(DisconnectCause cause)
        {
            switch (cause)
            {
                case DisconnectCause.None:
                    return ConnectionResult.Reason.Unknown;
                case DisconnectCause.ExceptionOnConnect:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.DnsExceptionOnConnect:
                    return ConnectionResult.Reason.NetworkError;
                case DisconnectCause.ServerAddressInvalid:
                    return ConnectionResult.Reason.NetworkError;
                case DisconnectCause.Exception:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.SendException:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.ReceiveException:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.ServerTimeout:
                    return ConnectionResult.Reason.ServerTimeout;
                case DisconnectCause.ClientTimeout:
                    return ConnectionResult.Reason.ClientTimeout;
                case DisconnectCause.DisconnectByServerLogic:
                    return ConnectionResult.Reason.ServerError;
                case DisconnectCause.DisconnectByServerReasonUnknown:
                    return ConnectionResult.Reason.ServerError;
                case DisconnectCause.InvalidAuthentication:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.CustomAuthenticationFailed:
                    return ConnectionResult.Reason.AuthenticationError;
                case DisconnectCause.AuthenticationTicketExpired:
                    return ConnectionResult.Reason.AuthenticationError;
                case DisconnectCause.MaxCcuReached:
                    return ConnectionResult.Reason.ServiceError;
                case DisconnectCause.InvalidRegion:
                    return ConnectionResult.Reason.ServiceError;
                case DisconnectCause.OperationNotAllowedInCurrentState:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.DisconnectByClientLogic:
                    return ConnectionResult.Reason.ManualDisconnection;
                case DisconnectCause.DisconnectByOperationLimit:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.DisconnectByDisconnectMessage:
                    return ConnectionResult.Reason.ClientError;
                case DisconnectCause.ApplicationQuit:
                    return ConnectionResult.Reason.ManualDisconnection;
                default:
                    throw new ArgumentOutOfRangeException(nameof(cause), cause, null);
            }
        }

        public void OnRegionListReceived(RegionHandler regionHandler)
        {
            Log("Region list received from Photon server.");
            // You can use the regionHandler to select a region if needed
            regionHandler.PingMinimumOfRegions(this.OnRegionPingCompleted, null);
        }

        public void OnCustomAuthenticationResponse(Dictionary<string, object> data)
        {
            Log("Custom authentication response received from Photon server.");
            // Handle custom authentication response data here
        }

        public void OnCustomAuthenticationFailed(string PhotonLogMessage)
        {
            LogError($"Custom authentication failed: {PhotonLogMessage}");
            // Handle custom authentication failure here
        }

        /// <summary>A callback of the RegionHandler, provided in OnRegionListReceived.</summary>
        /// <param name="regionHandler">The regionHandler wraps up best region and other region relevant info.</param>
        private void OnRegionPingCompleted(RegionHandler regionHandler)
        {
            Log("OnRegionPingCompleted " + regionHandler.BestRegion);
            Log("RegionPingSummary: " + regionHandler.SummaryToCache);
            m_LoadBalancingClient.ConnectToRegionMaster(regionHandler.BestRegion.Code);
        }

        public void OnFriendListUpdate(List<FriendInfo> friendList)
        {
            Log("Friend list updated.");
            // Handle friend list updates if needed
            // This is not typically used in a game context, but can be useful for social features
        }

        public void OnCreatedRoom()
        {
            Log("Room created successfully with name: " + m_LoadBalancingClient.CurrentRoom.Name);
            m_CurrentRoom = new PhotonRoom(m_LoadBalancingClient.CurrentRoom, m_ActivePlayers);
            
            // Notify listeners that a room has been created
            foreach (IRoomChangedListener listener in m_RoomChangedListeners)
            {
                listener.OnRoomStatusChanged(m_CurrentRoom, RoomChangeType.Created);
            }
        }

        public void OnCreateRoomFailed(short returnCode, string message)
        {
            // LogError($"Failed to create room. Return code: {returnCode}, Message: {message}");
            // Notify listeners about the failure to create a room

            if (onInternalJoinRoomResult != null)
            {
                onInternalJoinRoomResult(RoomFailure(returnCode, $"Failed to create room ({returnCode}): {message}"));
            }
        }
        
        private PhotonPlayer GetOrCreatePhotonPlayer(Player player)
        {
            // A record found by user ID is the same person, but it may wrap the Photon player of an earlier
            // connection or room. Photon allows one actor per user ID in a room, so the player passed in is the
            // current one: point the record at it, or it keeps the old actor number and every packet from the
            // player's new actor is dropped as coming from an unknown actor (seen on 2026-11-19, TEST-RUNS.md).
            IPlayer existingPlayer = m_ActivePlayers.FirstOrDefault(p => p.UserID == player.UserId);
            if (existingPlayer != null)
            {
                PhotonPlayer existing = (PhotonPlayer)existingPlayer;
                bool actorChanged = existing.ActorID != player.ActorNumber;
                existing.SetPlayer(player);
                if (actorChanged)
                {
                    m_ActivePlayers.Sort((a,b)=>a.ActorID - b.ActorID);
                }
                return existing;
            }

            // Find a player that previously left the room (user IDs are stable, so a player who comes back is found)
            PhotonPlayer newPlayer = null;
            if (m_PlayerUserIDToUniqueID.TryGetValue(player.UserId, out int uniqueID))
            {
                if (m_AllPlayers.TryGetValue(uniqueID, out IPlayer leftPlayer))
                {
                    newPlayer = (PhotonPlayer)leftPlayer;
                    newPlayer.SetPlayer(player);
                }
            }
            
            // We joined and didn't record their info yet
            if (player.CustomProperties.ContainsKey("UID"))
            {
                uniqueID = (int)player.CustomProperties["UID"];
                m_PlayerUserIDToUniqueID[player.UserId] = uniqueID; // Update the mapping
                // Never hand this number out again (the local player keeps its UID property from an earlier room)
                m_NextPlayerUniqueID = Math.Max(m_NextPlayerUniqueID, uniqueID + 1);
                if (m_AllPlayers.TryGetValue(uniqueID, out IPlayer existingPlayerByUID))
                {
                    newPlayer = (PhotonPlayer)existingPlayerByUID;
                    newPlayer.SetPlayer(player);
                }
                else
                {
                    newPlayer = new PhotonPlayer(player, uniqueID);
                    m_AllPlayers[uniqueID] = newPlayer;
                }
            }
            
            // Make a new player object if they have never been seen before
            if (newPlayer == null)
            {
                uniqueID = m_NextPlayerUniqueID++;
                m_PlayerUserIDToUniqueID[player.UserId] = uniqueID;
                
                // Update unique ID for everyone
                if (LocalPlayerIsHost)
                {
                    PhotonPlayerProperties properties = new PhotonPlayerProperties(player.CustomProperties);
                    properties.SetProperty(PlayerPropertyTypes.UniqueID, uniqueID);
                    Log($"Setting unique ID {uniqueID} for player {player.NickName}");
                    Hashtable hashTable = ActorPropertiesToHashTable(properties);
                    if (!player.SetCustomProperties(hashTable))
                    {
                        LogError($"Failed to set unique ID {uniqueID} for player {player.NickName}");
                    }
                }


                newPlayer = new PhotonPlayer(player, uniqueID);
                m_AllPlayers[uniqueID] = newPlayer;
            }
            
            if (newPlayer.IsLocal)
            {
                m_LocalPlayer = newPlayer;
            }

            if (newPlayer.IsHost)
            {
                m_HostPlayer = newPlayer;
            }
                
            if (m_LoadBalancingClient.CurrentRoom.GetPlayer(player.ActorNumber) != null)
            {
                m_ActivePlayers.Add(newPlayer);
                m_ActivePlayers.Sort((a,b)=>a.ActorID - b.ActorID);
            }
            return newPlayer;
        }

        public void OnJoinedRoom()
        {
            if (m_JoiningLeftover && !m_LoadBalancingClient.LocalPlayer.IsMasterClient)
            {
                // Somebody is active in the room of that name: it is theirs, not a leftover to host
                LogWarning($"Room {m_LoadBalancingClient.CurrentRoom.Name} has players in it: not hosting it. Leaving it again.");
                m_JoiningLeftover = false;
                m_QuietLeave = true;
                LeaveQuietly().Forget();
                if (onInternalJoinRoomResult != null)
                {
                    onInternalJoinRoomResult.Invoke(Result.Failure(ErrorCode.GameIdAlreadyExists, "A room with that name is already being played."));
                }

                return;
            }

            if (m_JoiningAsClient && m_LoadBalancingClient.LocalPlayer.IsMasterClient)
            {
                // A client is never the host of someone else's room: the host is not in it (dropped, kept for the room's
                // player TTL, and not back yet). Out again quietly; the caller may try again (RealtimeConnectionController)
                LogWarning($"Joined room {m_LoadBalancingClient.CurrentRoom.Name} as its master client: its host is not in it. Leaving it again.");
                m_JoiningAsClient = false;
                m_QuietLeave = true;
                LeaveQuietly().Forget();
                if (onInternalJoinRoomResult != null)
                {
                    onInternalJoinRoomResult.Invoke(Result.Failure(ErrorHostNotInRoom, "The host is not in the room (it may be reconnecting)."));
                }

                return;
            }

            bool hosting = !m_JoiningAsClient;
            m_JoiningAsClient = false;
            Log("Joined room successfully with name: " + m_LoadBalancingClient.CurrentRoom.Name);
            m_HostLeft = false;
            m_ReportedGone.Clear();
            if (hosting && !m_LoadBalancingClient.LocalPlayer.IsMasterClient)
            {
                // The host back in its room (rejoined as its actor) while a client is still its master for a moment (the
                // clients leave as the host drops): the host takes the room back
                LogWarning($"Rejoined room {m_LoadBalancingClient.CurrentRoom.Name} as the host but not as its master client: asking to be the master again.");
                m_LoadBalancingClient.CurrentRoom.SetMasterClient(m_LoadBalancingClient.LocalPlayer);
            }
            m_CurrentRoom = new PhotonRoom(m_LoadBalancingClient.CurrentRoom, m_ActivePlayers);
            m_LastPublishedPing = -1000; // publish our ping afresh in this room

            if (!LocalPlayerIsHost)
            {
                m_NextPlayerUniqueID = m_LoadBalancingClient.CurrentRoom.Players.Values.Max(a=>
                {
                    if (a.CustomProperties.TryGetValue("UID", out object uidValue))
                    {
                        return (int)uidValue;
                    }
                    return -1;
                }) + 1;
                Log($"I joined not as the host and next player unique ID set to: {m_NextPlayerUniqueID}");
            }
            
            // Populate the players list with the current room's players
            m_ActivePlayers.Clear();
            foreach (Player player in m_LoadBalancingClient.CurrentRoom.Players.Values)
            {
                GetOrCreatePhotonPlayer(player);
            }

            foreach (IPlayer player in m_ActivePlayers)
            {
                Log($"Player in room: {player.Name} (ActorID: {player.ActorID})");
            }
            
            foreach (var listener in m_PlayerChangedListeners)
            {
                listener.OnPlayerListChanged(m_ActivePlayers);
            }
            
            foreach (var listener in m_RoomChangedListeners)
            {
                listener.OnRoomStatusChanged(m_CurrentRoom, RoomChangeType.Joined);
            }

            if (onInternalJoinRoomResult != null)
            {
                onInternalJoinRoomResult.Invoke(Result.Success);
            }
        }

        public void OnJoinRoomFailed(short returnCode, string message)
        {
            // Notify listeners about the failure to join a room
            // Optionally, you can try to create a room here if joining fails
            Log($"Failed to join room. Return code: {returnCode}, Message: {message}");
            if (returnCode == ErrorCode.JoinFailedFoundActiveJoiner)
            {
                // Photon allows one player per user ID in a room
                LogError($"Someone in this room already uses the user ID {m_LoadBalancingClient?.UserId}. " +
                         "Either two installs share a Multiplayer / Player Id (a config file copied from another install: empty the entry to get a new ID), " +
                         "or this player's previous connection is still in the room (wait a few seconds and join again).");
            }

            if (onInternalJoinRoomResult != null)
            {
                onInternalJoinRoomResult.Invoke(RoomFailure(returnCode, $"Failed to join room ({returnCode}): {message}"));
            }
        }

        public void OnJoinRandomFailed(short returnCode, string message)
        {
            // Reported as a failure. Creating a room here instead would turn a player who asked to join
            // somebody's game into the host of an empty room with no world loaded.
            Log($"Failed to join a random room. Return code: {returnCode}, Message: {message}");
            if (onInternalJoinRoomResult != null)
            {
                onInternalJoinRoomResult.Invoke(Result.Failure(returnCode, $"No room to join: {message}"));
            }
        }

        public void OnLeftRoom()
        {
            if (m_LeavingForHostDrop)
            {
                // Out of the room the dropped host was in: reported as this game's own drop, then the room's Left, so the
                // connection controller tries to get back in (for the room's player TTL) instead of taking it for the host leaving
                m_LeavingForHostDrop = false;
                ReportHostDrop();
                FinishLeftRoom();
                return;
            }

            // A leave asked for (OpLeaveRoom) goes through DisconnectingFromGameServer; anything else here is the connection
            // lost while in the room (a timeout sets Disconnecting), and OnDisconnected follows at once
            if (m_LoadBalancingClient != null && m_LoadBalancingClient.State != ClientState.DisconnectingFromGameServer &&
                m_LoadBalancingClient.State != ClientState.Leaving)
            {
                Log($"Left the room: the connection was lost (client state {m_LoadBalancingClient.State}, cause {m_LoadBalancingClient.DisconnectedCause}).");
                m_LeftRoomByDrop = true;
                return;
            }

            FinishLeftRoom();
        }

        private void FinishLeftRoom()
        {
            if (m_QuietLeave)
            {
                // A room joined as its master while its host was away (OnJoinedRoom): nothing was told of it, nothing is now
                m_QuietLeave = false;
                Log("Left the room whose host was away.");
                m_AllPlayers.Clear();
                m_PlayerUserIDToUniqueID.Clear();
                ActivePlayers.Clear();
                m_NextPlayerUniqueID = 1;
                return;
            }

            Log("Left room successfully.");
            // Notify listeners that the player has left the room
            m_CurrentRoom = null;
            m_HostLeft = false;
            m_ReportedGone.Clear();
            m_AllPlayers.Clear();
            m_PlayerUserIDToUniqueID.Clear(); // it indexes m_AllPlayers; unique IDs start again in the next room
            ActivePlayers.Clear();
            m_NextPlayerUniqueID = 1;

            if (onInternalLeaveRoomResult != null)
            {
                onInternalLeaveRoomResult.Invoke(Result.Success);
            }
            
            foreach (var listener in m_RoomChangedListeners)
            {
                listener.OnRoomStatusChanged(m_CurrentRoom, RoomChangeType.Left);
            }
        }

        public void OnPlayerEnteredRoom(Player newPlayer)
        {
            // Notify listeners about the new player entering the room.
            // This is about another player: it must not complete a local join that is still waiting
            // (OnJoinedRoom and the failure callbacks do that). A dropped player rejoining as the same actor comes here too.
            if (m_QuietLeave)
            {
                return; // in a room this client is leaving unannounced (OnJoinedRoom)
            }

            m_ReportedGone.Remove(newPlayer.ActorNumber);
            IPlayer player = GetOrCreatePhotonPlayer(newPlayer);

            foreach (var listener in m_PlayerChangedListeners)
            {
                listener.OnPlayerStatusChanged(player, PlayerChangeType.Joined);
            }
        }

        public void OnPlayerLeftRoom(Player otherPlayer)
        {
            // Notify listeners about the player leaving the room
            if (m_QuietLeave)
            {
                return; // in a room this client is leaving unannounced (OnJoinedRoom)
            }

            IPlayer player = GetOrCreatePhotonPlayer(otherPlayer);
            bool gone = !m_LoadBalancingClient.CurrentRoom.Players.ContainsKey(otherPlayer.ActorNumber);
            if (gone && m_ReportedGone.Remove(otherPlayer.ActorNumber))
            {
                // Dropped earlier and not back within the room's player TTL: the game was told then
                Log($"Player {otherPlayer.NickName} did not come back within {m_Config.PlayerTTL} s: gone from the room.");
                return;
            }

            if (!gone)
            {
                // Dropped: Photon keeps the actor inactive for the room's player TTL (60 s) so the player can rejoin as it.
                // For the game the player has left now (its character goes, its record stays, nothing waits on it); a
                // rejoin is an ordinary join
                Log($"Player {otherPlayer.NickName} dropped: kept inactive for up to {m_Config.PlayerTTL} s; left for the game now.");
                m_ReportedGone.Add(otherPlayer.ActorNumber);
            }
            else
            {
                Log($"Player {otherPlayer.NickName} left the room.");
            }

            m_ActivePlayers.Remove(player);
            foreach (var listener in m_PlayerChangedListeners)
            {
                listener.OnPlayerStatusChanged(player, PlayerChangeType.Left);
            }

            // Another player leaving does not complete a local LeaveRoom; OnLeftRoom does.
        }

        public void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
        {
            Log("Room properties updated.");
            
            if (m_CurrentRoom == null)
            {
                LogError("No current room to update properties for.");
                return;
            }
            
            // Handle room properties update if needed
            // This can include changes to the room name, max players, etc.
            foreach (DictionaryEntry entry in propertiesThatChanged)
            {
                Log($"Property {entry.Key} changed to {entry.Value}");
            }
            
            
            // Update the current room's properties
            PhotonRoomProperties roomProperties = new PhotonRoomProperties(propertiesThatChanged);
            foreach (IRoomChangedListener listener in m_RoomChangedListeners)
            {
                listener.OnRoomPropertiesChanged(m_CurrentRoom, roomProperties);
            }
        }

        void IInRoomCallbacks.OnPlayerPropertiesUpdate(Player targetPlayer, Hashtable changedProps)
        {
            // string changedPropsString = string.Join(", ", changedProps.Select(entry => $"{(PhotonActorProperties)entry.Key}: {entry.Value}"));
            // Log($"Player properties updated for {targetPlayer.NickName}. Changed properties: {changedPropsString}");
            // // Handle player properties update if needed
            // // This can include changes to player custom properties, like score, status, etc.
            // IPlayer player = new PhotonPlayer(targetPlayer);
            // foreach (var listener in m_PlayerChangedListeners)
            // {
            //     listener.OnPlayerPropertiesChanged(player, changedProps);
            // }
        }

        public void OnMasterClientSwitched(Player newMasterClient)
        {
            Log($"Master client switched to {newMasterClient.NickName}.");
            if (m_QuietLeave)
            {
                return; // in a room this client is leaving unannounced (OnJoinedRoom)
            }

            // Photon switches the master client only when the master leaves or drops: the host has gone. There is no
            // host migration (BACKLOG 4.3), so the room ends for everyone, as on Steam: this player leaves it and its
            // game carries on offline. Without this Photon's new master client became the "host" of a copy of the
            // host's world, could save it, and kept the room (and its name) from the real host (G-22).
            if (m_HostPlayer != null && m_HostPlayer.UserID != newMasterClient.UserId && m_LoadBalancingClient != null && m_LoadBalancingClient.InRoom)
            {
                if (!m_HostLeft)
                {
                    m_HostLeft = true;
                    Player host;
                    if (m_LoadBalancingClient.CurrentRoom.Players.TryGetValue(m_HostPlayer.ActorID, out host) && host != null && host.IsInactive)
                    {
                        // The host dropped (kept inactive for the room's player TTL, 60 s): this player waits for it as for a
                        // drop of its own: out of the room, and its recovery tries to get back in until the host is back (a
                        // client is never the room's master, OnJoinedRoom) or the 60 s are up
                        Log($"The host {m_HostPlayer.Name} dropped: this player leaves the room and tries to rejoin it for up to {m_Config.PlayerTTL} s.");
                        LeaveBecauseTheHostDropped().Forget();
                    }
                    else
                    {
                        Log($"The host {m_HostPlayer.Name} left the room: there is no host migration, so this player leaves it too.");
                        LeaveBecauseTheHostLeft().Forget();
                    }
                }
                return;
            }

            // Notify listeners about the master client switch
            PhotonPlayer photonPlayer = SetPhotonPlayer(newMasterClient);
            foreach (var listener in m_PlayerChangedListeners)
            {
                listener.OnHostStatusChanged(photonPlayer);
            }
        }

        /// <summary>
        /// The host dropped: reported as this game's own drop (the connection listeners first, as Photon reports a lost
        /// connection, so the controller starts its recovery rather than taking the room's Left for the host leaving), then
        /// out of the room, once Photon's callback that said so has returned.
        /// </summary>
        private async UniTaskVoid LeaveBecauseTheHostDropped()
        {
            await UniTask.Yield();
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.InRoom)
            {
                return;
            }

            // Out of the room first (a rejoin attempted while still in it would read as already in), then the drop is
            // reported from OnLeftRoom, before the room's Left
            m_LeavingForHostDrop = true;
            if (!m_LoadBalancingClient.OpLeaveRoom(false))
            {
                m_LeavingForHostDrop = false;
                LogError("Could not leave the room after the host dropped: " + m_LoadBalancingClient.DebugReturnString);
                ReportHostDrop();
            }
        }

        private void ReportHostDrop()
        {
            ConnectionResult dropped = ConnectionResult.Disconnected(ConnectionResult.Reason.ClientTimeout, "The host's connection dropped");
            foreach (var listener in m_ConnectionChangedListeners)
            {
                listener.OnConnectionChanged(dropped);
            }
        }

        /// <summary>Out of a room this client joined as its master (the host not in it), with nothing told to the game.</summary>
        private async UniTaskVoid LeaveQuietly()
        {
            await UniTask.Yield();
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.InRoom || !m_LoadBalancingClient.OpLeaveRoom(false))
            {
                m_QuietLeave = false;
            }
        }

        /// <summary>Leaves the room whose host has gone, once Photon's callback that said so has returned.</summary>
        private async UniTaskVoid LeaveBecauseTheHostLeft()
        {
            await UniTask.Yield();
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.InRoom)
            {
                return;
            }

            Result result = await LeaveRoom();
            if (!result.Successful)
            {
                LogError($"Could not leave the room after the host left: {result.Message}");
            }
        }

        private PhotonPlayer SetPhotonPlayer(Player newPlayer)
        {
            for (var i = 0; i < m_ActivePlayers.Count; i++)
            {
                var player = m_ActivePlayers[i];
                if (player.UserID == newPlayer.UserId)
                {
                    var photonPlayer = ((PhotonPlayer)player);
                    photonPlayer.SetPlayer(newPlayer);
                    if (photonPlayer.IsLocal)
                    {
                        m_LocalPlayer = photonPlayer;
                    }

                    if (photonPlayer.IsHost)
                    {
                        m_HostPlayer = photonPlayer;
                    }

                    return photonPlayer;
                }
            }

            PhotonPlayer newPhotonPlayer = GetOrCreatePhotonPlayer(newPlayer);
            return newPhotonPlayer;
        }

        public void Ping()
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot send ping, not connected to server.");
                return;
            }
            
            // The transport already measures the round trip to the server, so no event has to be sent.
            // (Raising a PING event to everyone made every client's ping cost one message per player.)
            long ping = m_LoadBalancingClient.LoadBalancingPeer.RoundTripTime;

            // The custom property is broadcast to every player, so only publish a change worth showing
            if (Math.Abs(ping - m_LastPublishedPing) < PingPublishThresholdMs)
            {
                return;
            }

            Hashtable hashtable = new Hashtable();
            hashtable["PING"] = ping;
            if (m_LoadBalancingClient.LocalPlayer.SetCustomProperties(hashtable))
            {
                m_LastPublishedPing = ping;
            }
            else
            {
                LogError($"Failed to set ping property for player {m_LoadBalancingClient.LocalPlayer.NickName}");
            }
        }

        public async UniTask<Result> LeaveRoom(bool becomeInactive = false)
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                LogError("Cannot leave room, not connected to server.");
                return Result.Failure(-1, "Not connected to server.");
            }

            if (!m_LoadBalancingClient.InRoom)
            {
                LogWarning("Not in a room to leave.");
                return Result.Failure(-1, "Not in a room to leave.");
            }

            if (!m_LoadBalancingClient.OpLeaveRoom(becomeInactive))
            {
                LogError("Failed to leave room. Reason: " + m_LoadBalancingClient.DebugReturnString);
                return Result.Failure(-1, "Failed to leave room. Reason: " + m_LoadBalancingClient.DebugReturnString);
            }

            Log("Leaving room...");
                    
            // Wait for the leave room event
            bool waiting = true;
            Result leaveResult = default;
            void OnLeaveRoomEvent(Result result)
            {
                waiting = false;
                leaveResult = result;
            }
                    
            onInternalLeaveRoomResult += OnLeaveRoomEvent;
            bool leaveAnswered = await WaitForCallback(() => waiting);
            onInternalLeaveRoomResult -= OnLeaveRoomEvent;
            if (!leaveAnswered)
            {
                leaveResult = TimedOut("leave room");
                LogError(leaveResult.Message);
            }

            return leaveResult;
        }

        public void Log(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            Debug.Log($"[PhotonService][{m_instanceID}] {message}", this);
        }

        public void LogWarning(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            Debug.LogWarning($"[PhotonService][{m_instanceID}] {message}", this);
        }

        public void LogError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            Debug.LogError($"[PhotonService][{m_instanceID}] {message}", this);
        }
    }
}