using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Cysharp.Threading.Tasks;
using LiteNetLib;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Service;

namespace RealtimeService.Scripts.DirectLayer
{
    /// <summary>
    /// Backlog 6.5: IRealtimeLayer with no service between the players. The host-relay protocol (<see cref="HostRelayService"/>)
    /// over UDP, with LiteNetLib (MIT): the host's game listens on a port (<c>Direct</c> / <c>Port</c>, 7777), every other
    /// game connects to the host's address.
    ///
    /// The room's name is the host's address on its network ("192.168.1.20:7777"): that is what the others type to join,
    /// so a join, a rejoin after a drop and the room list all work with it. On the internet the host's router must pass
    /// the port to the host's computer (a forwarded port); nothing here gets through a router by itself.
    ///
    /// Nobody vouches for who connects (unlike Steam): a client's user ID is the one it claims in its Hello (the install's
    /// <c>Multiplayer</c> / <c>Player Id</c>), and a room password (5.9 part 2) is the guard.
    ///
    /// Split over two files: this one (connections, create, join) and Browsing (rooms on the local network).
    /// </summary>
    public partial class DirectService : HostRelayService
    {
        public const int DefaultPort = 7777;

        // Every connection asks with this key; anything else knocking on the port is turned away. The protocol version is
        // checked in the Hello instead, so a different version is told why.
        private const string ConnectionKey = "TOTS.Multiplayer.Direct";

        // A reliable channel holding more packets than this counts as full: the rest waits in the relay's outbox
        private const int ReliableQueueLimit = 1024;

        // How long a lingering close waits for what was sent last (a refusal) to arrive
        private const float LingerSeconds = 1f;

        private sealed class Lingering
        {
            public NetPeer Peer;
            public float CloseAt;
        }

        private NetManager m_Net;
        private readonly List<Lingering> m_Lingering = new List<Lingering>();
        private string m_FallbackUserID;

        // Test aid (SimulateDrop): joins get no answer until this time (realtimeSinceStartup), and a simulated drop is
        // noticed on this side at m_SimulatedDropNoticeAt
        private float m_SimulatedOutageUntil = -1f;
        private float m_SimulatedDropNoticeAt = -1f;

        // An address nothing answers at (RFC 5737's TEST-NET-1): where a join goes during a simulated outage, so it fails
        // as one does with the network away, through LiteNetLib's own "no answer"
        private const string UnansweredAddress = "192.0.2.1";

        protected override string LayerName { get { return "DirectService"; } }

        protected override bool TransportValid { get { return true; } }

        protected override string LocalUserID
        {
            get
            {
                if (!string.IsNullOrEmpty(LocalUserIDClaim))
                {
                    return LocalUserIDClaim;
                }

                if (m_FallbackUserID == null)
                {
                    m_FallbackUserID = Guid.NewGuid().ToString("N");
                    LogWarning("No player ID was set: using " + m_FallbackUserID + " for this session only.");
                }

                return m_FallbackUserID;
            }
        }

        /// <summary>The port this game hosts on (the config's, else the default).</summary>
        private int Port
        {
            get { return m_Config != null && m_Config.Port > 0 && m_Config.Port < 65536 ? m_Config.Port : DefaultPort; }
        }

        /// <summary>No service to connect to: ready at once.</summary>
        public override UniTask<Result> ConnectToServer()
        {
            if (m_Connected)
            {
                return UniTask.FromResult(Result.Success);
            }

            m_Connected = true;
            Log("Direct connections ready: rooms hosted here listen on port " + Port + ".");
            NotifyConnectionChanged(ConnectionResult.Connected());
            return UniTask.FromResult(Result.Success);
        }

