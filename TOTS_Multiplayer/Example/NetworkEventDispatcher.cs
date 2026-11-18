using RealtimeService.Scripts;
using RealtimeService.Events;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace RealtimeService.Scenes {
    public class NetworkEventDispatcher : MonoBehaviour, IRealtimePacketListener
    {
        public static List<Type> AllNetworkEvents = new List<Type>(); 
        
        
        public readonly struct PacketCallback {
            public readonly Type Type;
            public readonly object Instance;
            public readonly MethodInfo InvokeMethod;
            
            public PacketCallback(Type type, object instance, MethodInfo invokeMethod) {
                Type = type;
                Instance = instance;
                InvokeMethod = invokeMethod;
            }
        }

        public List<ANetworkService> Services => m_Services;
        
        public PacketDatabase PacketDatabase
        {
            get => m_PacketDatabase;
            set => m_PacketDatabase = value;
        }

        [SerializeField]
        private PacketDatabase m_PacketDatabase;
        
        protected IRealtimeLayer m_RealtimeLayer;
        
        protected readonly Dictionary<PacketCodes, List<PacketCallback>> m_ReceivePacketListeners = new();
        private readonly List<ANetworkService> m_Services = new();

        private void Awake() {
            AllNetworkEvents.ForEach(type => {
                var instance = (INetworkEvent)Activator.CreateInstance(type);
                PacketCodes code = instance.PacketCode;
                if (!m_ReceivePacketListeners.ContainsKey(code)) {
                    m_ReceivePacketListeners[code] = new();
                }

                MethodInfo networkEventsRaise = typeof(NetworkEvents<>).MakeGenericType(type).GetMethod("Raise");
                PacketCallback packetCallback = new PacketCallback(type, null, networkEventsRaise);
                m_ReceivePacketListeners[code].Add(packetCallback);
            });
            
            BroadcastNetworkEvent.ListenForBroadcasts(OnLocalPlayerRequestSendingPacket);
            PlayerPropertiesChangedNetworkEvent.ListenForBroadcasts(OnPlayerPropertiesBroadcasted);
            RoomPropertiesChangesNetworkEvent.ListenForBroadcasts(OnRoomPropertiesBroadcasted);
            
            
            m_RealtimeLayer = GetComponentInChildren<IRealtimeLayer>(false);
            m_RealtimeLayer.AddOnReceivePacketListener(this);
        }

        private void OnDestroy() {
            BroadcastNetworkEvent.StopListeningForBroadcasts(OnLocalPlayerRequestSendingPacket);
            PlayerPropertiesChangedNetworkEvent.StopListeningForBroadcasts(OnPlayerPropertiesBroadcasted);
            RoomPropertiesChangesNetworkEvent.StopListeningForBroadcasts(OnRoomPropertiesBroadcasted);
            
            m_RealtimeLayer.RemoveOnReceivePacketListener(this);
        }

        public void OnReceivePacketFromLayer(BinaryReader reader, Packet packet, PacketCodes code) {
            // Check if the person that sent this packet is allowed to send it to us
            if (!HasPermissionForCode(code, packet.Sender.IsHost, packet.Receiver.IsHost, out SequencedType sequencedType)) {
                Log("Local player is ignoring packet: " + code);
                return;
            }
            
            // Pre-send callbacks belong to the sender (they run chat commands, for example), so they are not invoked here.
            // The packet goes straight to every service that listens for it.
            INetworkEvent networkEvent = null;
            for (var i = 0; i < m_Services.Count; i++)
            {
                var service = m_Services[i];
                if (!service.TryGetListeners(code, out List<PacketCallback> listeners) || listeners.Count == 0)
                {
                    continue;
                }

                if (networkEvent == null)
                {
                    // The reader can only be consumed once, so every service shares the one event
                    networkEvent = CreateNewNetworkEvent(packet, listeners[0].Type, reader);
                }

                if (FrequentPackets.ShouldLog(code))
                {
                    Log($"Received packet {code} for service: " + service.GetType().Name);
                }

                service.OnReceivePacket(networkEvent, packet.Sender, packet.Receiver, sequencedType, packet.SequenceID);
            }
        }

        public Packet CreatePacket()
        {
            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            Packet packet = new Packet(local, local, 0, local);
            return packet;
        }
        
        /// <summary>
        /// Local player tried broadcasting a packet to the network.
        /// According to the type of packet we need to decide what to do with it
        /// ie: Its a host only packet, so we need to check if the local player is a host
        /// ie: Its using host sequencing, so send it to the host and don't process it until they send it back
        /// ie: Its player sequencing so process it now and send ti everyone else
        /// </summary>
        public void OnLocalPlayerRequestSendingPacket(Type type, List<object> args) {
            Packet packet = CreatePacket();
            args.Insert(0, packet);
            object[] argsArray = args.ToArray();
            INetworkEvent networkEvent = (INetworkEvent)Activator.CreateInstance(type, argsArray);
            
            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            PacketCodes code = networkEvent.PacketCode;
            
            if(!m_PacketDatabase.TryGetAuthority(code, out Authority authority, out SequencedType sequencedType)) {
                LogError("Packet not found in PacketDatabase: " + code);
                return;
            }

            // Don't send what every receiver is going to refuse.
            // (Only the authority is checked here. The receive-side sequencing check does not apply to a sender:
            // a client sends Host-sequenced packets to the host.)
            if (authority == Authority.None) {
                LogError("Authority is None for code: " + code);
                return;
            }

            if (authority == Authority.OnlyHost && !local.IsHost) {
                LogWarning($"Not sending packet {code}: only the host may send it.");
                return;
            }

            if (sequencedType == SequencedType.Owned) {
                LogError($"Packet {code} is registered with SequencedType.Owned, which is not implemented. Not sending it.");
                return;
            }

            for (var i = 0; i < m_Services.Count; i++)
            {
                var service = m_Services[i];
                if (!service.TryGetPreSendRequestCallback(code, out PacketCallback callback))
                {
                    continue;
                }
                
                // If the service has a pre-send request callback then we invoke it
                // This allows the service to modify the packet before it is sent
                Log("Invoking pre-send request callback for service: " + service.GetType().Name);
                object result = callback.InvokeMethod.Invoke(callback.Instance, new object[] { networkEvent });
                if (result is bool shouldSend && shouldSend)
                {
                    for (var j = 0; j < m_Services.Count; j++)
                    {
                        var service2 = m_Services[j];
                        if (service2.TryGetListeners(code, out _))
                        {
                            service2.OnReceivePacket(networkEvent, local, local, sequencedType);
                        }
                    }
                }
                else
                {
                    Log("Service " + service.GetType().Name + " has cancelled the packet: " + code);
                }
                
                break;
            }
        }

        /// <summary>
        /// What this does:
        /// - MessageNetworkEvent instance = new MessageNetworkEvent(packet);
        /// - NetworkEvents<MessageNetworkEvent/>.Raise(instance);
        ///
        /// This will invoke anything doing this
        /// -NetworkEvents<MessageNetworkEvent/>.Listen(OnReceiveMessageEvent);
        /// </summary>
        public void ProcessNetworkEvent(INetworkEvent packet)
        {
            if(m_ReceivePacketListeners.TryGetValue(packet.PacketCode, out var callbacks)){
                foreach (PacketCallback pair in callbacks)
                {
                    MethodInfo raiseStaticMethodInfo = pair.InvokeMethod; // NetworkEvents<T>.Raise(instance);
                    raiseStaticMethodInfo.Invoke(pair.Instance, new object[] { packet });
                }
            }
        }

        public INetworkEvent CreateNewNetworkEvent(Packet packet, Type type, BinaryReader reader)
        {
            INetworkEvent instance = (INetworkEvent)Activator.CreateInstance(type, packet, reader); // new T(packet, localPlayerIsHost);
            return instance;
        }

        private void OnPlayerPropertiesBroadcasted(IRealtimePlayerProperties arg2)
        {
            m_RealtimeLayer.SetLocalPlayerDetails(arg2);
        }

        private void OnRoomPropertiesBroadcasted(IRealtimeRoomProperties obj)
        {
            m_RealtimeLayer.SetRoomProperties(obj);
        }

        /// <summary>
        /// Adds every <see cref="INetworkEvent"/> type in the assembly to <see cref="AllNetworkEvents"/>.
        /// Must run before a NetworkEventDispatcher is created, since its Awake reads the list.
        /// The event structs' [RuntimeInitializeOnLoadMethod] Init methods cannot be relied on for this:
        /// Unity only runs that attribute for assemblies that were part of the player build, not for BepInEx plugins.
        /// </summary>
        public static void RegisterNetworkEvents(Assembly assembly) {
            Type[] types;
            try {
                types = assembly.GetTypes();
            } catch (ReflectionTypeLoadException e) {
                types = e.Types.Where(t => t != null).ToArray();
            }

            foreach (Type type in types) {
                if (!type.IsValueType || !typeof(INetworkEvent).IsAssignableFrom(type)) {
                    continue; // events are structs; Awake creates a default instance to read the packet code
                }

                if (!AllNetworkEvents.Contains(type)) {
                    AllNetworkEvents.Add(type);
                }
            }
        }

        private bool HasPermissionForCode(
            PacketCodes code,
            bool senderIsHost,
            bool receiverIsHost,
            out SequencedType sequencedType
        ) {
            if(!m_PacketDatabase.TryGetAuthority(code, out Authority authority, out sequencedType)) {
                LogError("Packet not found in PacketDatabase: " + code);
                return false;
            }

            if (authority == Authority.None) {
                LogError("Authority is None for code: " + code);
                return false;
            }
            
            if (!DidSenderHavePermissionToSendPacket(authority, senderIsHost, receiverIsHost)) {
                LogWarning($"Sender does not have permission to send packet: {code}. Authority: {authority}, SenderIsHost: {senderIsHost}, ReceiverIsHost: {receiverIsHost}");
                return false;
            }
            
            if (!ShouldIHaveReceivedThisSendPacket(sequencedType, senderIsHost, receiverIsHost)) {
                LogWarning($"Should not have received packet: {code}. SequencedType: {sequencedType}, SenderIsHost: {senderIsHost}, ReceiverIsHost: {receiverIsHost}");
                return false;
            }

            return true;
        }

        private bool ShouldIHaveReceivedThisSendPacket(SequencedType sequencedType, bool senderIsHost, bool receiverIsHost)
        {
            switch (sequencedType) {
                case SequencedType.None:
                    // This packet is not sequenced so anyone can send this packet to anyone
                    return true;
                case SequencedType.Sender:
                    // I can receive this from anyone and verify if the sequence id is correct down the line
                    return true;
                case SequencedType.Host:
                    // This packet is sequenced so it should only be sent to the host
                    return receiverIsHost || senderIsHost;
                case SequencedType.Owned:
                    // Not implemented: it needs network objects (an owner to take the sequence from), which are dormant.
                    // No packet is registered with it. Refuse rather than throw out of the transport's callback.
                    return false;
                default:
                    throw new ArgumentOutOfRangeException(nameof(sequencedType), sequencedType, "Unknown sequenced type.");
            }
        }

        private static bool DidSenderHavePermissionToSendPacket(Authority authority, bool senderIsHost, bool receiverIsHost) {
            switch (authority) {
                case Authority.Everyone:
                    // Anyone can send this packet
                    return true;
                case Authority.OnlyHost:
                    // If the host sent us this packet then always accept it
                    if (senderIsHost) {
                        return true;
                    }
                    
                    // Only I can send those!
                    if (receiverIsHost) {
                        return false;
                    }

                    // Ignore this packet.
                    return false;
                default:
                    throw new ArgumentOutOfRangeException(nameof(authority), authority, "Unknown authority type.");
            }
        }
        
        private void Log(string message)
        {
            m_RealtimeLayer.Log($"[{GetType().Name}] {message}");
        }

        private void LogError(string message)
        {
            m_RealtimeLayer.LogError($"[{GetType().Name}] {message}");
        }

        private void LogWarning(string message)
        {
            m_RealtimeLayer.LogWarning($"[{GetType().Name}] {message}");
        }

        public void AddService(ANetworkService service)
        {
            m_Services.Add(service);
        }
    }
}

