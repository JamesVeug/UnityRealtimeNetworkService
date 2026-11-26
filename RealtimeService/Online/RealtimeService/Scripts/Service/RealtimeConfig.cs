using UnityEngine;

[CreateAssetMenu(fileName = "RealtimeConfig", menuName = "RealtimeService/RealtimeConfig", order = 1)]
public class RealtimeConfig : ScriptableObject
{
    public string AppId;
    public string FixedRegion;
    public int EmptyRoomTTL = 60;
    public int PlayerTTL = 60;
    public int MaxPlayers = 10;
    /// <summary>The port a game hosting over the Direct transport listens on (backlog 6.5).</summary>
    public int Port = 7777;
}