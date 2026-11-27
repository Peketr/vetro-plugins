using System;
using System.Runtime.InteropServices;

namespace SoundbarOverlay
{
    /// <summary>The EFL, libc, vconf and sound-manager calls the helper needs. The signatures are the ones Vetro's launcher uses
    /// (dock/src/Native/Efl.cs, Libc.cs, Sound.cs), checked there against the TV firmware's libraries; copied, not shared.</summary>
    internal static class Efl
    {
        private const string Elm = "libelementary.so.1", Evas = "libevas.so.1", Ecore = "libecore.so.1";
        public const int ElmWinNotification = 12, EcoreFdRead = 1, EvasLoadErrorNone = 0;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate byte TaskCb(IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate byte FdCb(IntPtr data, IntPtr handler);

        [DllImport(Elm)] public static extern int elm_init(int argc, IntPtr argv);
        [DllImport(Elm)] public static extern void elm_run();
        [DllImport(Elm)] public static extern void elm_exit();
        [DllImport(Elm)] public static extern IntPtr elm_win_add(IntPtr parent, string name, int type);
        [DllImport(Elm)] public static extern void elm_win_title_set(IntPtr win, string title);
        [DllImport(Elm)] public static extern void elm_win_alpha_set(IntPtr win, [MarshalAs(UnmanagedType.U1)] bool alpha);
        [DllImport(Elm)] public static extern void elm_win_borderless_set(IntPtr win, [MarshalAs(UnmanagedType.U1)] bool borderless);
        [DllImport(Elm)] public static extern void elm_win_prop_focus_skip_set(IntPtr win, [MarshalAs(UnmanagedType.U1)] bool skip);
        [DllImport(Elm)] public static extern void elm_win_layer_set(IntPtr win, int layer);
        [DllImport(Elm)] public static extern int elm_win_aux_hint_add(IntPtr win, string hint, string val);
        [DllImport(Elm)] public static extern void elm_win_raise(IntPtr win);
        // The key claim at the compositor (Tizen keyrouter), as Vetro's launcher claims XF86Home (--claim-home). Modifiers are an
        // Evas_Modifier_Mask (unsigned long long); the mode is an Elm_Win_Keygrab_Mode bit (EXCLUSIVE = 1 << 10).
        public const int KeygrabExclusive = 1 << 10;
        [DllImport(Elm)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool elm_win_keygrab_set(IntPtr win, string key, ulong modifiers, ulong notModifiers, int priority, int grabMode);
        [DllImport(Elm)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool elm_win_keygrab_unset(IntPtr win, string key, ulong modifiers, ulong notModifiers);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate byte EventCb(IntPtr data, int type, IntPtr ev);
        [DllImport(Ecore)] public static extern IntPtr ecore_event_handler_add(int type, EventCb func, IntPtr data);
        [DllImport(Evas)] public static extern void evas_object_del(IntPtr obj);

        [DllImport(Evas)] public static extern IntPtr evas_object_evas_get(IntPtr obj);
        [DllImport(Evas)] public static extern void evas_object_move(IntPtr obj, int x, int y);
        [DllImport(Evas)] public static extern void evas_object_resize(IntPtr obj, int w, int h);
        [DllImport(Evas)] public static extern void evas_object_show(IntPtr obj);
        [DllImport(Evas)] public static extern void evas_object_hide(IntPtr obj);
        [DllImport(Evas)] public static extern void evas_object_color_set(IntPtr obj, int r, int g, int b, int a);
        [DllImport(Evas)] public static extern void evas_object_clip_set(IntPtr obj, IntPtr clip);
        [DllImport(Evas)] public static extern IntPtr evas_object_rectangle_add(IntPtr evas);
        [DllImport(Evas)] public static extern void evas_object_pass_events_set(IntPtr obj, [MarshalAs(UnmanagedType.U1)] bool pass);
        [DllImport(Evas)] public static extern IntPtr evas_object_image_add(IntPtr evas);
        [DllImport(Evas)] public static extern void evas_object_image_file_set(IntPtr img, string file, string key);
        [DllImport(Evas)] public static extern int evas_object_image_load_error_get(IntPtr img);
        [DllImport(Evas)] public static extern void evas_object_image_filled_set(IntPtr img, [MarshalAs(UnmanagedType.U1)] bool filled);
        [DllImport(Evas)] public static extern void evas_object_image_border_set(IntPtr img, int l, int r, int t, int b);
        [DllImport(Evas)] public static extern void evas_object_image_border_center_fill_set(IntPtr img, int mode);
        [DllImport(Evas)] public static extern void evas_object_image_smooth_scale_set(IntPtr img, [MarshalAs(UnmanagedType.U1)] bool smooth);
        [DllImport(Evas)] public static extern IntPtr evas_object_text_add(IntPtr evas);
        [DllImport(Evas)] public static extern void evas_object_text_font_set(IntPtr txt, string font, int size);
        [DllImport(Evas)] public static extern void evas_object_text_text_set(IntPtr txt, string text);
        [DllImport(Evas)] public static extern int evas_object_text_horiz_advance_get(IntPtr txt);
        [DllImport(Evas)] public static extern int evas_object_text_vert_advance_get(IntPtr txt);

        [DllImport(Ecore)] public static extern double ecore_time_get();
        [DllImport(Ecore)] public static extern IntPtr ecore_animator_add(TaskCb func, IntPtr data);
        [DllImport(Ecore)] public static extern IntPtr ecore_timer_add(double inSeconds, TaskCb func, IntPtr data);
        [DllImport(Ecore)] public static extern IntPtr ecore_timer_del(IntPtr timer);
        [DllImport(Ecore)] public static extern IntPtr ecore_main_fd_handler_add(int fd, int flags, FdCb func, IntPtr data, IntPtr bufFunc, IntPtr bufData);

        [DllImport("libcapi-ui-efl-util.so.0")] public static extern int efl_util_set_notification_window_level(IntPtr win, int level);
        /// <summary>A malloc'd copy of a string key, or IntPtr.Zero; free it with Libc.free.</summary>
        [DllImport("libvconf.so.0")] public static extern IntPtr vconf_get_str(string key);
        [DllImport("libvconf.so.0")] public static extern int vconf_get_int(string key, out int value);
    }

    internal static class Libc
    {
        private const string C = "libc.so.6";
        public const int O_RDWR = 2, O_WRONLY = 1, O_NONBLOCK = 0x800;
        [DllImport(C, SetLastError = true)] public static extern int setenv(string name, string value, int overwrite);
        [DllImport(C, SetLastError = true)] public static extern int mkfifo(string path, uint mode);
        [DllImport(C, SetLastError = true)] public static extern int open(string path, int flags);
        [DllImport(C, SetLastError = true)] public static extern int close(int fd);
        [DllImport(C, SetLastError = true)] public static extern IntPtr read(int fd, byte[] buf, UIntPtr count);
        [DllImport(C, SetLastError = true)] public static extern IntPtr write(int fd, byte[] buf, UIntPtr count);
        [DllImport(C, SetLastError = true)] public static extern int unlink(string path);
        [DllImport(C, SetLastError = true)] public static extern int chmod(string path, uint mode);
        [DllImport(C, SetLastError = true)] public static extern int chown(string path, int owner, int group);
        [DllImport(C)] public static extern uint getuid();
        [DllImport(C)] public static extern int getpid();
        [DllImport(C)] public static extern int system(string command);
        [DllImport(C)] public static extern void free(IntPtr p);
    }

    /// <summary>The TV's sound output (libcapi-media-sound-manager-tv): speaker selection 2 is a receiver or soundbar on HDMI ARC/eARC.</summary>
    internal static class Sound
    {
        public const int ReceiverArc = 2;
        [DllImport("libcapi-media-sound-manager-tv.so.0", EntryPoint = "sound_manager_get_speaker_selection")] private static extern int GetSpeaker(out int type);

        public static int SpeakerSelection()
        {
            try { int t; return GetSpeaker(out t) == 0 ? t : -1; } catch (Exception) { return -1; }
        }
    }
}
