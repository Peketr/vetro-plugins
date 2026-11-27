using System;
using System.IO;

namespace SoundbarOverlay
{
    /// <summary>
    /// The volume bar, adapted from Vetro UI's VolumePill (soundbar-cec-volume branch): a glass capsule, the level as a blue glow with a
    /// flat top rising from the foot, the number at the head, a soundbar (or a crossed speaker when muted) at the foot, "Soundbar" beside it.
    /// Its own window in the notification layer that never takes focus and lets every input through. The animator runs only while it moves.
    /// </summary>
    internal sealed class Bar : IBar
    {
        private const string Font = "SamsungOneUI 500";
        private const int NotificationLevelTop = 40, WindowLayer = 900;
        private const int GlowFoot = 0x1E4BD8, GlowTop = 0x5FD3FF, ShellColor = 0x243448;
        private static readonly string[] IconNames = { "vol_icon_0", "out_soundbar" };

        private readonly string _assets, _label;
        private readonly Action<string> _log;
        private readonly Placement _p;
        private IntPtr _win, _rim, _body, _track, _glow, _foot, _clip, _top, _topClip, _num, _name;
        private readonly IntPtr[] _icons = new IntPtr[2];
        private IntPtr _animator, _holdTimer;
        private readonly Efl.TaskCb _tick, _holdEnd;
        private bool _built, _failed, _shown, _muted, _topOn;
        private double _shownAt, _until;
        private int _fill, _icon;

        public Bar(string assets, string label, Action<string> log, Edge edge, int screenW, int screenH)
        {
            _assets = assets; _label = label; _log = log; _p = Placement.For(edge, screenW, screenH);
            _tick = Tick; _holdEnd = OnHoldEnd;
        }

        public void Show(int volume, bool muted)
        {
            if (!Build()) return;
            Update(volume, muted);
            double now = Efl.ecore_time_get();
            _until = now + Placement.HoldSeconds;
            if (!_shown) { _shown = true; _shownAt = now; Apply(0); Efl.evas_object_show(_win); }
            else if (now - _shownAt >= Placement.FadeInSeconds + 0.01) _shownAt = now - Placement.FadeInSeconds;   // back to full at once
            Efl.elm_win_raise(_win);
            CancelHold();
            if (_animator == IntPtr.Zero) _animator = Efl.ecore_animator_add(_tick, IntPtr.Zero);
        }

        private void CancelHold()
        {
            if (_holdTimer != IntPtr.Zero) { Efl.ecore_timer_del(_holdTimer); _holdTimer = IntPtr.Zero; }
        }

        private byte OnHoldEnd(IntPtr data)
        {
            _holdTimer = IntPtr.Zero;
            try { if (_shown && _animator == IntPtr.Zero) _animator = Efl.ecore_animator_add(_tick, IntPtr.Zero); }
            catch (Exception ex) { _log("hold: " + ex.Message); }
            return 0;
        }

