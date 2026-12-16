using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace BtAudioReceiver;

internal enum TrayState { Off, Ready, Playing, Problem }

/// <summary>Draws the tray icons at runtime (a speaker on a coloured disc) so the repo needs no binary assets.</summary>
internal static class TrayIcons
{
    private static readonly Dictionary<TrayState, Icon> Cache = new();

    public static Icon For(TrayState state)
    {
        if (Cache.TryGetValue(state, out var icon)) return icon;
        icon = Draw(state switch
        {
            TrayState.Playing => Color.FromArgb(22, 163, 74),  // green
            TrayState.Ready => Color.FromArgb(37, 99, 235),    // blue
            TrayState.Problem => Color.FromArgb(220, 38, 38),  // red
            _ => Color.FromArgb(107, 114, 128),                 // grey
        });
        Cache[state] = icon;
        return icon;
    }

    private static Icon Draw(Color background)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var disc = new SolidBrush(background);
            g.FillEllipse(disc, 1, 1, 30, 30);

            using var white = new SolidBrush(Color.White);
            g.FillRectangle(white, 7, 12, 5, 8);
            g.FillPolygon(white, new[] { new Point(12, 12), new Point(18, 7), new Point(18, 25), new Point(12, 20) });
            using var pen = new Pen(Color.White, 2.2f);
            g.DrawArc(pen, 15, 10, 9, 12, -55, 110);
            g.DrawArc(pen, 15, 6, 13, 20, -55, 110);
        }

        var handle = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
