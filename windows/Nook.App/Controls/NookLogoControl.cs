using System.Windows;
using System.Windows.Media;
using Nook.Core.Models;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;
using MediaPoint = System.Windows.Point;

namespace Nook.App.Controls;

/// <summary>
/// Vector WPF control rendering Nook's folded porcelain note + velvet pocket + keyhole medallion,
/// dynamically tinted by the active PastelPalette.
/// </summary>
internal sealed class NookLogoControl : FrameworkElement
{
    private PastelPalette _palette = PastelTheme.Sakura.Palette();
    private bool _showLockBadge;

    public NookLogoControl(double size = 26, bool showLockBadge = false)
    {
        Width = size;
        Height = size;
        _showLockBadge = showLockBadge;
    }

    public void Update(PastelPalette palette, bool showLockBadge = false)
    {
        _palette = palette;
        _showLockBadge = showLockBadge;
        InvalidateVisual();
    }

    private static MediaColor ToColor(PastelColor c) => MediaColor.FromArgb(c.A, c.R, c.G, c.B);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var s = Math.Min(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
        if (s <= 0) return;

        // 1. Squircle background
        var bgGrad = new LinearGradientBrush(
            ToColor(_palette.AccentSoft),
            ToColor(_palette.Swatch),
            new MediaPoint(0, 0),
            new MediaPoint(1, 1));
        var borderPen = new MediaPen(new SolidColorBrush(ToColor(_palette.Border)), Math.Max(1.0, s * 0.03));
        dc.DrawRoundedRectangle(bgGrad, borderPen, new Rect(0, 0, s, s), s * 0.23, s * 0.23);

        // 2. Porcelain folded note card
        var noteX = s * 0.21;
        var noteY = s * 0.15;
        var noteW = s * 0.58;
        var noteH = s * 0.68;
        var fold = s * 0.14;
        var r = s * 0.075;

        var noteGeo = new StreamGeometry();
        using (var ctx = noteGeo.Open())
        {
            ctx.BeginFigure(new MediaPoint(noteX + r, noteY), isFilled: true, isClosed: true);
            ctx.LineTo(new MediaPoint(noteX + noteW - fold, noteY), true, false);
            ctx.LineTo(new MediaPoint(noteX + noteW, noteY + fold), true, false);
            ctx.LineTo(new MediaPoint(noteX + noteW, noteY + noteH - r), true, false);
            ctx.QuadraticBezierTo(new MediaPoint(noteX + noteW, noteY + noteH), new MediaPoint(noteX + noteW - r, noteY + noteH), true, false);
            ctx.LineTo(new MediaPoint(noteX + r, noteY + noteH), true, false);
            ctx.QuadraticBezierTo(new MediaPoint(noteX, noteY + noteH), new MediaPoint(noteX, noteY + noteH - r), true, false);
            ctx.LineTo(new MediaPoint(noteX, noteY + r), true, false);
            ctx.QuadraticBezierTo(new MediaPoint(noteX, noteY), new MediaPoint(noteX + r, noteY), true, false);
        }
        dc.DrawGeometry(System.Windows.Media.Brushes.White, null, noteGeo);

        // Dog-ear flap
        var flapGeo = new StreamGeometry();
        using (var ctx = flapGeo.Open())
        {
            ctx.BeginFigure(new MediaPoint(noteX + noteW - fold, noteY), true, true);
            ctx.LineTo(new MediaPoint(noteX + noteW, noteY + fold), true, false);
            ctx.LineTo(new MediaPoint(noteX + noteW - fold, noteY + fold), true, false);
        }
        dc.DrawGeometry(new SolidColorBrush(ToColor(_palette.Swatch)), null, flapGeo);

        if (s >= 30)
        {
            var lineH = Math.Max(1.8, s * 0.045);
            var accentLine = new SolidColorBrush(MediaColor.FromArgb(155, _palette.Accent.R, _palette.Accent.G, _palette.Accent.B));
            dc.DrawRoundedRectangle(
                accentLine,
                null,
                new Rect(noteX + noteW * 0.16, noteY + noteH * 0.21, noteW * 0.44, lineH),
                lineH / 2,
                lineH / 2);
        }

        // 3. Lower Nook pocket band
        var pocketX = s * 0.18;
        var pocketW = s * 0.64;
        var pocketTop = s * 0.47;
        var pocketBottom = s * 0.85;
        var pocketR = s * 0.095;

        var pocketGeo = new StreamGeometry();
        using (var ctx = pocketGeo.Open())
        {
            ctx.BeginFigure(new MediaPoint(pocketX, pocketTop), true, true);
            ctx.QuadraticBezierTo(new MediaPoint(s * 0.5, pocketTop + s * 0.085), new MediaPoint(pocketX + pocketW, pocketTop), true, false);
            ctx.LineTo(new MediaPoint(pocketX + pocketW, pocketBottom - pocketR), true, false);
            ctx.QuadraticBezierTo(new MediaPoint(pocketX + pocketW, pocketBottom), new MediaPoint(pocketX + pocketW - pocketR, pocketBottom), true, false);
            ctx.LineTo(new MediaPoint(pocketX + pocketR, pocketBottom), true, false);
            ctx.QuadraticBezierTo(new MediaPoint(pocketX, pocketBottom), new MediaPoint(pocketX, pocketBottom - pocketR), true, false);
        }
        dc.DrawGeometry(new SolidColorBrush(ToColor(_palette.Accent)), null, pocketGeo);

        // 4. White medallion + keyhole
        var medCenter = new MediaPoint(s * 0.5, pocketTop + (pocketBottom - pocketTop) * 0.53);
        var medR = Math.Max(2.8, s * 0.118);
        dc.DrawEllipse(System.Windows.Media.Brushes.White, null, medCenter, medR, medR);

        var inkBrush = new SolidColorBrush(ToColor(_palette.PrimaryInk));
        var headR = medR * 0.35;
        var headY = medCenter.Y - medR * 0.16;
        dc.DrawEllipse(inkBrush, null, new MediaPoint(medCenter.X, headY), headR, headR);

        var slotGeo = new StreamGeometry();
        using (var ctx = slotGeo.Open())
        {
            ctx.BeginFigure(new MediaPoint(medCenter.X - headR * 0.56, headY + headR * 0.30), true, true);
            ctx.LineTo(new MediaPoint(medCenter.X + headR * 0.56, headY + headR * 0.30), true, false);
            ctx.LineTo(new MediaPoint(medCenter.X + headR * 0.86, medCenter.Y + medR * 0.52), true, false);
            ctx.LineTo(new MediaPoint(medCenter.X - headR * 0.86, medCenter.Y + medR * 0.52), true, false);
        }
        dc.DrawGeometry(inkBrush, null, slotGeo);

        if (_showLockBadge)
        {
            var badgeR = s * 0.17;
            var badgeCenter = new MediaPoint(s - badgeR * 0.85, s - badgeR * 0.85);
            dc.DrawEllipse(System.Windows.Media.Brushes.White, new MediaPen(new SolidColorBrush(ToColor(_palette.Border)), 1.0), badgeCenter, badgeR, badgeR);
            dc.DrawRoundedRectangle(new SolidColorBrush(ToColor(_palette.Accent)), null,
                new Rect(badgeCenter.X - badgeR * 0.45, badgeCenter.Y - badgeR * 0.1, badgeR * 0.9, badgeR * 0.72), 2, 2);
        }
    }
}