        private bool Build()
        {
            if (_built) return true;
            if (_failed) return false;
            try
            {
                _win = Efl.elm_win_add(IntPtr.Zero, "soundbar-overlay", Efl.ElmWinNotification);
                if (_win == IntPtr.Zero) { _failed = true; _log("elm_win_add failed"); return false; }
                Efl.elm_win_title_set(_win, "soundbar-overlay");
                Efl.elm_win_alpha_set(_win, true);
                Efl.elm_win_borderless_set(_win, true);
                Efl.elm_win_prop_focus_skip_set(_win, true);
                Efl.efl_util_set_notification_window_level(_win, NotificationLevelTop);
                Efl.elm_win_layer_set(_win, WindowLayer);
                Efl.elm_win_aux_hint_add(_win, "wm.policy.win.user.geometry", "1");
                Efl.elm_win_aux_hint_add(_win, "wm.comp.win.effect.enable", "0");
                Efl.evas_object_move(_win, _p.WinX, _p.WinY);
                Efl.evas_object_resize(_win, _p.WinW, _p.WinH);
                Efl.evas_object_pass_events_set(_win, true);
                IntPtr evas = Efl.evas_object_evas_get(_win);
                int ox = _p.WinX, oy = _p.WinY, d = Placement.Inner, r = d / 2;
                int half = Math.Min(_p.BodyH, _p.BodyW) / 2;
                _rim = Capsule(evas, "vol_rim", half + 2, _p.BodyX - 2 - ox, _p.BodyY - 2 - oy, _p.BodyW + 4, _p.BodyH + 4);
                _body = Capsule(evas, "vol_bg", half, _p.BodyX - ox, _p.BodyY - oy, _p.BodyW, _p.BodyH);
                _track = Capsule(evas, "vol_cap", r, _p.TrackX - ox, _p.TrackY - oy, _p.TrackW, _p.TrackH);
                _foot = Capsule(evas, "vol_cap", r, _p.TrackX - ox, _p.TrackY - oy, d, d);
                _glow = Picture(evas, _p.Vertical ? "vol_fill_v" : "vol_fill_h", 0, 0, 1, 1);
                _clip = Clip(evas);
                Efl.evas_object_clip_set(_foot, _clip);
                Efl.evas_object_clip_set(_glow, _clip);
                _top = _p.Vertical
                    ? Capsule(evas, "vol_cap", r, _p.TrackX - ox, _p.TrackY - oy, d, d)
                    : Capsule(evas, "vol_cap", r, _p.TrackX + _p.TrackW - d - ox, _p.TrackY - oy, d, d);
                _topClip = Clip(evas);
                Efl.evas_object_clip_set(_top, _topClip);
                _num = Text(evas, Placement.NumberSize);
                _name = Text(evas, Placement.LabelSize);
                for (int i = 0; i < _icons.Length; i++)
                {
                    _icons[i] = Picture(evas, IconNames[i], _p.IconX - ox, _p.IconY - oy, Placement.IconSize, Placement.IconSize);
                    Efl.evas_object_hide(_icons[i]);
                }
                _built = true;
                _log("bar ready");
                return true;
            }
            catch (Exception ex) { _failed = true; _log("bar: " + ex.Message); return false; }
        }

        private static IntPtr Clip(IntPtr evas)
        {
            IntPtr c = Efl.evas_object_rectangle_add(evas);
            Efl.evas_object_color_set(c, 255, 255, 255, 255);
            Efl.evas_object_resize(c, 1, 1);
            Efl.evas_object_show(c);
            return c;
        }

        private IntPtr Picture(IntPtr evas, string name, int x, int y, int w, int h)
        {
            IntPtr img = Efl.evas_object_image_add(evas);
            Efl.evas_object_image_file_set(img, Path.Combine(_assets, name + ".png"), null);
            if (Efl.evas_object_image_load_error_get(img) != Efl.EvasLoadErrorNone) _log("asset missing " + name);
            Efl.evas_object_image_filled_set(img, true);
            Efl.evas_object_image_smooth_scale_set(img, true);
            Efl.evas_object_move(img, x, y);
            Efl.evas_object_resize(img, w, h);
            Efl.evas_object_pass_events_set(img, true);
            Efl.evas_object_show(img);
            return img;
        }

        private IntPtr Capsule(IntPtr evas, string name, int border, int x, int y, int w, int h)
        {
            IntPtr img = Picture(evas, name, x, y, w, h);
            Efl.evas_object_image_border_set(img, border, border, border, border);
            Efl.evas_object_image_border_center_fill_set(img, 1);
            return img;
        }

        private static IntPtr Text(IntPtr evas, int size)
        {
            IntPtr t = Efl.evas_object_text_add(evas);
            Efl.evas_object_text_font_set(t, Font, size);
            Efl.evas_object_pass_events_set(t, true);
            Efl.evas_object_show(t);
            return t;
        }

