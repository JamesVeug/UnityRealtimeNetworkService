namespace RealtimeService.Scripts.PhotonService {
    public class PhotonPlayer : IPlayer
    {
        public int UniqueID => uniqueID;
        public string UserID => player.UserId;
        public int ActorID => player.ActorNumber;
        public bool IsActive => !player.IsInactive;
        public string Name => player.NickName;
        public bool IsHost => player.IsMasterClient;
        public bool IsLocal => player.IsLocal;
        public IRealtimePlayerProperties Properties => new PhotonPlayerProperties(player.CustomProperties);

        private Photon.Realtime.Player player;
        
        private int uniqueID;


        public PhotonPlayer(Photon.Realtime.Player player, int uniqueID)
        {
            this.uniqueID = uniqueID;
            SetPlayer(player);
        }

        public void SetPlayer(Photon.Realtime.Player newPlayer)
        {
            player = newPlayer;
        }
    }
}