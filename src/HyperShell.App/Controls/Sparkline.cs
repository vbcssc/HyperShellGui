using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;

namespace HyperShell.App.Controls;

public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IEnumerable), typeof(Sparkline), new PropertyMetadata(null, OnValuesChanged));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public IEnumerable? Values { get => (IEnumerable?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (Sparkline)d; if (e.OldValue is INotifyCollectionChanged oldC) oldC.CollectionChanged -= c.OnCollectionChanged; if (e.NewValue is INotifyCollectionChanged newC) newC.CollectionChanged += c.OnCollectionChanged; c.InvalidateVisual();
    }
    void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); double w = ActualWidth, h = ActualHeight; if (w < 4 || h < 4) return;
        var gridPen = new Pen((Brush)(TryFindResource("ChartGridBrush") ?? Brushes.LightGray), 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) }; dc.DrawLine(gridPen, new Point(0, h - 0.5), new Point(w, h - 0.5)); dc.DrawLine(gridPen, new Point(0, h / 2), new Point(w, h / 2));
        if (Values is null) return; var vals = new List<double?>(); foreach (var o in Values) { if (vals.Count >= 400) break; vals.Add(o is double d ? d : null); } if (vals.Count == 0) return;
        var nums = vals.Where(v => v.HasValue).Select(v => v!.Value).ToList(); if (nums.Count == 0) return; double max = nums.Max(), min = Math.Min(0, nums.Min()); if (max - min < 1e-9) max = min + 1; double pad = 4; double plotH = Math.Max(1, h - pad * 2); double dx = vals.Count > 1 ? w / (vals.Count - 1) : 0;
        var geo = new StreamGeometry(); using (var g = geo.Open()) { bool open = false; for (int i = 0; i < vals.Count; i++) { if (!vals[i].HasValue) { open = false; continue; } double x = i * dx, y = h - pad - ((vals[i]!.Value - min) / (max - min)) * plotH; var p = new Point(Math.Min(w, Math.Max(0, x)), Math.Max(pad, Math.Min(h - pad, y))); if (!open) { g.BeginFigure(p, false, false); open = true; } else g.LineTo(p, true, true); } } geo.Freeze(); var pen = new Pen(Stroke, 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; dc.DrawGeometry(null, pen, geo);
    }
}