        /// <param name="roomName">Not used for the name: the room is named by this computer's address and port.</param>
        public override UniTask<Result> CreateRoom(string roomName = null)
        {
            Result ready = CheckReadyForRoom("create a room");
            if (!ready)
            {
                return UniTask.FromResult(ready);
            }

            int port = Port;
            NetManager net = NewManager(new RoomListener(this));
            net.UnconnectedMessagesEnabled = true; // answers the local network's room list (Browsing)
            net.BroadcastReceiveEnabled = true;
            bool listening;
            try
            {
                listening = net.Start(port);
            }
            catch (Exception e)
            {
                LogWarning("Could not listen on port " + port + ": " + e.Message);
                listening = false;
            }

            if (!listening)
            {
                StopManager(net);
                string reason = "Could not open port " + port + " for the room: another program, or another copy of the game, uses it. Close it, or change Direct / Port.";
                LogError(reason);
                return UniTask.FromResult(Result.PermanentFailure(ErrorRoomNameTaken, reason));
            }

            m_Net = net;
            string address = LocalAddress() + ":" + port;
            HostBeginRoom(address, ClampMaxPlayers(m_Config != null ? m_Config.MaxPlayers : 10));
            Log("Created room: " + address + " (listening on port " + port + "; on this transport a room is named by its address" +
                (string.IsNullOrEmpty(roomName) || roomName == address ? "" : ", not '" + roomName + "'") + ")");
            HostRoomReady();
            return UniTask.FromResult(Result.Success);
        }

        /// <param name="roomName">The host's address: "192.168.1.20", "192.168.1.20:7777", or a host name with a port.</param>
        public override async UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                return Result.Failure(-1, "No address to join.");
            }

            if (CurrentRoom != null && CurrentRoom.Name == roomName)
            {
                return Result.Success; // already there
            }

            Result ready = CheckReadyForRoom("join a room");
            if (!ready)
            {
                return ready;
            }

            string host;
            int port;
            if (!TryParseAddress(roomName.Trim(), out host, out port))
            {
                string bad = "\"" + roomName + "\" is not an address. Type the host's address, like 192.168.1.20 or 192.168.1.20:" + DefaultPort + ".";
                LogError(bad);
                return Result.PermanentFailure(ErrorRoomNotFound, bad);
            }

            if (SimulatedOutageSecondsLeft > 0)
            {
                LogWarning("Test aid: the network is away for " + SimulatedOutageSecondsLeft.ToString("0.0") + " s more; this join will get no answer.");
                host = UnansweredAddress;
            }

