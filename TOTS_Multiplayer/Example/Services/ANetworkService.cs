using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using RealtimeService.Events;
using EditorAttributes;
using UnityEngine;

namespace RealtimeService
{
    public abstract class ANetworkService : BaseMonoBehaviour, IRoomChangedListener
    {
        public enum ServiceTypes : byte
        {
            Unknown,
            HostPacketService,
            MessagingPacketService,
            SyncPacketService,
            SaveGameManagerService,
        }

        public abstract ServiceTypes ServiceType { get; }

        private class UnprocessedPacketCollection : List<UnprocessedPacket>
        {
            public readonly int ActorID;

            public UnprocessedPacketCollection(int actorID, int capacity = 100) : base(capacity)
            {
                ActorID = actorID;
            }
        }

        private readonly struct QueuedPacket
        {
            public readonly int SequenceID;
            public readonly PacketCodes Code;
            public readonly byte[] Data;
            public readonly int OriginalSenderID;
            public readonly int[] ActorIDs;


            public QueuedPacket(int sequenceID, PacketCodes code, byte[] data, int originalSenderID = 0,
                int[] actorIDs = null)
            {
                SequenceID = sequenceID;
                Code = code;
                Data = data;
                OriginalSenderID = originalSenderID;
                ActorIDs = actorIDs;
            }
        }

        private readonly struct UnprocessedPacket
        {
            public readonly INetworkEvent NetworkEvent;
            public readonly SequencedType SequencedType;
            public readonly int SenderActorID;
            public readonly int SequenceID;

            public UnprocessedPacket(INetworkEvent networkEvent, int senderActorID, SequencedType sequencedType,
                int sequenceID)
            {
                NetworkEvent = networkEvent;
                SequencedType = sequencedType;
                SenderActorID = senderActorID;
                SequenceID = sequenceID;
            }
        }

        [SerializeField] private int m_PacketsToSendPerFrame = 1;

        // TODO: Have a local SequenceID
        // TODO: Have a SequenceID per player
        // TODO: Verify if the SequenceID is correct according to the type of packet and who sent it
        // TODO: If the SequenceID is not correct and its been a while - request the packet (Light Sync)
        // TODO: If we can't Light Sync then request the packet from the owner if the packet (Full Sync)

        [ShowInInspector] protected Dictionary<int, int> m_NextSequenceID = new(); // actor ID -> next sequence ID

        [ShowInInspector, ReadOnly] private List<QueuedPacket> m_QueuedPacketsForService = new(100);

        [ShowInInspector, ReadOnly] private List<UnprocessedPacketCollection> m_UnprocessedPacketsFromService = new();

        protected IRealtimeLayer m_RealtimeLayer;
        protected RealtimeConnectionController m_ConnectionController;
        protected NetworkEventDispatcher m_NetworkDispatcher;

        private Dictionary<PacketCodes, List<NetworkEventDispatcher.PacketCallback>> m_ReceivePacketListeners = new();
        private Dictionary<PacketCodes, List<NetworkEventDispatcher.PacketCallback>> m_PreSendPacketListeners = new();

        [ShowInInspector, ReadOnly] private bool m_IsSynced = false;

        protected virtual void Awake()
        {
            logPrefix = GetType().Name;
            m_ConnectionController = GetComponent<RealtimeConnectionController>();
            m_RealtimeLayer = GetComponentInChildren<IRealtimeLayer>();
            m_RealtimeLayer.AddOnRoomChangedListener(this);
            m_NetworkDispatcher = GetComponent<NetworkEventDispatcher>();
            m_NetworkDispatcher.AddService(this);
            StartListeningForPackets();
        }

