using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService.Scripts {
    public class RealtimeManager : MonoBehaviour {
        public static RealtimeManager Instance { get; private set; }
        
        public bool HasJoinedRoom => m_RealtimeService.HasJoinedRoom;

        public IPlayer LocalPlayer => m_RealtimeService.GetLocalPlayer();
        public Room CurrentRoom => m_RoomManager.CurrentRoom;
        public RealtimeConfig RealtimeConfig => m_RealtimeConfig;
        
        public RealtimeConnectionController Connection => m_RealtimeConnectionController;

        /// <summary>The transport (Photon or Steam) of the local player. Bots have their own, under their own objects.</summary>
        public IRealtimeLayer Layer => m_RealtimeService;

        [SerializeField]
        private RealtimeConfig m_RealtimeConfig;
        
        private IRealtimeLayer m_RealtimeService;
        private PlayerManager m_PlayerManager;
        private RoomManager m_RoomManager;
        private NetworkObjectCollection m_NetworkObjectCollection;
        private RealtimeConnectionController m_RealtimeConnectionController;

        private void Awake() {
            if (Instance != null) {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            // No DontDestroyOnLoad: this object is a child of the plugin's object, which already persists.
            // Unity only accepts root objects there and logs a warning for anything else.
            
            m_RealtimeConnectionController = GetComponent<RealtimeConnectionController>();
            m_PlayerManager = GetComponent<PlayerManager>();
            m_RoomManager = GetComponent<RoomManager>();

            m_RealtimeService = GetComponentInChildren<IRealtimeLayer>(false);
            m_RealtimeService.AddOnPlayerChangedListener(m_PlayerManager);
            m_RealtimeService.AddOnConnectionChangedListener(m_RealtimeConnectionController);
            m_RoomManager.ListenToEvents(m_RealtimeService);
            m_RealtimeService.AddOnRoomChangedListener(m_RealtimeConnectionController);
            m_RealtimeService.SetConfig(m_RealtimeConfig);
            
            
            m_NetworkObjectCollection = GetComponent<NetworkObjectCollection>();
            m_RealtimeService.AddOnNetworkObjectChangeListener(m_NetworkObjectCollection);
        }

        private void OnDestroy() {
            m_RealtimeService.RemoveOnPlayerChangedListener(m_PlayerManager);
            m_RealtimeService.RemoveOnConnectionChangedListener(m_RealtimeConnectionController);
            m_RealtimeService.RemoveOnNetworkObjectChangeListener(m_NetworkObjectCollection);
            m_RoomManager.StopListeningToEvents(m_RealtimeService);
            m_RealtimeService.RemoveOnRoomChangedListener(m_RealtimeConnectionController);
        }

        public void SetRealtimeConfig(RealtimeConfig config)
        {
            m_RealtimeConfig = config;
            m_RealtimeService.SetConfig(m_RealtimeConfig);
        }
    }
}