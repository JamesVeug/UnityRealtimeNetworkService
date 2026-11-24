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
            HobbitMovementService,
            PlayerLookService,
            ItemIdService,
            ClockService,
            AreaClaimService,
            AreaStateService,
            WorldActionService,
            PlayerInventoryService,
            NpcService,
            CutsceneService,
            BackgroundService,
        }

        public abstract ServiceTypes ServiceType { get; }

        /// <summary>
        /// BACKLOG 4.2: a client received a Host-sequenced packet from the host with a higher sequence ID than the next it
        /// expected, so some of the host's packets never reached it (the transports deliver reliably and in order, so this
        /// should not happen). Raised with the service, the code and a description; <c>HostResync</c> reloads the host's world.
        /// </summary>
        public static event Action<ANetworkService, PacketCodes, string> HostSequenceGap;

        /// <summary>Whether a gap in the host's sequence IDs for this service is worth reloading the host's world (4.2).</summary>
        public virtual bool ResyncOnGap => true;

        /// <summary>TEST AID (4.2): the next packet from the host for this service looks like one after a lost packet.</summary>
        public void TestLoseNextFromHost()
        {
            IPlayer host = m_RealtimeLayer?.GetHostPlayer();
            if (host == null || m_RealtimeLayer.LocalPlayerIsHost)
            {
                throw new InvalidOperationException("only a client in a room receives the host's sequence");
            }

            SetSequenceID(host.ActorID, GetSequenceID(host.ActorID) - 1);
        }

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

        /// <summary>A packet that arrived while this service was waiting for the host's snapshot.</summary>
        private readonly struct ParkedPacket
        {
            public readonly long Arrival;
            public readonly INetworkEvent NetworkEvent;
            public readonly IPlayer Sender;
            public readonly SequencedType SequencedType;
            public readonly int SequenceID;

            public ParkedPacket(long arrival, INetworkEvent networkEvent, IPlayer sender, SequencedType sequencedType,
                int sequenceID)
            {
                Arrival = arrival;
                NetworkEvent = networkEvent;
                Sender = sender;
                SequencedType = sequencedType;
                SequenceID = sequenceID;
            }
        }

        /// <summary>What <see cref="HandlePacket"/> did with a packet.</summary>
        private enum Handling
        {
            Processed,
            SentToHost,
            Parked,
            AlreadyApplied,
            Refused,
        }

        [SerializeField] private int m_PacketsToSendPerFrame = 1;

        // TODO: Have a local SequenceID
        // TODO: Have a SequenceID per player
        // TODO: Verify if the SequenceID is correct according to the type of packet and who sent it
        // TODO: If the SequenceID is not correct and its been a while - request the packet (Light Sync)
        // TODO: If we can't Light Sync then request the packet from the owner if the packet (Full Sync)

        [ShowInInspector] protected Dictionary<int, int> m_NextSequenceID = new(); // actor ID -> next sequence ID

        [ShowInInspector, ReadOnly] private List<QueuedPacket> m_QueuedPacketsForService = new(100);

        // Sender-sequenced packets that arrived ahead of their turn, once synced. Replayed by Update.
        [ShowInInspector, ReadOnly] private List<UnprocessedPacketCollection> m_UnprocessedPacketsFromService = new();

        // Every packet received before this service is synced, in arrival order. Replayed by FinishSync.
        [ShowInInspector, ReadOnly] private List<ParkedPacket> m_ParkedUntilSynced = new();

        // One counter for every service in the process, so the packets parked by different services can be
        // put back in the order they arrived in
        private static long s_NextArrival;

        protected IRealtimeLayer m_RealtimeLayer;
        protected RealtimeConnectionController m_ConnectionController;
        protected NetworkEventDispatcher m_NetworkDispatcher;

        private Dictionary<PacketCodes, List<NetworkEventDispatcher.PacketCallback>> m_ReceivePacketListeners = new();
        private Dictionary<PacketCodes, List<NetworkEventDispatcher.PacketCallback>> m_PreSendPacketListeners = new();

        [ShowInInspector, ReadOnly] private bool m_IsSynced = false;

        // A client has applied the host's snapshot for this service (it may still be waiting for the world to load)
        [ShowInInspector, ReadOnly] private bool m_HasSnapshot = false;

        /// <summary>
        /// Packets are handled as they arrive. False on a client from joining a room until its world has loaded
        /// from the host's snapshot: until then incoming packets are parked.
        /// </summary>
        public bool IsSynced => m_IsSynced;

        /// <summary>This client has applied the host's snapshot for this service.</summary>
        public bool HasSnapshot => m_HasSnapshot;

        /// <summary>Packets waiting for the sync to finish.</summary>
        public int ParkedCount => m_ParkedUntilSynced.Count;

        /// <summary>Packets that arrived before the sync was done and were dropped, not parked (<see cref="KeepUntilSynced"/>).</summary>
        public int DroppedUntilSynced { get; private set; }

        /// <summary>
        /// Whether a packet with this code that arrives before this client is synced is parked and replayed after the
        /// world has loaded (the default), or dropped. Only for state that a newer packet replaces, sent often
        /// (movement): replaying a few seconds of it would only move a hobbit through where it has been.
        /// </summary>
        protected virtual bool KeepUntilSynced(PacketCodes code) => true;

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

            // Replay out-of-order Sender packets whose turn has come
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
        /// Writes this service's state for a joining client. Called on the host for every service in one go, at the
        /// moment of the snapshot (see <see cref="SyncPacketService"/>): the data must describe the state at that
        /// instant, together with the sequence table written beside it, so it must be produced synchronously.
        /// </summary>
        public abstract void GetSyncPacketData(BinaryWriter writer);

        /// <summary>
        /// Applies the host's snapshot on a client. Packets that arrived before it stay parked until the world has
        /// loaded; those the snapshot already contains are skipped when they are replayed.
        /// </summary>
        public abstract bool SyncUsingPacketDataFromHost(BinaryReader reader);

        /// <summary>
        /// The body of this service's ServiceSync packet, in the layout <see cref="SyncUsingPacket"/> reads:
        /// [service type: byte][count: int32][(actor ID: int32, next sequence ID: int32)...][service data].
        /// The table says, per sender, the first sequence ID the snapshot does not contain.
        /// </summary>
        public byte[] CreateSyncPacket()
        {
            using (var memoryStream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                {
                    writer.Write((byte)ServiceType);
                    writer.Write(m_NextSequenceID.Count);
                    foreach (KeyValuePair<int, int> pair in m_NextSequenceID)
                    {
                        writer.Write(pair.Key);
                        writer.Write(pair.Value);
                    }

                    GetSyncPacketData(writer);
                }

                return memoryStream.ToArray();
            }
        }

        /// <summary>The sequence table as text, for logs.</summary>
        public string DescribeSequenceTable()
        {
            if (m_NextSequenceID.Count == 0)
            {
                return "no packets yet";
            }

            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<int, int> pair in m_NextSequenceID)
            {
                if (text.Length > 0)
                {
                    text.Append(", ");
                }

                text.Append("actor ").Append(pair.Key).Append(" next #").Append(pair.Value);
            }

            return text.ToString();
        }

        /// <summary>
        /// Applies the host's snapshot for this service on a client: its sequence table, then its data. The service
        /// stays un-synced (still parking) until <see cref="FinishSync"/>.
        /// </summary>
        public bool SyncUsingPacket(ServiceSyncNetworkEvent requestSyncNetwork)
        {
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

            // Nothing parked is dropped here. The table now says where the snapshot ends for each sender, and
            // FinishSync replays every parked packet through the synced path, which skips those it covers.
            m_HasSnapshot = true;
            Log($"Applied the host's snapshot ({DescribeSequenceTable()}). {m_ParkedUntilSynced.Count} packet(s) parked so far.");
            return true;
        }

        /// <summary>Marks the service synced without a snapshot: the host, which has the state already.</summary>
        public void SetSynced()
        {
            Log($"Service is now synced.");
            m_IsSynced = true;
        }

        /// <summary>
        /// Ends a client's join, once every service has its snapshot and the world has loaded: marks every service
        /// synced, then replays every packet they parked, in the order they arrived (across services). A replayed
        /// packet goes through the normal path, so one the snapshot already contains (its sequence ID is below the
        /// snapshot's next ID for its sender) is skipped, and the rest are applied in order.
        /// </summary>
        public static (int replayed, int alreadyApplied) FinishSync(IReadOnlyList<ANetworkService> services)
        {
            List<(ANetworkService service, ParkedPacket packet)> parked = new List<(ANetworkService, ParkedPacket)>();
            foreach (ANetworkService service in services)
            {
                service.m_IsSynced = true;
                foreach (ParkedPacket packet in service.m_ParkedUntilSynced)
                {
                    parked.Add((service, packet));
                }

                // Emptied before the replay: the service is synced now, so nothing it replays is parked again here
                service.m_ParkedUntilSynced.Clear();
            }

            parked.Sort((a, b) => a.packet.Arrival.CompareTo(b.packet.Arrival));

            int replayed = 0;
            int alreadyApplied = 0;
            foreach ((ANetworkService service, ParkedPacket packet) in parked)
            {
                Handling handling = service.HandlePacket(packet.NetworkEvent, packet.Sender, service.m_RealtimeLayer.GetLocalPlayer(),
                    packet.SequencedType, packet.SequenceID);
                if (handling == Handling.AlreadyApplied)
                {
                    alreadyApplied++;
                }
                else
                {
                    replayed++;
                }
            }

            foreach (ANetworkService service in services)
            {
                service.Log("Service is now synced with the host.");
            }

            return (replayed, alreadyApplied);
        }

        public void OnReceivePacket(INetworkEvent networkEvent, IPlayer sender, IPlayer receiver,
            SequencedType sequencedType, int sequenceID = 0)
        {
            HandlePacket(networkEvent, sender, receiver, sequencedType, sequenceID);
        }

        private Handling HandlePacket(INetworkEvent networkEvent, IPlayer sender, IPlayer receiver,
            SequencedType sequencedType, int sequenceID)
        {
            PacketCodes code = networkEvent.PacketCode;
            if (!m_IsSynced)
            {
                if (sender.IsLocal)
                {
                    LogError($"Local player is trying to send {code} but we are not synced yet. Discarding.");
                    return Handling.Refused;
                }

                // The handshake's own packets are handled at once. Everything else waits for the world.
                if (code != PacketCodes.SnapshotChunk && code != PacketCodes.ServiceSync && code != PacketCodes.RequestSyncServices && code != PacketCodes.JoinRefused)
                {
                    if (!KeepUntilSynced(code))
                    {
                        DroppedUntilSynced++;
                        return Handling.Refused;
                    }

                    m_ParkedUntilSynced.Add(new ParkedPacket(++s_NextArrival, networkEvent, sender, sequencedType, sequenceID));
                    Log($"Parked {code} #{sequenceID} from actor {sender.ActorID} until the sync is done ({m_ParkedUntilSynced.Count} parked).");
                    return Handling.Parked;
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
                        return Handling.SentToHost;
                    }

                    // We are the host so send it to everyone else and attach them as the original sender
                    int localSequenceID = QueuePacket(code, networkEvent.Serialize(), sender);

                    // Process instantly
                    ProcessNetworkEvent(networkEvent, sender, localSequenceID);
                    return Handling.Processed;
                }

                if (receiver.IsHost)
                {
                    // We received a packet from someone, and we are the host

                    // Send to everyone else
                    int localSequenceID = QueuePacket(code, networkEvent.Serialize(), sender);

                    // Process instantly
                    ProcessNetworkEvent(networkEvent, sender, localSequenceID);
                    return Handling.Processed;
                }

                if (sender.IsHost)
                {
                    // We received a packet from the host, stamped with its sequence ID for this service.
                    // The transports deliver the host's packets reliably and in order, so a lower ID than expected is
                    // one the snapshot already contains (or a copy), and a higher one means some were never sent here.
                    int expected = GetSequenceID(sender.ActorID);
                    if (sequenceID < expected)
                    {
                        Log($"Skipping {code} #{sequenceID} from the host: already applied (expected #{expected}).");
                        return Handling.AlreadyApplied;
                    }

                    if (sequenceID > expected)
                    {
                        string gap = $"{code} #{sequenceID} from the host, but #{expected} was expected: #{expected}-#{sequenceID - 1} never arrived";
                        LogWarning(gap + (ResyncOnGap ? ". Applying it, and reloading the host's world (4.2)." : ". Applying it anyway."));
                        if (ResyncOnGap)
                        {
                            try
                            {
                                HostSequenceGap?.Invoke(this, code, gap);
                            }
                            catch (Exception e)
                            {
                                LogError($"A listener of the gap threw: {e}");
                            }
                        }
                    }

                    SetSequenceID(sender.ActorID, sequenceID + 1);
                    ProcessNetworkEvent(networkEvent, sender, sequenceID);
                    return Handling.Processed;
                }

                // The dispatcher refuses Host-sequenced packets between two clients
                LogWarning($"Ignoring {code} from actor {sender.ActorID}: Host-sequenced packets come from the host.");
                return Handling.Refused;
            }

            if (sequencedType == SequencedType.Sender)
            {
                // If we are the sender, we process the packet then send it to everyone else
                // If we are not the sender, just process it
                if (sender.IsLocal)
                {
                    // We sent this packet so broadcast it to everyone else with our sequence ID
                    int localSequenceID = QueuePacket(code, networkEvent.Serialize());

                    // Process the packet
                    ProcessNetworkEvent(networkEvent, sender, localSequenceID);
                    return Handling.Processed;
                }

                int senderSequenceID = GetSequenceID(sender.ActorID);
                if (sequenceID == senderSequenceID)
                {
                    SetSequenceID(sender.ActorID, ++senderSequenceID);
                    ProcessNetworkEvent(networkEvent, sender, sequenceID);
                    return Handling.Processed;
                }

                if (sequenceID < senderSequenceID)
                {
                    // In the snapshot already, or a copy
                    Log($"Skipping {code} #{sequenceID} from actor {sender.ActorID}: already applied (expected #{senderSequenceID}).");
                    return Handling.AlreadyApplied;
                }

                // We are missing a packet from the sender, so we need to queue it for later processing
                LogWarning(
                    $"Received packet out of order! Expected SequenceID: {senderSequenceID}, but received: {sequenceID} for code: {networkEvent.PacketCode}");
                QueueUnprocessPacket(networkEvent, sequenceID, sender, sequencedType);
                return Handling.Parked;
            }

            if (sequencedType == SequencedType.None)
            {
                // No sequence ID, so the snapshot cannot say whether it contains this one: always applied
                ProcessNetworkEvent(networkEvent, sender, sequenceID);
                return Handling.Processed;
            }

            // SequencedType.Owned is not implemented; the dispatcher refuses such packets before they get here
            LogError($"Received packet with unsupported sequenced type: {sequencedType} for code: {code}");
            return Handling.Refused;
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
            if (FrequentPackets.ShouldLog(networkEvent.PacketCode))
            {
                Log($"Processing packet: {networkEvent.PacketCode} with sequence ID: {sequenceID} from sender: {sender.ActorID}");
            }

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
                m_HasSnapshot = false;
                m_NextSequenceID.Clear();
                m_QueuedPacketsForService.Clear();
                m_UnprocessedPacketsFromService.Clear();
                m_ParkedUntilSynced.Clear();
                DroppedUntilSynced = 0;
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