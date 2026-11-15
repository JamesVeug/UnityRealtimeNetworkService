namespace RealtimeService.Scripts {
    public class Packet {
        public readonly int SequenceID;
        public readonly IPlayer Sender;
        public readonly IPlayer Receiver;
        public readonly IPlayer OriginalSender;

        public Packet(IPlayer receiver, IPlayer sender, int sequenceID, IPlayer originalSender = null) {
            SequenceID = sequenceID;
            Sender = sender;
            Receiver = receiver;
            OriginalSender = originalSender;
        }
    }
}