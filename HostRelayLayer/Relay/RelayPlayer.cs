namespace RealtimeService.Scripts.HostRelay
{
    public class RelayPlayer : IPlayer
    {
        public int UniqueID { get; }

        /// <summary>Who the player is, as text: their Steam ID on Steam, their install's player ID on Direct. The same for a player in every session.</summary>
        public string UserID { get; }

        /// <summary>Handed out by the host when the player enters the room. Never reused within a room.</summary>
        public int ActorID { get; }

        /// <summary>A relay room has no inactive players: a player whose connection drops has left.</summary>
        public bool IsActive { get { return true; } }

        public string Name
        {
            get
            {
                string name = m_Properties.Name;
                return string.IsNullOrEmpty(name) ? "Player " + ActorID : name;
            }
        }

        public bool IsHost { get; }
        public bool IsLocal { get; }

        public IRealtimePlayerProperties Properties { get { return m_Properties; } }

        internal RelayPlayerProperties RelayProperties { get { return m_Properties; } }

        private readonly RelayPlayerProperties m_Properties = new RelayPlayerProperties();

        public RelayPlayer(int actorID, int uniqueID, string userID, bool isHost, bool isLocal, IRealtimePlayerProperties shared)
        {
            ActorID = actorID;
            UniqueID = uniqueID;
            UserID = userID;
            IsHost = isHost;
            IsLocal = isLocal;

            m_Properties.CopySharedFrom(shared);
            m_Properties.UniqueID = uniqueID;
            m_Properties.UserID = userID;
            m_Properties.IsActive = true;
        }
    }
}
