namespace RealtimeService.Scripts
{
    /// <summary>
    /// A friend's request to join their room, made outside the game: an invite accepted in the platform's own chat, its
    /// friends list's "Join Game", or the game started by either. A layer resolves it to a room this game can join by name.
    /// </summary>
    public sealed class FriendJoinRequest
    {
        /// <summary>The room to join: <c>JoinRoom</c> with this name goes to the friend's room. Null when <see cref="Error"/> is set.</summary>
        public string RoomName;

        /// <summary>The friend who invited this player, or whose room it is, as the platform names them; may be empty.</summary>
        public string FriendName;

        /// <summary>How it came: "invite", "join" (the friends list) or "launch" (the game was started by one of them).</summary>
        public string Source;

        /// <summary>Why the friend's room could not be joined (it has closed, another version of the mod...), or null.</summary>
        public string Error;
    }

    /// <summary>
    /// A layer on a platform whose friends can be invited to a room, and can join a friend's room from outside the game
    /// (Steam's friends list and invites). Optional: the game offers invites only when the layer implements it.
    /// </summary>
    public interface IFriendInvites
    {
        /// <summary>This game is in a room its friends can be invited to now.</summary>
        bool CanInviteFriends { get; }

        /// <summary>Opens the platform's own dialog for inviting friends to the room this game is in. False when it cannot.</summary>
        bool OpenInviteDialog();

        /// <summary>The latest request to join a friend's room that has not been taken yet, or null. Taking it clears it.</summary>
        FriendJoinRequest TakeJoinRequest();
    }
}
