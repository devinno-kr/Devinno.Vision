using System.Runtime.CompilerServices;
using Devinno.UI.App;
using Devinno.UI.Components;
using Devinno.UI.Widgets;
using SkiaSharp;

// DvVisionView 는 0.1 에서 이 어셈블리에 있었다 — 그때 빌드한 프로그램이 그대로 돌게 전달한다
[assembly: TypeForwardedTo(typeof(Devinno.Vision.UI.DvVisionView))]

namespace Devinno.Vision.UI;

/// <summary>The <c>VisionView</c> markup tag of Devinno.UI: shows a <see cref="DvVisionView"/> on a screen, <c>&lt;VisionView source="{FrontView}"/&gt;</c>.</summary>
/// <example>
/// <code>
/// // Once, before the app shows a page
/// var registry = new ComponentRegistry();
/// VisionViewMarkup.Register(registry);
/// app.Registry = registry;
/// </code>
/// </example>
public static class VisionViewMarkup
{
    /// <summary>The markup tag registered by <see cref="Register"/>. (Devinno.UI reserves tags starting with "Dv" for built-in elements.)</summary>
    public const string Tag = "VisionView";

    /// <summary>Registers the <c>VisionView</c> markup tag.</summary>
    /// <param name="registry">The app's component registry (set it as <c>app.Registry</c>).</param>
    public static void Register(ComponentRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.RegisterWidget<VisionViewWidget>(Tag);
    }
}

// <VisionView source="{Vm.FrontView}"/> — 그리기와 ROI 끌기는 Devinno.Vision.View 의 VisionViewPainter 가 한다. 여기서는 Devinno.UI 에 잇기만 한다
internal sealed class VisionViewWidget : DvWidget
{
    private readonly VisionViewPainter _painter = new();

    public override SKSize Measure(DvWidgetContext ctx, float? availableWidth) => new(640, 480);

    public override int? FrameInterval(DvWidgetContext ctx)
        => ctx.Value("source") is DvVisionView v && v.Version != _painter.Painted ? 16 : null;

    public override void Paint(SKCanvas canvas, SKRect bounds, DvWidgetContext ctx)
    {
        if (ctx.Value("source") is not DvVisionView view)
        {
            ctx.DrawText(canvas, "VisionView: bind source to a DvVisionView", bounds.Left + 8, bounds.Top + 20, 13, ctx.Color("text-muted"));
            return;
        }
        // 쉬고 있는 화면을 깨운다 (Show 는 어느 스레드에서든 온다). 같은 대리자라 여러 번 그려도 한 번만 걸린다
        view.Invalidated -= Wake;
        view.Invalidated += Wake;
        _painter.Paint(canvas, bounds, view, new Style(ctx));
    }

    public override bool OnPointerDown(DvWidgetContext ctx, SKPoint point)
        => ctx.Value("source") is DvVisionView view && _painter.PointerDown(view, point);

    public override void OnPointerMove(DvWidgetContext ctx, SKPoint point) => _painter.PointerMove(point);

    public override void OnPointerUp(DvWidgetContext ctx, SKPoint point)
    {
        if (ctx.Value("source") is DvVisionView view)
            _painter.PointerUp(view, point);
        else
            _painter.PointerCancel();
    }

    public override void OnPointerCancel(DvWidgetContext ctx) => _painter.PointerCancel();

    private static void Wake()
    {
        // 앱이 아직 없으면 무시
        try { DvApp.Current.Invalidate(); }
        catch (InvalidOperationException) { }
    }

    // 색 = 테마 토큰, 글자 = Devinno.UI 의 글꼴 (한글 포함)
    private sealed class Style(DvWidgetContext ctx) : IViewStyle
    {
        public SKColor Color(string tone) => ctx.Color(tone);

        public float MeasureText(string text, float size, int weight = 400) => ctx.MeasureText(text, size, weight);

        public void DrawText(SKCanvas canvas, string text, float x, float y, float size, SKColor color, int weight = 400)
            => ctx.DrawText(canvas, text, x, y, size, color, weight: weight);
    }
}
