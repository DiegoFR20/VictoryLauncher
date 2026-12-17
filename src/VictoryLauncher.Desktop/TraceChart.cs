using System.Windows;
using System.Windows.Media;
using VictoryLauncher.Application;

namespace VictoryLauncher.Desktop;

// All series share a time axis. Gaps mean the sensor did not report a value.
public sealed class TraceChart : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(nameof(Samples),
        typeof(LivePoint[]), typeof(TraceChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public LivePoint[]? Samples { get => (LivePoint[]?)GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }

    public static readonly DependencyProperty LoadsProperty = DependencyProperty.Register(nameof(Loads),
        typeof(bool), typeof(TraceChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Loads { get => (bool)GetValue(LoadsProperty); set => SetValue(LoadsProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 2 || height < 2) return;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(15, 19, 31)), null, new Rect(RenderSize), 7, 7);
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(43, 49, 65)), 1);
        for (int i = 1; i < 4; i++) dc.DrawLine(grid, new(0, height * i / 4), new(width, height * i / 4));
        if (Samples is not { Length: > 0 } points) return;
        var duration = Math.Max(30, points[^1].Second);
        if (Loads)
        {
            Draw(p => p.Cpu, 100, Brushes.Turquoise);
            Draw(p => p.Gpu, 100, Brushes.Plum);
        }
        else
        {
            Draw(p => p.Fps, Math.Max(60, points.Max(p => p.Fps) ?? 0), Brushes.Turquoise);
            Draw(p => p.FrameMs, Math.Max(40, points.Max(p => p.FrameMs) ?? 0), Brushes.SandyBrown);
        }

        void Draw(Func<LivePoint, double?> get, double maximum, Brush brush)
        {
            var pen = new Pen(brush, 2);
            Point? previous = null;
            foreach (var sample in points)
            {
                if (get(sample) is not double value) { previous = null; continue; }
                var point = new Point(sample.Second / duration * (width - 4) + 2,
                    height - 3 - Math.Clamp(value / maximum, 0, 1) * (height - 6));
                if (previous.HasValue) dc.DrawLine(pen, previous.Value, point);
                else dc.DrawEllipse(brush, null, point, 1.5, 1.5);
                previous = point;
            }
        }
    }
}