        private void Update(int volume, bool muted)
        {
            _muted = muted;
            int ox = _p.WinX, oy = _p.WinY, d = Placement.Inner, r = d / 2;
            int full = _p.Vertical ? _p.TrackH : _p.TrackW;
            _fill = Placement.Fill(volume, muted, full);
            _topOn = false;
            if (_fill > 0)
            {
                int len = _fill, flat = Math.Min(len, full - r);
                _topOn = len > full - r;
                if (_p.Vertical)
                {
                    int foot = _p.TrackY + _p.TrackH;
                    Efl.evas_object_move(_foot, _p.TrackX - ox, foot - d - oy);
                    Efl.evas_object_move(_glow, _p.TrackX - ox, foot - len - oy);
                    Efl.evas_object_resize(_glow, _p.TrackW, Math.Max(1, len - r));
                    Efl.evas_object_move(_clip, _p.TrackX - ox, foot - flat - oy);
                    Efl.evas_object_resize(_clip, _p.TrackW, flat);
                    if (_topOn) { Efl.evas_object_move(_topClip, _p.TrackX - ox, foot - len - oy); Efl.evas_object_resize(_topClip, _p.TrackW, len - flat); }
                }
                else
                {
                    Efl.evas_object_move(_foot, _p.TrackX - ox, _p.TrackY - oy);
                    Efl.evas_object_move(_glow, _p.TrackX + r - ox, _p.TrackY - oy);
                    Efl.evas_object_resize(_glow, Math.Max(1, len - r), _p.TrackH);
                    Efl.evas_object_move(_clip, _p.TrackX - ox, _p.TrackY - oy);
                    Efl.evas_object_resize(_clip, flat, _p.TrackH);
                    if (_topOn) { Efl.evas_object_move(_topClip, _p.TrackX + flat - ox, _p.TrackY - oy); Efl.evas_object_resize(_topClip, len - flat, _p.TrackH); }
                }
            }
            _icon = muted || volume == 0 ? 0 : 1;
            Efl.evas_object_text_text_set(_num, muted ? "—" : volume.ToString());
            int w = Efl.evas_object_text_horiz_advance_get(_num), h = Efl.evas_object_text_vert_advance_get(_num);
            int nx = _p.Vertical ? _p.NumberCenterX - w / 2 : _p.NumberRight - w;
            Efl.evas_object_move(_num, nx - ox, _p.NumberCenterY - h / 2 - oy);
            Efl.evas_object_text_text_set(_name, _label);
            int lw = Efl.evas_object_text_horiz_advance_get(_name);
            Efl.evas_object_move(_name, _p.LabelX - lw / 2 - ox, _p.LabelY - oy);
        }

        private void Apply(double a)
        {
            Tint(_rim, 0xFFFFFF, 0.30 * a);
            Tint(_body, ShellColor, 0.55 * a);
            Tint(_track, 0xFFFFFF, 0.08 * a);
            if (_fill > 0) { Tint(_glow, 0xFFFFFF, a); Tint(_foot, GlowFoot, a); Efl.evas_object_show(_glow); Efl.evas_object_show(_foot); }
            else { Efl.evas_object_hide(_glow); Efl.evas_object_hide(_foot); }
            if (_topOn) { Tint(_top, GlowTop, a); Efl.evas_object_show(_top); } else Efl.evas_object_hide(_top);
            Tint(_num, 0xFFFFFF, (_muted ? 0.55 : 0.95) * a);
            Tint(_name, 0xFFFFFF, 0.90 * a);
            for (int i = 0; i < _icons.Length; i++)
            {
                if (i == _icon) { Tint(_icons[i], 0xFFFFFF, 0.95 * a); Efl.evas_object_show(_icons[i]); }
                else Efl.evas_object_hide(_icons[i]);
            }
        }

        /// <summary>EFL colours are premultiplied: each channel is scaled by the alpha.</summary>
        private static void Tint(IntPtr obj, int rgb, double alpha)
        {
            int a = (int)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 255);
            Efl.evas_object_color_set(obj, ((rgb >> 16) & 255) * a / 255, ((rgb >> 8) & 255) * a / 255, (rgb & 255) * a / 255, a);
        }

        private byte Tick(IntPtr data)
        {
            try
            {
                double now = Efl.ecore_time_get();
                double a = Placement.Alpha(now, _shownAt, _until);
                if (a <= 0) { Efl.evas_object_hide(_win); _shown = false; _animator = IntPtr.Zero; CancelHold(); return 0; }
                Apply(a);
                if (!(a >= 1.0 && now <= _until)) return 1;
                // Full and held: nothing moves until the fade-out, so the animator stops and a one-shot timer brings it back.
                _animator = IntPtr.Zero;
                CancelHold();
                _holdTimer = Efl.ecore_timer_add(Math.Max(0.0, _until - now), _holdEnd, IntPtr.Zero);
                return 0;
            }
            catch (Exception ex) { _log("tick: " + ex.Message); _animator = IntPtr.Zero; _shown = false; CancelHold(); Efl.evas_object_hide(_win); return 0; }
        }
    }
}
