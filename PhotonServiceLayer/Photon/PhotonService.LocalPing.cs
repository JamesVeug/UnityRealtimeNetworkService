namespace RealtimeService.Scripts.PhotonService
{
    /// <summary>
    /// BACKLOG 5.10 on Photon: this game's round trip to the Photon server, which Photon's peer measures on its own traffic
    /// (no message sent for it), in a room or not. A client's packets reach the host through that server, so its delay to the
    /// host is about its own round trip plus the host's.
    /// </summary>
    public partial class PhotonService : ILocalPing
    {
        public long LocalPingMs
        {
            get
            {
                if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnected || m_LoadBalancingClient.LoadBalancingPeer == null)
                {
                    return -1;
                }

                return m_LoadBalancingClient.LoadBalancingPeer.RoundTripTime;
            }
        }

        public LocalPingTarget LocalPingTarget
        {
            get { return LocalPingMs >= 0 ? LocalPingTarget.Server : LocalPingTarget.None; }
        }
    }
}
