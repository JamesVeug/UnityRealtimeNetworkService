namespace RealtimeService
{
    /// <summary>
    /// Who is responsible for making sure this type of packet is received in order.
    /// </summary>
    public enum SequencedType
    {
        /// <summary>
        /// Receive this packet in any order. Fast but Unreliable (Can receive packets out of order)
        /// </summary>
        None,   
        
        /// <summary>
        /// Send this packet to the host and use their sequence ID to ensure all are received in order (Slow but reliable)
        /// </summary>
        Host,   
        
        /// <summary>
        /// Use the sequence ID from the player that sent it. (Lighter than Host but alternate players data can come out of order)
        /// </summary>
        Sender,
        
        /// <summary>
        /// Use the sequence ID from the owner of the object.
        /// NOT IMPLEMENTED: needs network objects. The dispatcher refuses to send or receive packets registered with it.
        /// </summary>
        Owned   
    }
}