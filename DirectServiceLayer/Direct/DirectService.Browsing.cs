using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Cysharp.Threading.Tasks;
using LiteNetLib;
using RealtimeService.Scripts.HostRelay;

namespace RealtimeService.Scripts.DirectLayer
{
    /// <summary>
    /// BACKLOG 5.9 part 3 on the Direct transport: the public rooms of the local network. There is no service to list
    /// rooms, so a game browsing asks the network: every <see cref="BrowseIntervalSeconds"/> it broadcasts a question to the
    /// hosting port (and asks this computer directly, for a second copy of the game on it), and every game hosting a
    /// public room answers with the room's listing. A room is listed under the address its answer came from, which is
    /// what joining needs. A host on another port, or beyond a router, is not found: join it by its address.
    /// </summary>
    public partial class DirectService : IRoomBrowser
    {
        private const float BrowseIntervalSeconds = 2f;
        private const float ListingLifetimeSeconds = 6.5f;

        private static readonly byte[] DiscoveryQuestion = Encoding.ASCII.GetBytes("TOTSMP?");
        private static readonly byte[] DiscoveryAnswer = Encoding.ASCII.GetBytes("TOTSMP!");

        private sealed class SeenRoom
        {
            public RoomListing Listing;
            public float SeenAt;
        }

        private HostedRoomListing m_HostedListing = new HostedRoomListing();
        private bool m_Browsing;
        private NetManager m_Browse;
        private float m_NextBrowseAt;
        private readonly Dictionary<string, SeenRoom> m_Seen = new Dictionary<string, SeenRoom>();
        private DateTime m_ListUpdatedUtc = DateTime.MinValue;

        public bool IsBrowsing { get { return m_Browsing && IsConnected && !HasJoinedRoom; } }

        public DateTime ListUpdatedUtc { get { return m_ListUpdatedUtc; } }

        public bool? CurrentRoomListed { get { return IsHosting ? m_HostedListing.Public : (bool?)null; } }

        public List<RoomListing> GetListedRooms()
        {
            if (!IsBrowsing)
            {
                return new List<RoomListing>();
            }

            return m_Seen.Values.Select(r => new RoomListing
            {
                Name = r.Listing.Name,
                PlayerCount = r.Listing.PlayerCount,
                MaxPlayers = r.Listing.MaxPlayers,
                IsOpen = r.Listing.IsOpen,
                Properties = new Dictionary<string, string>(r.Listing.Properties),
            }).ToList();
        }

        public UniTask<Result> StartBrowsing()
        {
            if (!IsConnected)
            {
                return UniTask.FromResult(Result.Failure(-1, "Not connected."));
            }

            if (HasJoinedRoom)
            {
                return UniTask.FromResult(Result.Failure(-1, "In a room: the room list is for players in none."));
            }

            if (!m_Browsing)
            {
                NetManager browse = NewManager(new BrowseListener(this));
                browse.UnconnectedMessagesEnabled = true;
                if (!browse.Start())
                {
                    StopManager(browse);
                    return UniTask.FromResult(Result.Failure(-1, "Could not open a network socket to look for rooms."));
                }

                m_Browse = browse;
                m_Browsing = true;
                m_NextBrowseAt = 0f;
                m_Seen.Clear();
                Log("Looking for public rooms on the local network (port " + Port + ").");
            }

            return UniTask.FromResult(Result.Success);
        }

        public void StopBrowsing()
        {
            m_Browsing = false;
            m_Seen.Clear();
            StopBrowsingManager();
        }

        public void SetHostedRoomListing(HostedRoomListing listing)
        {
            m_HostedListing = listing != null ? listing.Copy() : new HostedRoomListing();
        }

        private void StopBrowsingManager()
        {
            NetManager browse = m_Browse;
            m_Browse = null;
            StopManager(browse);
        }

        // From Update
        private void ServiceBrowsing()
        {
            if (!m_Browsing)
            {
                return;
            }

            if (!IsConnected || HasJoinedRoom || m_Browse == null)
            {
                StopBrowsing();
                return;
            }

            m_Browse.PollEvents();

            float now = UnityEngine.Time.realtimeSinceStartup;
            List<string> expired = null;
            foreach (KeyValuePair<string, SeenRoom> pair in m_Seen)
            {
                if (now - pair.Value.SeenAt > ListingLifetimeSeconds)
                {
                    (expired ?? (expired = new List<string>())).Add(pair.Key);
                }
            }

            if (expired != null)
            {
                foreach (string name in expired)
                {
                    m_Seen.Remove(name);
                }
                m_ListUpdatedUtc = DateTime.UtcNow;
            }

            if (now < m_NextBrowseAt)
            {
                return;
            }

            m_NextBrowseAt = now + BrowseIntervalSeconds;
            byte[] question = BuildQuestion();
            try
            {
                m_Browse.SendBroadcast(question, Port);
            }
            catch (Exception e)
            {
                LogWarning("Could not ask the local network for rooms: " + e.Message);
            }

            try
            {
                m_Browse.SendUnconnectedMessage(question, new IPEndPoint(IPAddress.Loopback, Port));
            }
            catch (Exception)
            {
                // Only for a second copy on this computer
            }
        }

