using System.ComponentModel;
using Devinno.Vision.UI;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace Devinno.Vision.WinForms;

/// <summary>
/// Shows a <see cref="DvVisionView"/> in a WinForms form: the image, ROI borders colored by step state, overlays, the judgment and warnings,
/// and the ROI being taught (the operator drags it with the mouse). It draws the same picture as the <c>VisionView</c> tag of Devinno.Vision.UI.
/// </summary>
/// <remarks>
/// Set <see cref="View"/> once and keep calling <c>View.Show(...)</c> from any thread; the control repaints itself.
/// <see cref="DvVisionView.RoiChanged"/> is raised on the UI thread.
/// </remarks>
/// <example>
/// <code>
/// var view = new DvVisionView();
/// form.Controls.Add(new VisionViewControl { Dock = DockStyle.Fill, View = view });
///
/// using var img = await camera.Grab(ct);
/// using var r = await job.RunAsync(img, ct);
/// view.Show(r);          // any thread; the view keeps its own copy, so r and img can be disposed
/// </code>
/// </example>
public sealed class VisionViewControl : SKControl
{
    private readonly VisionViewPainter _painter = new();
    private readonly Style _style = new();
    private DvVisionView? _view;

    /// <summary>What to show. <see langword="null"/> (default) = an empty view.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DvVisionView? View
    {
        get => _view;
        set
        {
            if (_view is not null) _view.Invalidated -= Wake;
            _view = value;
            if (_view is not null) _view.Invalidated += Wake;
            Invalidate();
        }
    }

    // Show 는 어느 스레드에서든 온다 → UI 스레드에서 다시 그린다. 창이 아직 없거나 닫히는 중이면 무시
    private void Wake()
    {
        if (!IsHandleCreated || IsDisposed)
            return;
        try { BeginInvoke(Invalidate); }
        catch (InvalidOperationException) { }
    }

    /// <inheritdoc/>
    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        var bounds = SKRect.Create(e.Info.Width, e.Info.Height);
        if (_view is { } view)
            _painter.Paint(e.Surface.Canvas, bounds, view, _style);
        else
            e.Surface.Canvas.Clear(_style.Color("surface-sunken"));
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && _view is { } view && _painter.PointerDown(view, new SKPoint(e.X, e.Y)))
            Capture = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_painter.Dragging)
            return;
        _painter.PointerMove(new SKPoint(e.X, e.Y));
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_painter.Dragging)
            return;
        if (_view is { } view)
            _painter.PointerUp(view, new SKPoint(e.X, e.Y));
        else
            _painter.PointerCancel();
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture || !_painter.Dragging)
            return;
        _painter.PointerCancel();   // 끄는 도중에 다른 창이 마우스를 가져갔다
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            View = null;
            _style.Dispose();
        }
        base.Dispose(disposing);
    }

    // 색 = 어두운 화면용 고정 값, 글자 = 시스템 글꼴 + 없는 글자(한글 등)는 그 글자를 가진 글꼴로
    private sealed class Style : IViewStyle, IDisposable
    {
        private readonly Dictionary<(int Weight, bool Fallback), SKTypeface> _faces = [];

        public SKColor Color(string tone) => tone switch
        {
            "surface-sunken" => new SKColor(0x0B, 0x12, 0x20),
            "tone-success" => new SKColor(0x10, 0xB9, 0x81),
            "tone-danger" => new SKColor(0xEF, 0x44, 0x44),
            "tone-warning" => new SKColor(0xF5, 0x9E, 0x0B),
            "tone-info" => new SKColor(0x3B, 0x82, 0xF6),
            "primary" => new SKColor(0x60, 0xA5, 0xFA),
            _ => new SKColor(0x94, 0xA3, 0xB8),   // text-muted
        };

        public float MeasureText(string text, float size, int weight = 400)
        {
            using var font = new SKFont(Face(text, weight), size);
            return font.MeasureText(text);
        }

        public void DrawText(SKCanvas canvas, string text, float x, float y, float size, SKColor color, int weight = 400)
        {
            using var font = new SKFont(Face(text, weight), size) { Edging = SKFontEdging.SubpixelAntialias };
            using var paint = new SKPaint { IsAntialias = true, Color = color };
            canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
        }

        // Skia 는 글꼴에 없는 글자를 다른 글꼴로 바꿔 그려 주지 않는다 (네모로 나온다) → 그 글자를 가진 글꼴을 찾아 문자열 전체에 쓴다
        private SKTypeface Face(string text, int weight)
        {
            var style = new SKFontStyle(weight, (int)SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            if (!_faces.TryGetValue((weight, false), out var face))
                _faces[(weight, false)] = face = SKTypeface.FromFamilyName(SystemFonts.MessageBoxFont?.FontFamily.Name, style) ?? SKTypeface.Default;
            var missing = text.FirstOrDefault(c => c > 0x7F && !face.ContainsGlyph(c));
            if (missing == 0)
                return face;
            if (_faces.TryGetValue((weight, true), out var other) && other.ContainsGlyph(missing))
                return other;
            other = SKFontManager.Default.MatchCharacter(null, style, null, missing);
            if (other is null)
                return face;
            _faces[(weight, true)] = other;
            return other;
        }

        public void Dispose()
        {
            foreach (var f in _faces.Values)
                if (f != SKTypeface.Default) f.Dispose();
            _faces.Clear();
        }
    }
}
