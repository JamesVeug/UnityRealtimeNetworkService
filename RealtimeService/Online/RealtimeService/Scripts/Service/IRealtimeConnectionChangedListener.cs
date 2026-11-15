namespace RealtimeService.Scripts {
    public interface IRealtimeConnectionChangedListener {
        void OnConnectionChanged(ConnectionResult result);
    }

    public readonly struct ConnectionResult
    {
        public enum Reason
        {
            Unknown,
            None,
            ManualConnection,
            ManualDisconnection,
            ServiceError,
            ServerError,
            ClientError,
            AuthenticationError,
            NetworkError,
            ServerTimeout,
            ClientTimeout,
            Kicked
        }
        
        public readonly bool IsConnected;
        public readonly Reason DisconnectReason;
        public readonly string Message;

        private ConnectionResult(bool connected, Reason reason = Reason.None, string message = null)
        {
            IsConnected = connected;
            DisconnectReason = reason;
            Message = message ?? string.Empty;
        }
            
        public static ConnectionResult Connected() => new ConnectionResult(true);
        public static ConnectionResult Disconnected(Reason reason, string message) => new ConnectionResult(false, reason, message);
            
        // Implicit conversion to bool for easy checks
        public static implicit operator bool(ConnectionResult result) => result.IsConnected;
    }
}