            m_RoomOperationRunning = true;
            try
            {
                NetManager net = NewManager(new RoomListener(this));
                if (!net.Start())
                {
                    StopManager(net);
                    return Result.Failure(-1, "Could not open a network socket to connect with.");
                }

                m_Net = net;
                NetPeer peer;
                try
                {
                    peer = net.Connect(host, port, ConnectionKey);
                }
                catch (Exception e)
                {
                    CloseRoomTransport();
                    string unknown = "Could not find the host \"" + host + "\": " + e.Message;
                    LogError(unknown);
                    // With the network away a host name cannot be looked up either
                    return RetryableWhileRejoining(roomName, Result.PermanentFailure(ErrorRoomNotFound, unknown));
                }

                if (peer == null)
                {
                    CloseRoomTransport();
                    return Result.Failure(-1, "Could not start a connection to " + host + ":" + port + ".");
                }

                Log("Connecting to the host at " + host + ":" + port + ".");
                ClientBeginJoin(peer.Id, peer, "the host at " + host + ":" + port);

                // OnPeerConnected sends the Hello; the host's Welcome (or anything going wrong) finishes the join
                return await ClientAwaitWelcome(roomName);
            }
            finally
            {
                m_RoomOperationRunning = false;
            }
        }

        protected override void OnDestroy()
        {
            StopBrowsingManager();
            base.OnDestroy();
        }

        #region The relay's transport

        protected override void TransportReceive()
        {
            if (m_Net == null)
            {
                return;
            }

            m_Net.PollEvents();

            float now = UnityEngine.Time.realtimeSinceStartup;
            for (int i = m_Lingering.Count - 1; i >= 0; i--)
            {
                if (now >= m_Lingering[i].CloseAt)
                {
                    m_Net.DisconnectPeer(m_Lingering[i].Peer);
                    m_Lingering.RemoveAt(i);
                }
            }
        }

        protected override RelaySendStatus TransportSend(RelayPeer peer, byte[] message, bool reliable)
        {
            if (m_SimulatedDropNoticeAt >= 0f)
            {
                return RelaySendStatus.Sent; // lost on the way, as everything is in a real drop
            }

            NetPeer link = peer.Link as NetPeer;
            if (link == null || (link.ConnectionState & ConnectionState.Connected) == 0)
            {
                return RelaySendStatus.Failed;
            }

            if (!reliable)
            {
                // An unreliable packet must fit one datagram; a larger one goes reliably, like a large frame does
                link.Send(message, message.Length > link.GetMaxSinglePacketSize(DeliveryMethod.Unreliable) ? DeliveryMethod.ReliableOrdered : DeliveryMethod.Unreliable);
                return RelaySendStatus.Sent;
            }

            if (link.GetPacketsCountInReliableQueue(0, true) > ReliableQueueLimit)
            {
                return RelaySendStatus.Full;
            }

            link.Send(message, DeliveryMethod.ReliableOrdered);
            return RelaySendStatus.Sent;
        }

        protected override void TransportClosePeer(RelayPeer peer, string reason, bool linger)
        {
            NetPeer link = peer.Link as NetPeer;
            if (link == null || m_Net == null)
            {
                return;
            }

            if (linger)
            {
                m_Lingering.Add(new Lingering { Peer = link, CloseAt = UnityEngine.Time.realtimeSinceStartup + LingerSeconds });
                return;
            }

            m_Net.DisconnectPeer(link);
        }

        protected override long TransportPing(RelayPeer peer)
        {
            NetPeer link = peer.Link as NetPeer;
            return link != null && (link.ConnectionState & ConnectionState.Connected) != 0 ? link.RoundTripTime : -1;
        }

        protected override void TransportCloseRoom(bool wasHost)
        {
            NetManager net = m_Net;
            m_Net = null;
            m_Lingering.Clear();
            m_SimulatedDropNoticeAt = -1f;
            StopManager(net); // tells every connection it is closing
        }

        protected override void OnServiceUpdate()
        {
            ServiceBrowsing(); // Browsing: the local network's rooms

            if (m_SimulatedDropNoticeAt >= 0f && UnityEngine.Time.realtimeSinceStartup >= m_SimulatedDropNoticeAt)
            {
                m_SimulatedDropNoticeAt = -1f;
                if (IsClientRole && HostPeer != null)
                {
                    ClientHostDisconnected(Describe(DisconnectReason.Timeout, null) + " (test aid)", false, true);
                }
            }
        }

        #endregion

        #region Test aid

        /// <summary>
        /// Test aid (BACKLOG 4.4): drops this client's connection to its host as a network failure would, and keeps the
        /// network away for <paramref name="seconds"/> from now (joins get no answer meanwhile). The socket closes without
        /// a word, so the host times the player out with LiteNetLib's own timeout; LiteNetLib's loss simulation is not in
        /// its release build, so this side's own timeout is reported here after the same time. Returns false when this game
        /// is no client in a room (only the outage is set then). <paramref name="noticeSeconds"/>: when this side notices
        /// instead (a socket error is noticed at once), so it can come back before the host has noticed.
        /// </summary>
        public bool SimulateDrop(float seconds, float noticeSeconds = -1f)
        {
            m_SimulatedOutageUntil = UnityEngine.Time.realtimeSinceStartup + Math.Max(0f, seconds);
            if (!IsClientRole || CurrentRoom == null || m_Net == null || m_SimulatedDropNoticeAt >= 0f)
            {
                return false;
            }

            LogWarning("Test aid: simulating a lost connection (the socket closes without a word; the network is away for " + seconds.ToString("0.#") + " s).");
            int timeout = m_Net.DisconnectTimeout;
            try
            {
                m_Net.Stop(false); // no goodbye: to the host this player just goes quiet
            }
            catch (Exception e)
            {
                LogWarning("Error while closing the network socket: " + e.Message);
            }

            m_SimulatedDropNoticeAt = UnityEngine.Time.realtimeSinceStartup + (noticeSeconds >= 0f ? noticeSeconds : timeout / 1000f);
            return true;
        }

        /// <summary>Seconds left of a simulated outage (SimulateDrop), 0 when none.</summary>
        public double SimulatedOutageSecondsLeft
        {
            get { return Math.Max(0.0, m_SimulatedOutageUntil - UnityEngine.Time.realtimeSinceStartup); }
        }

        #endregion

        #region LiteNetLib's events (from PollEvents, on the main thread)

        /// <summary>LiteNetLib's events for one room's manager.</summary>
        private sealed class RoomListener : INetEventListener
        {
            private readonly DirectService m_Owner;

            public RoomListener(DirectService owner)
            {
                m_Owner = owner;
            }

            public void OnConnectionRequest(ConnectionRequest request)
            {
                m_Owner.OnConnectionRequest(request);
            }

            public void OnPeerConnected(NetPeer peer)
            {
                m_Owner.OnPeerConnected(peer);
            }

            public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
            {
                m_Owner.OnPeerDisconnected(peer, disconnectInfo);
            }

            public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
            {
                m_Owner.OnNetworkReceive(peer, reader);
            }

            public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
            {
                m_Owner.OnRoomUnconnected(remoteEndPoint, reader);
            }

            public void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
            {
                m_Owner.LogWarning("Network error with " + endPoint + ": " + socketError);
            }

            public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
            {
            }
        }

        private void OnConnectionRequest(ConnectionRequest request)
        {
            string refusal;
            if (!HostCanAdmit(out refusal))
            {
                Log("Refusing a connection from " + request.RemoteEndPoint + ": " + refusal + ".");
                request.Reject(Encoding.UTF8.GetBytes(refusal));
                return;
            }

            NetPeer peer = request.AcceptIfKey(ConnectionKey);
            if (peer == null)
            {
                Log("Turned away a connection from " + request.RemoteEndPoint + " that is not this mod's.");
                return;
            }

            HostAddPeer(peer.Id, peer, null, peer.ToString(), OperationTimeoutSeconds + HelloTimeoutSeconds);
        }

        private void OnPeerConnected(NetPeer peer)
        {
            if (IsHostRole)
            {
                HostPeerConnected(HostFindPeer(peer.Id));
            }
            else if (IsClientRole && HostPeer != null && HostPeer.Link == peer)
            {
                ClientConnectedToHost();
            }
        }

        private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            string why = Describe(info);
            if (IsHostRole)
            {
                HostPeerDisconnected(peer.Id, why);
                return;
            }

            if (IsClientRole && HostPeer != null && HostPeer.Link == peer)
            {
                // While joining: nobody at that address, or turned away: trying again will not help (except while rejoining
                // after a drop, HostRelayService). In the room: the connection died (no word from the host) rather than the
                // host closing it, so the game tries to get back in.
                bool permanent = info.Reason == DisconnectReason.ConnectionFailed || info.Reason == DisconnectReason.ConnectionRejected
                                 || info.Reason == DisconnectReason.HostUnreachable || info.Reason == DisconnectReason.UnknownHost;
                bool lost = info.Reason == DisconnectReason.Timeout || info.Reason == DisconnectReason.HostUnreachable
                            || info.Reason == DisconnectReason.NetworkUnreachable;
                ClientHostDisconnected(why, permanent, lost);
            }
        }

        private void OnNetworkReceive(NetPeer peer, NetPacketReader reader)
        {
            byte[] message = reader.GetRemainingBytes();
            reader.Recycle();

            if (IsHostRole)
            {
                PeerReceived(HostFindPeer(peer.Id), message, 0, message.Length);
            }
            else if (HostPeer != null && HostPeer.Link == peer)
            {
                PeerReceived(HostPeer, message, 0, message.Length);
            }
        }

        private static string Describe(DisconnectInfo info)
        {
            string extra = null;
            if (info.AdditionalData != null && info.AdditionalData.AvailableBytes > 0)
            {
                try
                {
                    extra = Encoding.UTF8.GetString(info.AdditionalData.GetRemainingBytes());
                }
                catch (Exception)
                {
                    extra = null;
                }
            }

            string described = Describe(info.Reason, extra);
            return described == info.Reason.ToString() && info.SocketErrorCode != SocketError.Success
                ? described + " (" + info.SocketErrorCode + ")"
                : described;
        }

        private static string Describe(DisconnectReason reason, string extra)
        {
            switch (reason)
            {
                case DisconnectReason.ConnectionFailed:
                    return "no answer from that address. Check the address, that the host is hosting, and on the internet that the host's port is open (forwarded on their router)";
                case DisconnectReason.ConnectionRejected:
                    return "the host turned the connection away" + (string.IsNullOrEmpty(extra) ? "" : " (" + extra + ")");
                case DisconnectReason.Timeout:
                    return "the connection timed out";
                case DisconnectReason.RemoteConnectionClose:
                    return "the other side closed the connection";
                case DisconnectReason.HostUnreachable:
                case DisconnectReason.NetworkUnreachable:
                    return "that address cannot be reached from this network";
                case DisconnectReason.UnknownHost:
                    return "no computer has that name";
                default:
                    return reason.ToString();
            }
        }

        #endregion

        private NetManager NewManager(INetEventListener listener)
        {
            NetManager net = new NetManager(listener);
            net.AutoRecycle = false;     // OnNetworkReceive recycles once it has copied the bytes
            net.UnsyncedEvents = false;  // events only from PollEvents, on the main thread
            net.DisconnectTimeout = 10000;
            return net;
        }

        private void StopManager(NetManager net)
        {
            if (net == null)
            {
                return;
            }

            try
            {
                net.Stop(true);
            }
            catch (Exception e)
            {
                LogWarning("Error while closing the network socket: " + e.Message);
            }
        }

        /// <summary>"host", "host:port" or "[ipv6]:port"; the default port when none is given.</summary>
        internal static bool TryParseAddress(string text, out string host, out int port)
        {
            host = null;
            port = DefaultPort;
            if (string.IsNullOrEmpty(text) || text.IndexOf(' ') >= 0)
            {
                return false;
            }

            string portText = null;
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                int close = text.IndexOf(']');
                if (close < 0)
                {
                    return false;
                }

                host = text.Substring(1, close - 1);
                if (close + 1 < text.Length)
                {
                    if (text[close + 1] != ':')
                    {
                        return false;
                    }
                    portText = text.Substring(close + 2);
                }
            }
            else
            {
                int colon = text.LastIndexOf(':');
                if (colon >= 0 && text.IndexOf(':') == colon)
                {
                    host = text.Substring(0, colon);
                    portText = text.Substring(colon + 1);
                }
                else
                {
                    host = text; // a bare host name, an IPv4 address, or an IPv6 address without a port
                }
            }

            if (string.IsNullOrEmpty(host))
            {
                return false;
            }

            if (portText != null && (!int.TryParse(portText, out port) || port < 1 || port > 65535))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// This computer's address on its local network, as the others there would type it: an IPv4 address of a network
        /// that is up, one with a gateway first. 127.0.0.1 when there is none.
        /// </summary>
        internal static string LocalAddress()
        {
            try
            {
                string withoutGateway = null;
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up
                        || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback
                        || adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    IPInterfaceProperties properties = adapter.GetIPProperties();
                    bool hasGateway = false;
                    foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
                    {
                        if (gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any))
                        {
                            hasGateway = true;
                        }
                    }

                    foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(unicast.Address))
                        {
                            continue;
                        }

                        if (hasGateway)
                        {
                            return unicast.Address.ToString();
                        }

                        if (withoutGateway == null)
                        {
                            withoutGateway = unicast.Address.ToString();
                        }
                    }
                }

                if (withoutGateway != null)
                {
                    return withoutGateway;
                }
            }
            catch (Exception)
            {
                // Mono's adapter list can fail on some systems: the host name's addresses instead
            }

            try
            {
                foreach (IPAddress address in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                    {
                        return address.ToString();
                    }
                }
            }
            catch (Exception)
            {
            }

            return "127.0.0.1";
        }
    }
}
