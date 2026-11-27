using System.Text.RegularExpressions;

namespace SoundbarOverlay
{
    /// <summary>
    /// The soundbar on HDMI (ARC/eARC): its level as hdmicec-service keeps it, the CEC frames for Vol, and the volume-app swap.
    /// All of it was found on an S95B (Tizen 6.5, 1720.7) with a Samsung HW-Q-Series soundbar on HDMI 3 (2026-11-22).
    /// </summary>
    public static class Receiver
    {
        /// <summary>For example <c>{"mute":"off","volumekey":"none","volumelevel":"8"}</c>; it follows every Vol within about a second.</summary>
        public const string LevelKey = "memory/multiscreen/volumeinfo_receiver";
        /// <summary>hdmicec-service writes its frames here; they go out as they are (no header, no checksum).</summary>
        public const string CecDevice = "/dev/micom-cec";

        private static readonly Regex Level = new Regex("\"volumelevel\"\\s*:\\s*\"?(\\d{1,3})\"?");
        private static readonly Regex Mute = new Regex("\"mute\"\\s*:\\s*\"(on|off)\"");

        /// <summary>False when the text has no level (key missing, empty, another firmware's shape).</summary>
        public static bool TryParse(string json, out int level, out bool muted)
        {
            level = 0; muted = false;
            if (string.IsNullOrEmpty(json)) return false;
            Match l = Level.Match(json);
            if (!l.Success) return false;
            int v;
            if (!int.TryParse(l.Groups[1].Value, out v) || v < 0 || v > 100) return false;
            level = v;
            Match m = Mute.Match(json);
            muted = m.Success && m.Groups[1].Value == "on";
            return true;
        }

        // hdmicec-service's message layout: byte 0 is the length minus one, byte 1 the CEC header (TV 0 to audio system 5), then the
        // opcode and its operands. 03 05 44 41 and 02 05 45 took the soundbar from 6 to 7.
        private const byte UserControlPressed = 0x44, UserControlReleased = 0x45;
        public const byte UiVolumeUp = 0x41, UiVolumeDown = 0x42, UiMute = 0x43;

        public static byte[] Pressed(byte ui) { return new byte[] { 3, 0x05, UserControlPressed, ui }; }
        public static byte[] Released() { return new byte[] { 2, 0x05, UserControlReleased }; }

        public static byte UiFor(string key)
        {
            return key == "up" ? UiVolumeUp : key == "down" ? UiVolumeDown : UiMute;
        }

        // volume-app (Samsung's bar) swapped for /usr/bin/true in pid 1's mount namespace (the method of github.com/ntotten/samsung-tv-volume):
        // it is started as before and exits at once. Without it the TV's own Vol no longer reaches the soundbar, so it is swapped only while
        // the helper sends Vol itself. The Shard runs the same Unblock when it stops (index.js), in case the helper died.
        public const string VolumeAppBin = "/usr/apps/org.tizen.volume-app/bin/volume-app";
        private const string Mounted = "nsenter -t 1 -m grep -q \" " + VolumeAppBin + " \" /proc/self/mountinfo";
        public const string Block =
            Mounted + " || { nsenter -t 1 -m mount --bind /usr/bin/true " + VolumeAppBin + " && { killall volume-app; true; }; }";
        public const string Unblock =
            "while " + Mounted + "; do nsenter -t 1 -m umount " + VolumeAppBin + " || break; done; " +
            // volume-app.sh waits in app_launcher on a launch made during the swap and never starts the real one again: end that wait.
            "pidof volume-app >/dev/null || for p in $(ps -o pid,args | grep \"[a]pp_launcher -f org.tizen.volume-app\" | sed \"s/^ *\\([0-9]*\\).*/\\1/\"); do kill $p; done; true";

        /// <summary>Samsung's own key, for a claimed Vol the helper does not handle itself (screen off, CEC refused).</summary>
        public static string SamsungKey(string key)
        {
            return "/usr/bin/input_keyevent " + (key == "up" ? "XF86AudioRaiseVolume" : key == "down" ? "XF86AudioLowerVolume" : "XF86AudioMute");
        }
    }
}