        private void Update()
        {
            if (!m_IsSynced)
            {
                return;
            }

            // Fire packets to the service if we have any
            if (m_QueuedPacketsForService.Count > 0)
            {
                int packetsToSend = Mathf.Min(m_PacketsToSendPerFrame, m_QueuedPacketsForService.Count);
                for (int i = 0; i < packetsToSend; i++)
                {
                    QueuedPacket queuedPacket = m_QueuedPacketsForService[i];
                    if (queuedPacket.ActorIDs == null)
                    {
                        Log("Sending packet: " + queuedPacket.Code + " with sequence ID: " + queuedPacket.SequenceID + " and data size: " + queuedPacket.Data.Length);
                        m_RealtimeLayer.BroadcastPacket(queuedPacket.Code, queuedPacket.Data, false,
                            queuedPacket.SequenceID, queuedPacket.OriginalSenderID);
                    }
                    else
                    {
                        m_RealtimeLayer.SendCustomPacket(queuedPacket.Code, queuedPacket.Data, queuedPacket.ActorIDs,
                            queuedPacket.SequenceID, queuedPacket.OriginalSenderID);
                    }
                }

                m_QueuedPacketsForService.RemoveRange(0, packetsToSend);
            }

            // Replay parked packets whose turn has come
            for (int i = 0; i < m_UnprocessedPacketsFromService.Count; i++)
            {
                UnprocessedPacketCollection queuedPackets = m_UnprocessedPacketsFromService[i];

                // Processing a packet moves the expected ID on, so it is read again for every packet
                while (queuedPackets.Count > 0 && queuedPackets[0].SequenceID == GetSequenceID(queuedPackets.ActorID))
                {
                    // Taken out before it is processed: if OnReceivePacket parks it again it goes back in as a
                    // new entry, and this loop cannot remove the wrong one or see the same packet forever.
                    UnprocessedPacket packet = queuedPackets[0];
                    queuedPackets.RemoveAt(0);

                    IPlayer sender = m_RealtimeLayer.GetPlayerByActorID(packet.SenderActorID);
                    if (sender == null)
                    {
                        LogWarning("Dropping parked packet: " + packet.NetworkEvent.PacketCode + " with sequence ID: " +
                                   packet.SequenceID + ". Its sender (actor " + packet.SenderActorID + ") has left.");
                        continue;
                    }

                    Log("Processing unprocessed packet: " + packet.NetworkEvent.PacketCode +
                        " with sequence ID: " + packet.SequenceID);
                    OnReceivePacket(packet.NetworkEvent, sender, m_RealtimeLayer.GetLocalPlayer(),
                        packet.SequencedType, packet.SequenceID);
                }
            }
        }

        protected abstract void StartListeningForPackets();

        /// <summary>
        /// Awaited on the host right before GetSyncPacketData.
        /// Override when the sync data takes more than one frame to produce.
        /// </summary>
        public virtual UniTask PrepareSyncPacketData()
        {
            return UniTask.CompletedTask;
        }

        public abstract void GetSyncPacketData(BinaryWriter writer);
        public abstract bool SyncUsingPacketDataFromHost(BinaryReader reader);

