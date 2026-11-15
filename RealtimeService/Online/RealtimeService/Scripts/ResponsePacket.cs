namespace RealtimeService.Scripts {
    public readonly struct ResponsePacket {
        public readonly ulong Code;
        public readonly byte[] Data;

        public ResponsePacket(ulong code, byte[] data) {
            Code = code;
            Data = data;
        }
    }
}