        private static byte[] BuildQuestion()
        {
            byte[] question = new byte[DiscoveryQuestion.Length + 4];
            Buffer.BlockCopy(DiscoveryQuestion, 0, question, 0, DiscoveryQuestion.Length);
            BitConverter.GetBytes(RelayWire.ProtocolVersion).CopyTo(question, DiscoveryQuestion.Length);
            return question;
        }

        private static bool StartsWith(byte[] data, byte[] prefix)
        {
            if (data == null || data.Length < prefix.Length)
            {
                return false;
            }

            for (int i = 0; i < prefix.Length; i++)
            {
                if (data[i] != prefix[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The hosting game's room manager got a datagram from outside the room: a room list's question.</summary>
        private void OnRoomUnconnected(IPEndPoint remote, NetPacketReader reader)
        {
            byte[] data = reader.GetRemainingBytes();
            reader.Recycle();

            if (!IsHosting || !m_HostedListing.Public || m_Net == null || !StartsWith(data, DiscoveryQuestion))
            {
                return;
            }

            IRoom room = CurrentRoom;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(DiscoveryAnswer);
                writer.Write(RelayWire.ProtocolVersion);
                writer.Write(Port);
                writer.Write(room.Name);
                writer.Write(room.Players != null ? room.Players.Count : 1);
                writer.Write(room.Properties != null ? room.Properties.MaxPlayers : 0);
                writer.Write(room.Properties == null || room.Properties.IsOpen);
                Dictionary<string, string> properties = m_HostedListing.Properties ?? new Dictionary<string, string>();
                writer.Write(properties.Count);
                foreach (KeyValuePair<string, string> pair in properties)
                {
                    writer.Write(pair.Key ?? "");
                    writer.Write(pair.Value ?? "");
                }

                writer.Flush();
                byte[] answer = stream.ToArray();
                if (answer.Length <= 1200) // one datagram
                {
                    m_Net.SendUnconnectedMessage(answer, remote);
                }
                else
                {
                    LogWarning("The room's listing is too long to answer a room list with.");
                }
            }
        }

        /// <summary>LiteNetLib's events for the room list's own socket: only answers from hosts arrive there.</summary>
        private sealed class BrowseListener : INetEventListener
        {
            private readonly DirectService m_Owner;

            public BrowseListener(DirectService owner)
            {
                m_Owner = owner;
            }

            public void OnConnectionRequest(ConnectionRequest request)
            {
                request.Reject();
            }

            public void OnPeerConnected(NetPeer peer)
            {
            }

            public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
            {
            }

            public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
            {
                reader.Recycle();
            }

            public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
            {
                m_Owner.OnBrowseAnswer(remoteEndPoint, reader);
            }

            public void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
            {
            }

            public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
            {
            }
        }

        private void OnBrowseAnswer(IPEndPoint remote, NetPacketReader reader)
        {
            byte[] data = reader.GetRemainingBytes();
            reader.Recycle();
            if (!m_Browsing || !StartsWith(data, DiscoveryAnswer))
            {
                return;
            }

            try
            {
                using (BinaryReader answer = new BinaryReader(new MemoryStream(data, DiscoveryAnswer.Length, data.Length - DiscoveryAnswer.Length), Encoding.UTF8))
                {
                    int protocol = answer.ReadInt32();
                    if (protocol != RelayWire.ProtocolVersion)
                    {
                        return;
                    }

                    int port = answer.ReadInt32();
                    answer.ReadString(); // the host's own name for its room (its address as it sees it)
                    RoomListing listing = new RoomListing();
                    listing.PlayerCount = answer.ReadInt32();
                    listing.MaxPlayers = answer.ReadInt32();
                    listing.IsOpen = answer.ReadBoolean();
                    int count = answer.ReadInt32();
                    for (int i = 0; i < count && i < 64; i++)
                    {
                        string key = answer.ReadString();
                        listing.Properties[key] = answer.ReadString();
                    }

                    // Listed under the address the answer came from: what this game can reach the host at
                    IPAddress address = remote.Address.IsIPv4MappedToIPv6 ? remote.Address.MapToIPv4() : remote.Address;
                    listing.Name = (address.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + address + "]" : address.ToString()) + ":" + port;

                    // The same host answering on several addresses of this computer (loopback and the network): one row
                    if (IPAddress.IsLoopback(address))
                    {
                        string own = LocalAddress() + ":" + port;
                        if (m_Seen.ContainsKey(own))
                        {
                            return;
                        }
                    }

                    m_Seen[listing.Name] = new SeenRoom { Listing = listing, SeenAt = UnityEngine.Time.realtimeSinceStartup };
                    m_ListUpdatedUtc = DateTime.UtcNow;
                }
            }
            catch (Exception e)
            {
                LogWarning("Ignoring a room list answer from " + remote + " that could not be read: " + e.Message);
            }
        }
    }
}
