using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using HordeTray.Monitoring;

namespace HordeTray.Ui;

/// <summary>What the tray icon shows. Two equal looks draw the same icon.</summary>
public readonly record struct TrayLook(bool Connected, Health Health, int? ProgressStep)
{
    public const int ProgressSteps = 24;

    public static TrayLook From(MonitorSnapshot snapshot) => new(
        snapshot.Connection == ConnectionState.Online,
        snapshot.Health,
        snapshot.Progress is double p ? (int)Math.Round(p * ProgressSteps) : null);
}

/// <summary>
/// Draws the tray icon. Idle: a disc with a check, "!" or cross. Working: a progress ring around a disc
/// that keeps the health color. Disconnected: an empty ring. Shapes differ so color is never the only cue.
/// </summary>
public static class TrayIconRenderer
{
    private static readonly Color s_running = Color.FromArgb(0x4C, 0x9D, 0xFF);
    private static readonly Color s_neutral = Color.FromArgb(0x8D, 0x95, 0xA1);

    public static Bitmap Draw(TrayLook look, int size)
    {
        Bitmap bitmap = new(size, size);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / 16f, size / 16f);

        if (!look.Connected)
        {
            using Pen ring = new(s_neutral, 2f);
            g.DrawEllipse(ring, 2.5f, 2.5f, 11, 11);
            g.DrawLine(ring, 4.2f, 11.8f, 11.8f, 4.2f);
            return bitmap;
        }

        Color color = look.Health switch
        {
            Health.Good => Color.FromArgb(0x2F, 0xA8, 0x5A),
            Health.Warnings => Color.FromArgb(0xE0, 0x96, 0x1A),
            Health.Bad => Color.FromArgb(0xE0, 0x43, 0x3B),
            _ => s_neutral,
        };
        using SolidBrush fill = new(color);

        if (look.ProgressStep is int step)
        {
            using Pen track = new(Color.FromArgb(0x70, s_neutral), 2.4f);
            using Pen arc = new(s_running, 2.4f);
            g.DrawEllipse(track, 1.7f, 1.7f, 12.6f, 12.6f);
            // Never fully empty, so that a job that just started is visible.
            g.DrawArc(arc, 1.7f, 1.7f, 12.6f, 12.6f, -90, Math.Max(step, 2) * 360f / TrayLook.ProgressSteps);
            g.FillEllipse(fill, 4.6f, 4.6f, 6.8f, 6.8f);
            return bitmap;
        }

        g.FillEllipse(fill, 0.75f, 0.75f, 14.5f, 14.5f);
        using Pen glyph = new(Color.White, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        switch (look.Health)
        {
            case Health.Good:
                g.DrawLines(glyph, [new PointF(4.8f, 8.3f), new PointF(7.1f, 10.6f), new PointF(11.3f, 5.7f)]);
                break;
            case Health.Warnings:
                g.DrawLine(glyph, 8, 4.3f, 8, 8.6f);
                g.DrawLine(glyph, 8, 11.6f, 8, 11.65f);
                break;
            case Health.Bad:
                g.DrawLine(glyph, 5.4f, 5.4f, 10.6f, 10.6f);
                g.DrawLine(glyph, 10.6f, 5.4f, 5.4f, 10.6f);
                break;
            default:
                g.DrawLine(glyph, 5, 8, 11, 8);
                break;
        }
        return bitmap;
    }

    /// <summary>Creates an icon that owns its data, without leaking the GDI handle.</summary>
    public static Icon CreateIcon(TrayLook look, int size)
    {
        using Bitmap bitmap = Draw(look, size);
        nint handle = bitmap.GetHicon();
        try
        {
            using Icon borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DestroyIcon(nint handle);
}
