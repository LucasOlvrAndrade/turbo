using System.Windows;
using System.Windows.Media;
using Turbo.Core.Net;

namespace Turbo.App.Controls;

/// <summary>
/// Gráfico de linha das medidas de um trecho ao longo do teste. Picos ficam em amarelo e perdas viram traços vermelhos,
/// para que um padrão (um pico a cada minuto, por exemplo) apareça só de olhar.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(nameof(Samples), typeof(IReadOnlyList<Sample>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(nameof(Duration), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(30.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<Sample>? Samples { get => (IReadOnlyList<Sample>?)GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    /// <summary>Duração total do teste em segundos: o gráfico enche da esquerda para a direita.</summary>
    public double Duration { get => (double)GetValue(DurationProperty); set => SetValue(DurationProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    private static readonly Pen Base = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2F)), 1));
    private static readonly Pen Loss = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0xF0, 0x60, 0x5D)), 1.5));
    private static readonly Brush SpikeFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24)));

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        dc.DrawLine(Base, new Point(0, h - 0.5), new Point(w, h - 0.5));

        var samples = Samples;
        if (samples is null || samples.Count == 0) return;
        var ok = samples.Where(s => s.Ms is not null).Select(s => s.Ms!.Value).Order().ToList();
        var stats = SegmentStats.From(samples);
        var median = stats.Median ?? 1;
        var limit = SegmentStats.SpikeThreshold(median);
        // escala: o bastante para ver o normal e os picos, sem que um pico absurdo achate todo o resto
        var top = Math.Max(limit * 1.4, ok.Count == 0 ? 10 : ok[(int)(ok.Count * 0.99)] * 1.1);
        var span = Math.Max(Duration, samples[^1].At + 0.5);
        double X(double at) => Math.Min(w, at / span * w);
        double Y(double ms) => h - 2 - Math.Min(ms, top) / top * (h - 4);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            var open = false;
            foreach (var s in samples)
            {
                if (s.Ms is not { } ms) { open = false; continue; }
                var p = new Point(X(s.At), Y(ms));
                if (!open) { g.BeginFigure(p, false, false); open = true; }
                else g.LineTo(p, true, true);
            }
        }
        line.Freeze();
        var pen = new Pen(Stroke, 1.4) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);

        foreach (var s in samples)
        {
            if (s.Ms is not { } ms) dc.DrawLine(Loss, new Point(X(s.At), 0), new Point(X(s.At), h));
            else if (ms > limit) dc.DrawEllipse(SpikeFill, null, new Point(X(s.At), Y(ms)), 2, 2);
        }
    }
}
