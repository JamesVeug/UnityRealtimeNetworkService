using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Service;

namespace RealtimeService.Scripts {
    public interface IRealtimeLayer {
        int InstanceID { get; }
        bool IsConnected { get; }
        
        bool LocalPlayerIsHost { get; }
        int LocalPlayerActorID { get; }
        
        IRoom CurrentRoom { get; }
        bool HasJoinedRoom { get; }
        void SetRoomProperties(IRealtimeRoomProperties properties);

        void SetLocalPlayerDetails(IRealtimePlayerProperties properties);
        void SetConfig(RealtimeConfig config);
        
        List<IPlayer> ActivePlayers { get; }
        IPlayer GetLocalPlayer();
        IPlayer GetHostPlayer();
        IPlayer GetPlayerByActorID(int actorID);
        IPlayer GetPlayerByUniqueID(int playerUniqueID);
        
        UniTask<Result> ConnectToServer();
        UniTask<Result> Disconnect();
        void AddOnReceivePacketListener(IRealtimePacketListener listener);
        void RemoveOnReceivePacketListener(IRealtimePacketListener listener);
        void SendCustomPacket(PacketCodes code, byte[] data, int actorID, int sequenceID = 0, int originallyFromActorID = 0);
        void SendCustomPacket(PacketCodes code, byte[] data, int[] actorIDs, int sequenceID = 0, int originallyFromActorID = 0);
        void BroadcastPacket(PacketCodes code, byte[] data, bool includeLocalPlayer, int sequenceID, int originallyFromActorID = 0);
        void AddOnPlayerChangedListener(IPlayerChangedListener listener);
        void RemoveOnPlayerChangedListener(IPlayerChangedListener listener);
        void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener);
        void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener);
        void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener);
        void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener);
        void AddOnRoomChangedListener(IRoomChangedListener listener);
        void RemoveOnRoomChangedListener(IRoomChangedListener listener);
        UniTask<Result> CreateRoom(string roomName = null);
        UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false);
        UniTask<Result> JoinRandomRoom();
        UniTask<Result> LeaveRoom(bool becomeInactive = false);
        
        void Log(string message);
        void LogWarning(string message);
        void LogError(string message);
    }
}