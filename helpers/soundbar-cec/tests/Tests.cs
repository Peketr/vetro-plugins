using System;
using System.Linq;
using System.Text;
using SoundbarOverlay;

// The parts of the helper that need no TV: the soundbar's level, the CEC frames, the FIFO words and the bar's geometry.
//   dotnet run --project shards/soundbar-cec-overlay/tests
internal static class Tests
{
    private static int _failed, _run;
    private static void Check(bool ok, string what) { _run++; if (!ok) { _failed++; Console.WriteLine("FAIL " + what); } }

    public static int Main()
    {
        int level; bool muted;
        Check(Receiver.TryParse("{\"mute\":\"off\",\"volumekey\":\"none\",\"volumelevel\":\"8\"}", out level, out muted) && level == 8 && !muted, "S95B level");
        Check(Receiver.TryParse("{\"mute\":\"on\",\"volumelevel\":23}", out level, out muted) && level == 23 && muted, "muted, number");
        Check(!Receiver.TryParse("{\"volumelevel\":\"101\"}", out level, out muted), "over 100 refused");
        Check(!Receiver.TryParse("", out level, out muted) && !Receiver.TryParse(null, out level, out muted), "empty");
        Check(!Receiver.TryParse("{\"mute\":\"off\"}", out level, out muted), "no level");

        Check(Receiver.Pressed(Receiver.UiFor("up")).SequenceEqual(new byte[] { 3, 5, 0x44, 0x41 }), "up frame (as written by hand on the S95B)");
        Check(Receiver.Pressed(Receiver.UiFor("down")).SequenceEqual(new byte[] { 3, 5, 0x44, 0x42 }), "down frame");
        Check(Receiver.Pressed(Receiver.UiFor("mute")).SequenceEqual(new byte[] { 3, 5, 0x44, 0x43 }), "mute frame");
        Check(Receiver.Released().SequenceEqual(new byte[] { 2, 5, 0x45 }), "release frame");
        Check(Receiver.SamsungKey("up").EndsWith("XF86AudioRaiseVolume") && Receiver.SamsungKey("mute").EndsWith("XF86AudioMute"), "Samsung keys");

        var r = new LineReader();
        byte[] a = Encoding.ASCII.GetBytes("up\ndo"), b = Encoding.ASCII.GetBytes("wn\nbogus\nmute\n");
        var words = r.Feed(a, a.Length).Concat(r.Feed(b, b.Length)).ToList();
        Check(string.Join(",", words) == "up,down,mute", "split lines and unknown words: " + string.Join(",", words));
        byte[] big = Encoding.ASCII.GetBytes(new string('u', 100) + "up\nshow\n");
        Check(string.Join(",", r.Feed(big, big.Length)) == "show", "an overlong line is dropped whole");

        var left = Placement.For(Edge.Left, 1920, 1080);
        Check(left.Vertical && left.BodyX == 96 && left.BodyY == (1080 - 440) / 2, "left edge");
        var right = Placement.For(Edge.Right, 1920, 1080);
        Check(right.BodyX + right.BodyW == 1920 - 96 && right.WinX + right.WinW <= 1920, "right edge inside the screen");
        var bottom = Placement.For(Edge.Bottom, 1920, 1080);
        Check(!bottom.Vertical && bottom.BodyY + bottom.BodyH == 1080 - 96 && bottom.LabelY < bottom.BodyY, "bottom: name above");
        var cl = ClassicPlacement.For(Edge.Left, 1920, 1080); var cb = ClassicPlacement.For(Edge.Bottom, 1920, 1080);
        Check(cl.Vertical && cl.BodyX == 96 && cl.BodyY == (1080 - 480) / 2, "classic left edge");
        Check(!cb.Vertical && cb.BodyY == 1080 - 96 - 88 && cb.BodyX == (1920 - 640) / 2, "classic bottom edge");
        Check(ClassicPlacement.For(Edge.Right, 1920, 1080).BodyX == 1920 - 96 - 88, "classic right edge");
        Check(Bars.ParseStyle("Classic") == Style.Classic && Bars.ParseStyle("modern") == Style.Modern && Bars.ParseStyle(null) == Style.Modern, "style names");
        Check(Placement.ParseEdge("TOP") == Edge.Top && Placement.ParseEdge("x") == Edge.Left, "edge names");

        Check(Placement.Fill(0, false, 432) == 0 && Placement.Fill(50, true, 432) == 0, "silent or muted: no fill");
        Check(Placement.Fill(1, false, 432) >= 1 && Placement.Fill(100, false, 432) == 432 && Placement.Fill(50, false, 432) == 216, "fill length");
        Check(Placement.Alpha(0, 0, 1.6) == 0 && Placement.Alpha(0.5, 0, 1.6) == 1 && Placement.Alpha(2.0, 0, 1.6) <= 0, "fade");

        Check(KeyGrab.WordFor("XF86AudioRaiseVolume") == "up" && KeyGrab.WordFor("XF86AudioLowerVolume") == "down" && KeyGrab.WordFor("XF86AudioMute") == "mute" && KeyGrab.WordFor("XF86Home") == null, "claimed key names");
        Console.WriteLine(_run - _failed + "/" + _run + " checks passed");
        return _failed == 0 ? 0 : 1;
    }
}
