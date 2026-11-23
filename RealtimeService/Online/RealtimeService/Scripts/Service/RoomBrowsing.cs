using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace RealtimeService.Scripts
{
    /// <summary>A public room someone hosts, as a room list shows it (BACKLOG 5.9 part 3).</summary>
    public sealed class RoomListing
    {
        public string Name;
        public int PlayerCount;
        public int MaxPlayers;
        public bool IsOpen;

        /// <summary>What its host listed with it (<see cref="HostedRoomListing.Properties"/>); never null.</summary>
        public Dictionary<string, string> Properties = new Dictionary<string, string>();

        public string Get(string key)
        {
            string value;
            return Properties != null && Properties.TryGetValue(key, out value) ? value : null;
        }
    }

    /// <summary>How the room this game hosts is listed (BACKLOG 5.9 part 3).</summary>
    public sealed class HostedRoomListing
    {
        /// <summary>Public: in every room list of its region. Private: found by its name only.</summary>
        public bool Public;

        /// <summary>Short text values every room list shows with the room (the game chooses the keys).</summary>
        public Dictionary<string, string> Properties = new Dictionary<string, string>();

        public HostedRoomListing Copy()
        {
            return new HostedRoomListing
            {
                Public = Public,
                Properties = Properties != null ? new Dictionary<string, string>(Properties) : new Dictionary<string, string>(),
            };
        }
    }

    /// <summary>
    /// A layer that can list the public rooms (BACKLOG 5.9 part 3). Optional: the multiplayer menu offers a list only when the
    /// layer implements it.
    /// </summary>
    public interface IRoomBrowser
    {
        /// <summary>The list is being kept up to date.</summary>
        bool IsBrowsing { get; }

        /// <summary>The public rooms seen (open or not), a copy.</summary>
        List<RoomListing> GetListedRooms();

        /// <summary>When the list last arrived or changed (UTC); <see cref="DateTime.MinValue"/> before the first.</summary>
        DateTime ListUpdatedUtc { get; }

        /// <summary>Starts keeping the list (connected and in no room). Already browsing: succeeds at once.</summary>
        UniTask<Result> StartBrowsing();

        void StopBrowsing();

        /// <summary>Whether the room this game is in is in the room list (public); null when in none.</summary>
        bool? CurrentRoomListed { get; }

        /// <summary>
        /// How the room this game hosts is listed: used for the next room it creates, and applied at once to the room it hosts
        /// now (its visibility and the listed values).
        /// </summary>
        void SetHostedRoomListing(HostedRoomListing listing);
    }

    /// <summary>One region's measured round trip.</summary>
    public sealed class RegionPing
    {
        public string Code;

        /// <summary>Milliseconds; -1 when the region did not answer.</summary>
        public int PingMs;
    }

    /// <summary>A layer whose service has regions, each pinged on request (BACKLOG 5.9 part 3; Photon).</summary>
    public interface IRegionPinger
    {
        bool IsPingingRegions { get; }

        /// <summary>The last results, fastest first (those that did not answer last), a copy; empty before the first.</summary>
        List<RegionPing> GetRegionPings();

        /// <summary>When the last results came (UTC); <see cref="DateTime.MinValue"/> before the first.</summary>
        DateTime RegionPingsUtc { get; }

        /// <summary>Why the last try failed, or null.</summary>
        string RegionPingError { get; }

        /// <summary>Pings every region the service offers, beside the connection (which is left as it is).</summary>
        void StartPingingRegions();

        /// <summary>The region the connection is in (its code), or null when not connected.</summary>
        string ConnectedRegion { get; }
    }
}
