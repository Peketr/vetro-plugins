using System;
using System.Runtime.InteropServices;

namespace SoundbarOverlay
{
    /// <summary>
    /// Vol +, Vol − and Mute claimed at the compositor (Tizen keyrouter, exclusive grab), the way Vetro's launcher claims Home: the keys
    /// then reach this process instead of Samsung. Claimed only while the sound is on the soundbar. With any other
    /// output the claim is given back, so Samsung gets the keys straight from the remote and nothing has to be sent on (a key sent with
    /// input_keyevent while the claim stands would come back here). The claim belongs to the window's Wayland connection, so it ends with
    /// the process. Not yet tried on a TV for these keys: whether it is granted is written to the log and to the state file.
    /// </summary>
    internal sealed class KeyGrab
    {
        public static readonly string[] Keys = { "XF86AudioRaiseVolume", "XF86AudioLowerVolume", "XF86AudioMute" };

        /// <summary>The FIFO word for a claimed key name, or null.</summary>
        public static string WordFor(string keyName)
        {
            switch (keyName)
            {
                case "XF86AudioRaiseVolume": return "up";
                case "XF86AudioLowerVolume": return "down";
                case "XF86AudioMute": return "mute";
                default: return null;
            }
        }

        private readonly Action<string> _log, _onKey;
        private readonly Efl.EventCb _keyCb;
        private IntPtr _win;
        private int _keyDownType = -1;
        private bool _watching;

        /// <summary>The claim stands (every key granted).</summary>
        public bool Held { get; private set; }
        /// <summary>For the state file: "off", "held", "refused …", "unavailable …".</summary>
        public string State { get; private set; }

        public KeyGrab(Action<string> log, Action<string> onKey)
        {
            _log = log; _onKey = onKey; _keyCb = OnKey; State = "off";
        }

        public void Set(bool on)
        {
            if (on == Held) return;
            if (on) Claim(); else Release("given back");
        }

        private void Claim()
        {
            try
            {
                if (!Watch()) { State = "unavailable (no key events)"; return; }
                // A window of its own, 1 x 1 and transparent, shown so it has a surface; it never takes focus or input.
                _win = Efl.elm_win_add(IntPtr.Zero, "soundbar-keys", Efl.ElmWinNotification);
                if (_win == IntPtr.Zero) { State = "unavailable (no window)"; return; }
                Efl.elm_win_title_set(_win, "soundbar-keys");
                Efl.elm_win_alpha_set(_win, true);
                Efl.elm_win_borderless_set(_win, true);
                Efl.elm_win_prop_focus_skip_set(_win, true);
                Efl.evas_object_pass_events_set(_win, true);
                Efl.evas_object_move(_win, 0, 0);
                Efl.evas_object_resize(_win, 1, 1);
                Efl.evas_object_show(_win);
                string refused = null;
                foreach (string k in Keys)
                    if (!Efl.elm_win_keygrab_set(_win, k, 0, 0, 0, Efl.KeygrabExclusive)) refused = refused == null ? k : refused + "," + k;
                if (refused != null) { Release("refused " + refused); State = "refused " + refused; return; }
                Held = true; State = "held";
                _log("keys: claimed");
            }
            catch (Exception ex) { Release(null); State = "unavailable (" + ex.GetType().Name + ")"; _log("keys: " + ex.Message); }
        }

        private void Release(string why)
        {
            if (_win != IntPtr.Zero)
            {
                foreach (string k in Keys) { try { Efl.elm_win_keygrab_unset(_win, k, 0, 0); } catch (Exception) { } }
                // Deleting the window ends its surface, and with it any claim the unset could not take back.
                try { Efl.evas_object_del(_win); } catch (Exception) { }
                _win = IntPtr.Zero;
            }
            if (Held && why != null) _log("keys: " + why);
            Held = false;
            if (why == "given back") State = "off";
        }

        /// <summary>ecore_input's key-down events: a claimed key arrives there even though the window has no focus (evas drops it).</summary>
        private bool Watch()
        {
            if (_watching) return true;
            if (_keyDownType < 0)
            {
                IntPtr lib = NativeLibrary.Load("libecore_input.so.1");
                _keyDownType = Marshal.ReadInt32(NativeLibrary.GetExport(lib, "ECORE_EVENT_KEY_DOWN"));
            }
            _watching = _keyDownType >= 0 && Efl.ecore_event_handler_add(_keyDownType, _keyCb, IntPtr.Zero) != IntPtr.Zero;
            return _watching;
        }

        private byte OnKey(IntPtr data, int type, IntPtr ev)
        {
            try
            {
                if (!Held || ev == IntPtr.Zero) return 1;
                // Ecore_Event_Key starts with `const char *keyname`. A held key repeats as more key-downs: each one is a step.
                string word = WordFor(Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(ev)));
                if (word != null) _onKey(word);
            }
            catch (Exception ex) { _log("key event: " + ex.Message); }
            return 1;   // ECORE_CALLBACK_PASS_ON
        }
    }
}
