using System.Collections.Generic;

namespace RealtimeService.Scripts {
    public enum PlayerChangeType {
        Left,
        Inactive,
        Joined,
    }
    
    public interface IPlayerChangedListener {
        void OnPlayerStatusChanged(IPlayer player, PlayerChangeType playerChangeType);
        void OnPlayerListChanged<T>(List<T> players) where T : IPlayer;
        void OnHostStatusChanged(IPlayer player);
        void OnPlayerPropertiesChanged(IPlayer player, IRealtimePlayerProperties changedProps);
    }
}