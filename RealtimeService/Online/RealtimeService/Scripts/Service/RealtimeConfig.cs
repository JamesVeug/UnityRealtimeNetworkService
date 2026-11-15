using UnityEngine;

[CreateAssetMenu(fileName = "RealtimeConfig", menuName = "RealtimeService/RealtimeConfig", order = 1)]
public class RealtimeConfig : ScriptableObject
{
    public string AppId;
    public string FixedRegion;
    public int EmptyRoomTTL = 60;
    public int PlayerTTL = 60;
    public int MaxPlayers = 10;
}