        /// <summary>
        /// Writes this service's sequence table for a sync packet, in the layout SyncUsingPacket reads:
        /// [count][(actor ID, next sequence ID)...]
        /// </summary>
        public void WriteSequenceTable(BinaryWriter writer)
        {
            writer.Write(m_NextSequenceID.Count);
            foreach (KeyValuePair<int, int> pair in m_NextSequenceID)
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value);
            }
        }

        public bool SyncUsingPacket(ServiceSyncNetworkEvent requestSyncNetwork)
        {
            // This service does not use sync packets
            if (requestSyncNetwork.ServiceType != ServiceType)
            {
                LogError(
                    $"Received sync packet for service type: {requestSyncNetwork.ServiceType} but this service is of type: {ServiceType}. Discarding.");
                return false;
            }

            using (var memoryStream = new MemoryStream(requestSyncNetwork.Data))
            {
                using (var reader = new BinaryReader(memoryStream, Encoding.UTF8, true))
                {
                    m_NextSequenceID.Clear();
                    int count = reader.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        int actorID = reader.ReadInt32();
                        m_NextSequenceID[actorID] = reader.ReadInt32();
                    }

                    if (!SyncUsingPacketDataFromHost(reader))
                    {
                        LogError($"Failed to sync service: {ServiceType} using packet data from host.");
                        return false;
                    }
                }
            }

            // TODO: Remove any unprocessed packets that we technically received in the sync
            foreach (UnprocessedPacketCollection collection in m_UnprocessedPacketsFromService)
            {
                int collectionActorID = collection.ActorID;
                if (m_NextSequenceID.TryGetValue(collectionActorID, out int sequenceID))
                {
                    // Remove any packets that are less than or equal to the sequence ID we just synced
                    for (int i = collection.Count - 1; i >= 0; i--)
                    {
                        if (collection[i].SequenceID <= sequenceID)
                        {
                            Log(
                                $"Removing unprocessed packet: {collection[i].NetworkEvent.PacketCode} with sequence ID: {collection[i].SequenceID} for actor ID: {collectionActorID}");
                            collection.RemoveAt(i);
                        }
                    }
                }
                else
                {
                    // We didn't receive this player in the sync so they aren't in the game anymore
                    collection.Clear();
                }
            }

            // We are now synced
            return true;
        }

        public void SetSynced()
        {
            Log($"Service is now synced with the host.");
            m_IsSynced = true;
        }

        public void OnReceivePacket(INetworkEvent networkEvent, IPlayer sender, IPlayer receiver,
            SequencedType sequencedType, int sequenceID = 0)
        {
            PacketCodes code = networkEvent.PacketCode;
            if (!m_IsSynced)
            {
                if (sender.IsLocal)
                {
                    LogError($"Local player is trying to send {code} but we are not synced yet. Discarding.");
                    return;
                }


                // We are missing a packet from the sender, so we need to queue it for later processing
                if (code != PacketCodes.ServiceSync)
                {
                    Log(
                        $"Received packet: {code} from sender: {sender.ActorID} but we are not synced yet. Queuing for later.");
                    QueueUnprocessPacket(networkEvent, sequenceID, sender, sequencedType);
                    return;
                }
            }

            if (sequencedType == SequencedType.Host)
            {
                if (sender.IsLocal)
                {
                    // We are trying to send this packet
                    if (!sender.IsHost)
                    {
                        // We are not the host so we need to send this packet to the host and wait for them to send it back to us
                        IPlayer hostPlayer = m_RealtimeLayer.GetHostPlayer();
                        m_RealtimeLayer.SendCustomPacket(code, networkEvent.Serialize(), hostPlayer.ActorID);
                        return;
                    }

                    // We are the host so send it to everyone else and attach them as the original sender
                    int localSequenceID = QueuePacket(code, networkEvent.Serialize(), sender);

                    // Process instantly
                    ProcessNetworkEvent(networkEvent, sender, localSequenceID);
                }
                else if (receiver.IsHost)
                {
                    // We received a packet from someone, and we are the host

                    // Send to everyone else
                    int localSequenceID = QueuePacket(code, networkEvent.Serialize(), sender);

                    // Process instantly
                    ProcessNetworkEvent(networkEvent, sender, localSequenceID);
                }
                else if (sender.IsHost)
                {
                    // We received a packet from the host

                    // Process immediately
                    ProcessNetworkEvent(networkEvent, sender, sequenceID);
                }
            }
            else if (sequencedType == SequencedType.Sender)
            {
                // If we are the sender, we process the packet then send it to everyone else
                // If we are not the sender, just process it
                if (sender.IsLocal)
                {
                    // We sent this packet so broadcast it to everyone else with our sequence ID
                    int localSequenceID = QueuePacket(code, networkEvent.Serialize());

                    // Process the packet
                    ProcessNetworkEvent(networkEvent, sender, localSequenceID);
                    return;
                }

                int senderSequenceID = GetSequenceID(sender.ActorID);
                if (sequenceID == senderSequenceID)
                {
                    SetSequenceID(sender.ActorID, ++senderSequenceID);

                    // If we are the sender, we process the packet and send it to everyone else
                    ProcessNetworkEvent(networkEvent, sender, sequenceID);
                }
                else
                {
                    // We are missing a packet from the sender, so we need to queue it for later processing
                    LogWarning(
                        $"Received packet out of order! Expected SequenceID: {senderSequenceID}, but received: {sequenceID} for code: {networkEvent.PacketCode}");
                    QueueUnprocessPacket(networkEvent, sequenceID, sender, sequencedType);
                }
            }
            else if (sequencedType == SequencedType.None)
            {
                ProcessNetworkEvent(networkEvent, sender, sequenceID);
            }
            else
            {
                // SequencedType.Owned is not implemented; the dispatcher refuses such packets before they get here
                LogError($"Received packet with unsupported sequenced type: {sequencedType} for code: {code}");
            }
        }

        private int GetSequenceID(int actorID)
        {
            if (m_NextSequenceID.TryGetValue(actorID, out int sequenceID))
            {
                return sequenceID;
            }

            // If we don't have a sequence ID for this actor, we assume they are the host and set it to 0
            m_NextSequenceID[actorID] = 1;
            return 1;
        }

        private void SetSequenceID(int actorID, int sequenceID)
        {
            m_NextSequenceID[actorID] = sequenceID;
        }

        private void QueueUnprocessPacket(INetworkEvent networkEvent, int sequenceID, IPlayer sender,
            SequencedType sequencedType)
        {
            int currentID = GetSequenceID(sender.ActorID);
            LogWarning(
                $"Queueuing packet: {networkEvent.PacketCode} with sequence ID: {sequenceID} from sender: {sender.ActorID}. Current sequence ID: {currentID}");

            // We received a packet out of order so we cache it for later
            UnprocessedPacket queuedPacket = new UnprocessedPacket(
                networkEvent,
                sender.ActorID,
                sequencedType,
                sequenceID
            );

            // Insert so sequence is maintained
            UnprocessedPacketCollection actorUnprocessedPackets = GetActorUnprocessedPackets(sender.ActorID);
            if (actorUnprocessedPackets.Count == 0 ||
                actorUnprocessedPackets[actorUnprocessedPackets.Count - 1].SequenceID < sequenceID)
            {
                actorUnprocessedPackets.Add(queuedPacket);
            }
            else
            {
                int insertIndex = actorUnprocessedPackets.FindIndex(p => p.SequenceID > sequenceID);
                if (insertIndex < 0)
                {
                    insertIndex = actorUnprocessedPackets.Count;
                }

                actorUnprocessedPackets.Insert(insertIndex, queuedPacket);
            }
        }

        private int QueuePacket(PacketCodes code, byte[] data, IPlayer originalSender = null, int[] actorIDs = null)
        {
            int localPlayerID = m_RealtimeLayer.LocalPlayerActorID;
            int nextSequenceID = GetSequenceID(localPlayerID);
            int nextNextSequenceID = nextSequenceID;
            SetSequenceID(localPlayerID, ++nextNextSequenceID);

            int originalSenderID = originalSender != null ? originalSender.ActorID : 0;
            Log(
                $"Queuing packet: {code} with sequence ID: {nextSequenceID} originalSenderID: {originalSenderID} for actor IDs: {string.Join(", ", actorIDs ?? new int[] { })}");
            QueuedPacket queuedPacket = new QueuedPacket(nextSequenceID, code, data, originalSenderID, actorIDs);
            m_QueuedPacketsForService.Add(queuedPacket);
            return nextSequenceID;
        }

        private UnprocessedPacketCollection GetActorUnprocessedPackets(int senderActorID)
        {
            for (int i = 0; i < m_UnprocessedPacketsFromService.Count; i++)
            {
                if (m_UnprocessedPacketsFromService[i].ActorID == senderActorID)
                {
                    return m_UnprocessedPacketsFromService[i];
                }
            }

            UnprocessedPacketCollection newCollection = new UnprocessedPacketCollection(senderActorID);
            m_UnprocessedPacketsFromService.Add(newCollection);
            return newCollection;
        }

        private void ProcessNetworkEvent(INetworkEvent networkEvent, IPlayer sender, int sequenceID)
        {
            Log(
                $"Processing packet: {networkEvent.PacketCode} with sequence ID: {sequenceID} from sender: {sender.ActorID}");

            // HostPacketService.OnKickPlayer(T t);
            if (TryGetListeners(networkEvent.PacketCode, out var callbacks))
            {
                foreach (NetworkEventDispatcher.PacketCallback pair in callbacks)
                {
                    MethodInfo raiseStaticMethodInfo = pair.InvokeMethod; // NetworkEvents<T>.Raise(instance);
                    raiseStaticMethodInfo.Invoke(pair.Instance, new object[] { networkEvent });
                }
            }

            // NetworkEvent<T>.Raise(packet);
            // NetworkEvent<T>.Listen(PacketCodes code, Action<T> callback);
            m_NetworkDispatcher.ProcessNetworkEvent(networkEvent);
        }

        public bool TryGetListeners(PacketCodes code, out List<NetworkEventDispatcher.PacketCallback> listeners)
        {
            return m_ReceivePacketListeners.TryGetValue(code, out listeners);
        }

        protected void OnReceivedPacket<T>(Action<T> callback) where T : INetworkEvent
        {
            NetworkEventDispatcher.PacketCallback packetCallback = new NetworkEventDispatcher.PacketCallback
            (
                typeof(T),
                callback.Target,
                callback.Method
            );

            INetworkEvent networkEvent = Activator.CreateInstance<T>();
            PacketCodes packetCode = networkEvent.PacketCode;
            if (!m_ReceivePacketListeners.TryGetValue(packetCode, out var listeners))
            {
                listeners = new List<NetworkEventDispatcher.PacketCallback>();
                m_ReceivePacketListeners[packetCode] = listeners;
            }

            listeners.Add(packetCallback);
        }

        protected void IgnoreReceivedPacket<T>(Action<T> callback) where T : INetworkEvent
        {
            INetworkEvent networkEvent = Activator.CreateInstance<T>();
            PacketCodes packetCode = networkEvent.PacketCode;
            if (m_ReceivePacketListeners.TryGetValue(packetCode, out var listeners))
            {
                NetworkEventDispatcher.PacketCallback packetCallback = new NetworkEventDispatcher.PacketCallback
                (
                    typeof(T),
                    callback.Target,
                    callback.Method
                );

                if (listeners.Remove(packetCallback) && listeners.Count == 0)
                {
                    m_ReceivePacketListeners.Remove(packetCode);
                }
            }
        }

        public bool TryGetPreSendRequestCallback(PacketCodes packetCode,
            out NetworkEventDispatcher.PacketCallback packetCallback)
        {
            if (m_PreSendPacketListeners.TryGetValue(packetCode,
                    out List<NetworkEventDispatcher.PacketCallback> listeners))
            {
                for (var i = 0; i < listeners.Count; i++)
                {
                    var listener = listeners[i];
                    packetCallback = listener;
                    return true;
                }
            }

            packetCallback = default;
            return false;
        }

        protected void OnPreSendPacket<T>(Func<T, bool> callback) where T : INetworkEvent
        {
            NetworkEventDispatcher.PacketCallback packetCallback = new NetworkEventDispatcher.PacketCallback
            (
                typeof(T),
                callback.Target,
                callback.Method
            );

            INetworkEvent networkEvent = Activator.CreateInstance<T>();
            PacketCodes packetCode = networkEvent.PacketCode;
            if (!m_PreSendPacketListeners.TryGetValue(packetCode, out var listeners))
            {
                listeners = new List<NetworkEventDispatcher.PacketCallback>();
                m_PreSendPacketListeners[packetCode] = listeners;
            }

            listeners.Add(packetCallback);
        }

        protected void IgnorePreSendPacket<T>(Action<T> callback) where T : INetworkEvent
        {
            INetworkEvent networkEvent = Activator.CreateInstance<T>();
            PacketCodes packetCode = networkEvent.PacketCode;
            if (m_PreSendPacketListeners.TryGetValue(packetCode, out var listeners))
            {
                NetworkEventDispatcher.PacketCallback packetCallback = new NetworkEventDispatcher.PacketCallback
                (
                    typeof(T),
                    callback.Target,
                    callback.Method
                );

                if (listeners.Remove(packetCallback) && listeners.Count == 0)
                {
                    m_PreSendPacketListeners.Remove(packetCode);
                }
            }
        }

        public virtual void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            if (roomChangeType == RoomChangeType.Left)
            {
                // The next room starts from scratch: as host we are synced on join, as a client only after the handshake
                m_IsSynced = false;
                m_NextSequenceID.Clear();
                m_QueuedPacketsForService.Clear();
                m_UnprocessedPacketsFromService.Clear();
            }
            else if (roomChangeType == RoomChangeType.Joined)
            {
                if (m_RealtimeLayer.LocalPlayerIsHost)
                {
                    SetSynced();
                }
            }
        }

        public virtual void OnRoomPropertiesChanged(IRoom Room, IRealtimeRoomProperties properties)
        {

        }


        private string logPrefix;

        public override void Log(string message)
        {
            m_RealtimeLayer.Log($"[{logPrefix}] " + message);
        }

        public override void LogWarning(string message)
        {
            m_RealtimeLayer.LogWarning($"[{logPrefix}] " + message);
        }

        public override void LogError(string message)
        {
            m_RealtimeLayer.LogError($"[{logPrefix}] " + message);
        }
    }
}