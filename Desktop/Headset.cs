namespace Aeris
{
    // Each notification owns a new snapshot. No device addresses leave the bridge.
    public sealed class Headset
    {
        public string Model { get; internal set; } = "";
        public bool Online { get; internal set; }
        // Nonzero only for the current classic XM5/XM6 stream.
        internal long OrbitStream { get; set; }
        public bool NeedsPairing { get; internal set; }
        public string State { get; internal set; } = "offline";
        public string Message { get; internal set; } = "";
        public int? Battery { get; internal set; }
        public int? Volume { get; internal set; }
        public string Codec { get; internal set; } = "";
        public int Bitrate { get; internal set; }
        public int Rate { get; internal set; }
        public int Bits { get; internal set; }
        public int Channels { get; internal set; }
        public string Quality { get; internal set; } = "";
        public bool AutoConnect { get; internal set; }
        public bool AutoReconnect { get; internal set; }
        public bool MuteOutput { get; internal set; }
        public bool GuardAvailable { get; internal set; }
        public string Hotkey { get; internal set; } = "";
        public bool HotkeyFailed { get; internal set; }
    }
}
