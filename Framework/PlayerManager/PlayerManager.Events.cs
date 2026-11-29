using System.Collections.Generic;
using System.Linq;
using RealtimeService.Scripts;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService
{
    public partial class PlayerManager
    {
        public void OnHostStatusChanged(IPlayer player)
        {
            foreach (Player p in Players)
            {
                bool host = p.ActorID == player.ActorID;
                if (p.IsHost == host)
                {
                    continue; // No change in host status
                }

                p.IsHost = host;

            }

            BroadcastHostChangedEvent(player);
        }

        public void OnPlayerPropertiesChanged(IPlayer networkPlayer, IRealtimePlayerProperties changedProps)
        {
            Player player = Players.Find(p => p.ActorID == networkPlayer.ActorID);
            if (player != null)
            {
                // Assuming Player has a method to update properties
                player.UpdateProperties(changedProps);
                BroadcastPlayerPropertiesChangedEvent(changedProps, player);
            }
            else
            {
                Debug.LogWarning($"Player not found for properties change: {networkPlayer.ActorID}");
            }
        }

        public void OnPlayerListChanged<T>(List<T> players) where T : IPlayer
        {
            Players.Clear();
            foreach (T player in players)
            {
                Player item = new Player(player);
                Players.Add(item);
                if (player.IsLocal)
                {
                    Debug.LogWarning($"Local Player set: {item}");
                    LocalPlayer = item;
                }
            }

            BroadcastPlayerListChangedEvent();
        }

        public void OnPlayerStatusChanged(IPlayer player, PlayerChangeType playerChangeType)
        {
            int index = Players.FindIndex(a => a.ActorID == player.ActorID);
            switch (playerChangeType)
            {
                case PlayerChangeType.Joined:
                    Player p = null;
                    if (index == -1)
                    {
                        p = new Player(player);
                        Players.Add(p);
                        if (player.IsLocal)
                        {
                            LocalPlayer = p;
                        }
                    }
                    else
                    {
                        p = Players[index];
                        p.SetPlayer(player);
                    }

                    BroadcastPlayerStatusChangeEvent(PlayerChangeType.Joined, p);
                    break;
                case PlayerChangeType.Left:
                    if (index == -1)
                    {
                        Debug.LogWarning($"Player not found for left event: {player.Name}");
                        return;
                    }

                    Player leftPlayer = Players[index];
                    Players.RemoveAt(index);
                    BroadcastPlayerStatusChangeEvent(PlayerChangeType.Left, leftPlayer);
                    break;
                case PlayerChangeType.Inactive:
                    if (index == -1)
                    {
                        Debug.LogWarning($"Player not found for left event: {player.Name}");
                        return;
                    }

                    Player inactivePlayer = Players[index];
                    inactivePlayer.IsActive = false;
                    BroadcastPlayerStatusChangeEvent(PlayerChangeType.Inactive, inactivePlayer);
                    break;
            }
        }

        protected virtual void BroadcastPlayerListChangedEvent()
        {
            NetworkEvents<PlayerListChangedNetworkEvent>.Raise(new PlayerListChangedNetworkEvent(Players));
        }

        protected virtual void BroadcastPlayerStatusChangeEvent(PlayerChangeType playerChangeType, Player p)
        {
            NetworkEvents<PlayerStatusNetworkEvent>.Raise(new PlayerStatusNetworkEvent(playerChangeType, p));
        }

        protected virtual void BroadcastHostChangedEvent(IPlayer player)
        {
            PlayerHostChangedNetworkEvent instance = new PlayerHostChangedNetworkEvent(player);
            NetworkEvents<PlayerHostChangedNetworkEvent>.Raise(instance);
        }

        protected virtual void BroadcastPlayerPropertiesChangedEvent(IRealtimePlayerProperties changedProps,
            Player player)
        {
            PlayerPropertiesChangedNetworkEvent networkEvent =
                new PlayerPropertiesChangedNetworkEvent(player, changedProps);
            NetworkEvents<PlayerPropertiesChangedNetworkEvent>.Raise(networkEvent);
        }
    }
}