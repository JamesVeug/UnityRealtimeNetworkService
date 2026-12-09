using ExitGames.Client.Photon;
using Photon.Realtime;

public class MyLoadBalancingClient : LoadBalancingClient
{
    public DebugLevel DebugLevel = DebugLevel.ERROR;
    public string DebugReturnString = string.Empty;
    
    private int instanceId;

    public MyLoadBalancingClient(int instanceId)
    {
        this.instanceId = instanceId;
    }
    
    
    public override void DebugReturn(DebugLevel level, string message)
    {
        DebugLevel = level;
        DebugReturnString = message;
        base.DebugReturn(level, $"[{instanceId}] {message}");
    }
}