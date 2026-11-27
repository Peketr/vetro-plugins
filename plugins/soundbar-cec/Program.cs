using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SoundbarOverlay
{
    /// <summary>The words the Shard writes to the FIFO, one per line. Unknown words are dropped; a line can't grow past MaxLine.</summary>
    public sealed class LineReader
    {
        public const int MaxLine = 32;
        private readonly StringBuilder _line = new StringBuilder();
        private bool _overflow;

        public List<string> Feed(byte[] data, int count)
        {
            var words = new List<string>();
            for (int i = 0; i < count; i++)
            {
                char c = (char)data[i];
                if (c == '\n')
                {
                    string w = _line.ToString().Trim();
                    if (!_overflow && (w == "up" || w == "down" || w == "mute" || w == "show" || w == "quit")) words.Add(w);
                    _line.Length = 0; _overflow = false;
                }
                else if (_line.Length >= MaxLine) _overflow = true;
                else _line.Append(c);
            }
            return words;
        }
    }

    /// <summary>
    /// The soundbar-cec Shard's helper (run as root by the Shard with the TV's /usr/bin/dotnet). It claims Vol +, Vol − and Mute at the
    /// compositor while the sound is on a receiver or soundbar on HDMI (KeyGrab), sends each key over CEC itself, keeps volume-app (Samsung's
    /// bar) from running and draws its own bar with the level the soundbar reports. With the screen off, or if CEC is refused, it lets go
    /// and hands the key to Samsung. The Shard talks to it over a FIFO (show, quit; up, down and mute are also taken there).
    /// </summary>
    internal static class Program
    {
        private static string _fifoPath, _logPath, _pidPath;
        private static int _fifoFd = -1;
        private static readonly byte[] ReadBuf = new byte[256];
        private static readonly LineReader Reader = new LineReader();
        private static readonly Efl.FdCb FifoCb = OnFifo;
        private static readonly Efl.TaskCb PollCb = OnPoll;
        private static IntPtr _pollTimer;
        private static int _pollTicks, _shownLevel = -1;
        private static bool _shownMute, _blocked;
        private static IBar _bar;
        private static int _owner = -1, _ownerGroup = -1;
        // --grab on: Vol claimed at the compositor while the sound is on the soundbar (KeyGrab); the FIFO keeps working beside it.
        private static KeyGrab _grab;
        private static bool _grabWanted, _grabSuspended;
        private static int _lastOutput = -2;
        private static bool _lastScreenOff;
        private static string _statePath;
        private static readonly Efl.TaskCb OutputCb = OnOutputTick;

        private static string Arg(string[] args, string name, string fallback)
        {
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
            return fallback;
        }

        private static void Log(string line)
        {
            if (_logPath == null) return;
            try
            {
                var fi = new FileInfo(_logPath);
                if (fi.Exists && fi.Length > 256 * 1024) File.Delete(_logPath);
                File.AppendAllText(_logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\n");
            }
            catch (Exception) { }
        }

        public static int Main(string[] args)
        {
            string dir = AppContext.BaseDirectory;
            _fifoPath = Arg(args, "--fifo", Path.Combine(dir, "keys.fifo"));
            _logPath = Arg(args, "--log", Path.Combine(dir, "overlay.log"));
            _pidPath = Arg(args, "--pid", Path.Combine(dir, "overlay.pid"));
            _statePath = Arg(args, "--state", Path.Combine(dir, "keys.state"));
            _grabWanted = Arg(args, "--grab", "off") == "on";
            string[] owner = Arg(args, "--owner", "").Split(':');
            if (owner.Length == 2 && int.TryParse(owner[0], out _owner) && int.TryParse(owner[1], out _ownerGroup) && _owner >= 0 && _ownerGroup >= 0) { } else _owner = -1;
            string assets = Arg(args, "--assets", Path.Combine(dir, "res"));
            string label = Arg(args, "--label", "Soundbar");
            if (label.Length > 24) label = label.Substring(0, 24);
            Edge edge = Placement.ParseEdge(Arg(args, "--edge", "left"));
            Style style = Bars.ParseStyle(Arg(args, "--style", "modern"));

            AppDomain.CurrentDomain.ProcessExit += (s, e) => Cleanup();
            try
            {
                File.WriteAllText(_pidPath, Libc.getpid().ToString());
                SetupEnvironment();
                Log("start pid=" + Libc.getpid() + " uid=" + Libc.getuid() + " edge=" + edge + " style=" + style);
                Efl.elm_init(0, IntPtr.Zero);
                // The compositor works in 1920x1080 whatever the panel (Vetro's launcher, measured on the Q80A and S95B).
                _bar = Bars.Create(style, assets, label, Log, edge, 1920, 1080);
                if (!SetupFifo()) return 2;
                WriteState("off");
                if (_grabWanted) _grab = new KeyGrab(Log, delegate (string w) { Key(w, "claim"); });
                OnOutputTick(IntPtr.Zero);
                Efl.ecore_timer_add(1.0, OutputCb, IntPtr.Zero);
                Efl.elm_run();
                Log("loop ended");
                return 0;
            }
            catch (Exception ex) { Log("fatal: " + ex); return 1; }
            finally { Cleanup(); }
        }

        private static void WriteState(string grab)
        {
            try { File.WriteAllText(_statePath, "grab " + grab + "\n"); } catch (Exception) { }
        }

        // Samsung's Picture Off (the Remapper's "Turn off screen", the Audio card's row): deviced keeps the display state in memory/pm/state,
        // 1 with the screen on and 3 while it is off (rooting/payload/SamsungTvRemoteInputAgent.cs). With the screen off the helper steps aside:
        // the claim is given back, volume-app comes back and every key goes to Samsung, whose own path to the soundbar works in Picture Off.
        // Nothing would be seen of the bar anyway, and drawing with the display off may hold the loop.
        private const string DisplayStateKey = "memory/pm/state";
        private const int DisplayStateOff = 3;

        private static bool ScreenOff()
        {
            int state;
            try { return Efl.vconf_get_int(DisplayStateKey, out state) == 0 && state == DisplayStateOff; } catch (Exception) { return false; }
        }

        /// <summary>Once a second: the claim follows the sound output and the screen (held only on the soundbar with the screen on). After
        /// a refusal or a failed CEC write it waits for the output to change before it tries again.</summary>
        private static byte OnOutputTick(IntPtr data)
        {
            try
            {
                int output = Sound.SpeakerSelection();
                bool off = ScreenOff();
                if (output != _lastOutput) { _lastOutput = output; _grabSuspended = false; }
                if (off != _lastScreenOff)
                {
                    _lastScreenOff = off;
                    Log("screen " + (off ? "off: keys go to Samsung" : "on"));
                    if (off) Block(false);
                }
                if (_grab == null) return 1;
                bool want = output == Sound.ReceiverArc && !_grabSuspended && !off;
                if (want != _grab.Held)
                {
                    _grab.Set(want);
                    if (want && !_grab.Held) _grabSuspended = true;   // refused: no retry every second
                    Log("keys: " + _grab.State + " (output " + output + ")");
                    WriteState(off && !want ? "off (screen off)" : _grab.State);
                }
            }
            catch (Exception ex) { Log("output tick: " + ex.Message); }
            return 1;
        }

        private static void Cleanup()
        {
            Block(false);
            try { if (_fifoPath != null) Libc.unlink(_fifoPath); } catch (Exception) { }
            try { if (_pidPath != null && File.Exists(_pidPath) && File.ReadAllText(_pidPath).Trim() == Libc.getpid().ToString()) File.Delete(_pidPath); } catch (Exception) { }
        }

        /// <summary>EFL's environment, as Vetro's launcher sets it (through libc setenv: native getenv never sees .NET's copy).</summary>
        private static void SetupEnvironment()
        {
            bool egl = Directory.Exists("/dev/dri");
            Libc.setenv("ELM_ENGINE", "gl", 1);
            Libc.setenv("ECORE_EVAS_ENGINE", egl ? "wayland_egl" : "wayland_shm", 1);
            string uid = Libc.getuid().ToString(), display = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? "wayland-0", runtime = null;
            foreach (string c in new[] { Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), "/run/user/" + uid, "/run", "/run/user/5001" })
                if (!string.IsNullOrEmpty(c) && File.Exists(Path.Combine(c, display))) { runtime = c; break; }
            if (runtime == null) runtime = Directory.Exists("/run/user/" + uid) ? "/run/user/" + uid : "/run";
            Libc.setenv("XDG_RUNTIME_DIR", runtime, 1);
            Libc.setenv("WAYLAND_DISPLAY", "wayland-0", 0);
            Libc.setenv("ELM_PROFILE", "tv", 0);
            Libc.setenv("ELM_DISPLAY", "wl", 0);
            Libc.setenv("EVAS_FONT_DPI", "72", 0);
            if (egl) { Libc.setenv("ELM_ACCEL", "gl", 0); Libc.setenv("EVAS_GL_NO_BLACKLIST", "1", 0); }
        }

        private static bool SetupFifo()
        {
            Libc.unlink(_fifoPath);
            if (Libc.mkfifo(_fifoPath, 384u) != 0) { Log("mkfifo failed: " + Marshal.GetLastWin32Error()); return false; }   // 0600: root only
            _fifoFd = Libc.open(_fifoPath, Libc.O_RDWR | Libc.O_NONBLOCK);
            // The Shard writes to it from Vetro's service, which is not root: the FIFO is given to that user (--owner uid:gid), still 0600.
            if (_owner >= 0 && Libc.chown(_fifoPath, _owner, _ownerGroup) != 0) Log("chown fifo failed: " + Marshal.GetLastWin32Error());
            if (_fifoFd < 0) { Log("open fifo failed: " + Marshal.GetLastWin32Error()); return false; }
            Efl.ecore_main_fd_handler_add(_fifoFd, Efl.EcoreFdRead, FifoCb, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            return true;
        }

        private static byte OnFifo(IntPtr data, IntPtr handler)
        {
            try
            {
                for (int round = 0; round < 8; round++)
                {
                    long n = (long)Libc.read(_fifoFd, ReadBuf, (UIntPtr)ReadBuf.Length);
                    if (n <= 0) break;
                    foreach (string w in Reader.Feed(ReadBuf, (int)n))
                    {
                        if (w == "quit") { Log("quit"); Efl.elm_exit(); return 1; }
                        if (w == "show") { ShowLevel(); continue; }
                        Key(w, "fifo");
                    }
                }
            }
            catch (Exception ex) { Log("fifo: " + ex); }
            return 1;   // keep the handler
        }

        private static void Block(bool on)
        {
            if (on == _blocked) return;
            int rc = -1;
            try { rc = Libc.system((on ? Receiver.Block : Receiver.Unblock) + " >/dev/null 2>&1"); } catch (Exception) { }
            Log("volume-app " + (on ? "blocked" : "given back") + " rc=" + rc);
            _blocked = on && rc == 0;
        }

        private static bool CecWrite(byte[] frame)
        {
            int fd = Libc.open(Receiver.CecDevice, Libc.O_WRONLY);
            if (fd < 0) return false;
            try { return (long)Libc.write(fd, frame, (UIntPtr)frame.Length) == frame.Length; }
            finally { Libc.close(fd); }
        }

        private static void ToSamsung(string key, bool suspendClaim)
        {
            // A claimed key sent on with input_keyevent would come straight back: the claim is given back first (until the output changes,
            // unless the screen is off: then the tick takes it again once the screen is back on).
            if (_grab != null && _grab.Held)
            {
                _grab.Set(false);
                if (suspendClaim) _grabSuspended = true;
                WriteState(suspendClaim ? "off (key sent to Samsung)" : "off (screen off)");
            }
            Block(false);
            int rc = Libc.system(Receiver.SamsungKey(key) + " >/dev/null 2>&1 &");
            Log("key " + key + " passed to Samsung rc=" + rc);
        }

        private static void ToSamsung(string key) { ToSamsung(key, true); }

        private static void Key(string key, string from)
        {
            int output = Sound.SpeakerSelection();
            bool off = ScreenOff();
            Log("key " + key + " from " + from + ", output " + output + (off ? ", screen off" : ""));
            if (off) { ToSamsung(key, false); return; }
            if (output != Sound.ReceiverArc) { ToSamsung(key); return; }
            Block(true);
            if (!_blocked) { ToSamsung(key); return; }
            byte ui = Receiver.UiFor(key);
            bool ok = CecWrite(Receiver.Pressed(ui)) && CecWrite(Receiver.Released());
            Log("CEC " + key + (ok ? " sent" : " refused"));
            if (!ok) { ToSamsung(key); return; }
            ShowLevel();
            // The soundbar answers over CEC a little later: read again every 100 ms for 1.5 s after the last press.
            _pollTicks = 15;
            if (_pollTimer == IntPtr.Zero) _pollTimer = Efl.ecore_timer_add(0.1, PollCb, IntPtr.Zero);
        }

        private static bool ReadLevel(out int level, out bool muted)
        {
            level = 0; muted = false;
            IntPtr p = IntPtr.Zero;
            try
            {
                p = Efl.vconf_get_str(Receiver.LevelKey);
                if (p == IntPtr.Zero) return false;
                return Receiver.TryParse(Marshal.PtrToStringAnsi(p), out level, out muted);
            }
            catch (Exception) { return false; }
            finally { if (p != IntPtr.Zero) Libc.free(p); }
        }

        private static void ShowLevel()
        {
            int level; bool muted;
            if (ScreenOff()) return;   // nothing to see, and drawing with the display off may hold the loop
            if (!ReadLevel(out level, out muted)) { Log("no level in " + Receiver.LevelKey); return; }
            _bar.Show(level, muted);
            _shownLevel = level; _shownMute = muted;
        }

        private static byte OnPoll(IntPtr data)
        {
            try
            {
                int level; bool muted;
                if (!ScreenOff() && ReadLevel(out level, out muted) && (level != _shownLevel || muted != _shownMute)) { _bar.Show(level, muted); _shownLevel = level; _shownMute = muted; }
                if (--_pollTicks > 0) return 1;
            }
            catch (Exception ex) { Log("poll: " + ex.Message); }
            _pollTimer = IntPtr.Zero;
            return 0;
        }
    }
}
