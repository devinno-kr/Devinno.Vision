using System.Drawing;
using Devinno.Vision.UI;
using Devinno.Vision.WinForms;

namespace Devinno.Vision.Studio.Tests;

// WinForms 컨트롤 — Devinno.UI 없이 같은 그림을 그린다 (그리기 · ROI 끌기는 Devinno.UI 위젯과 같은 코드, 그쪽 테스트가 본다)
public class WinFormsViewTests
{
    private static Bitmap Paint(VisionViewControl control)
    {
        var bmp = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        return bmp;
    }

    [Fact]
    public async Task Control_draws_the_result_with_a_korean_label_and_the_judgment()
    {
        var job = new VisionJob("j").Add("왼쪽 구멍", roi: () => VisionRoi.Rect(138, 130, 60, 60), ctx => ctx.Value("개수", 0, min: 1, max: 1, code: "HOLE"));
        using var img = VisionImage.Load(Samples.Plate("02_missinghole.bmp"));
        using var r = await job.RunAsync(img);
        Assert.Equal(VisionState.Ng, r.State);

        var view = new DvVisionView();
        using var control = new VisionViewControl { Width = 640, Height = 480 };
        using (var empty = Paint(control))
            Assert.Equal(empty.GetPixel(5, 5), empty.GetPixel(600, 400));   // View 가 없으면 바탕만

        control.View = view;
        view.Show(r);
        using var shot = Paint(control);

        var badge = shot.GetPixel(12, 12);   // 왼쪽 위의 NG 배지 (빨강)
        Assert.True(badge.R > 200 && badge.G < 110, $"NG badge color: {badge}");
        var roiEdge = shot.GetPixel(138, 160);   // ROI 왼쪽 변 (NG = 빨강, 굵기 2)
        Assert.True(roiEdge.R > 150 && roiEdge.G < 120, $"ROI border color: {roiEdge}");
        Assert.NotEqual(shot.GetPixel(5, 470).ToArgb(), badge.ToArgb());

        control.View = null;   // 떼면 다시 바탕만, 뷰가 컨트롤을 붙잡지 않는다
        view.Show(img);
        using var cleared = Paint(control);
        Assert.Equal(cleared.GetPixel(5, 5), cleared.GetPixel(320, 240));
    }
}
