using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Hymns.App.Controls;

/// <summary>Lays its children out left to right, starting a new row when the next one doesn't fit, each
/// centred in its row's height (for a toolbar that must not cut off its last buttons in a narrow window).</summary>
public sealed partial class WrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 4;
    public double VerticalSpacing { get; set; } = 6;

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsFinite(available.Width) ? available.Width : double.PositiveInfinity;
        foreach (UIElement c in Children) c.Measure(new Size(width, double.PositiveInfinity));
        var rows = Rows(width);
        double w = 0, h = 0;
        foreach (var r in rows) { w = Math.Max(w, r.Width); h += r.Height; }
        if (rows.Count > 1) h += VerticalSpacing * (rows.Count - 1);
        return new Size(double.IsFinite(width) ? Math.Min(w, width) : w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        var hidden = new List<UIElement>();
        var rows = Rows(final.Width, hidden);
        foreach (var c in hidden) c.Arrange(new Rect(0, 0, 0, 0));   // left out: arranged at no size
        foreach (var r in rows)
        {
            double x = 0;
            foreach (var c in r.Items)
            {
                var d = c.DesiredSize;
                c.Arrange(new Rect(x, y + (r.Height - d.Height) / 2, d.Width, d.Height));
                x += d.Width + HorizontalSpacing;
            }
            y += r.Height + VerticalSpacing;
        }
        return final;
    }

    sealed record Row(List<UIElement> Items) { public double Width, Height; }

    /// <summary>A divider (a Rectangle) only separates things within a row: one that would begin or end a
    /// row isn't shown.</summary>
    static bool IsDivider(UIElement c) => c is Microsoft.UI.Xaml.Shapes.Rectangle;

    List<Row> Rows(double width, List<UIElement>? hidden = null)
    {
        var rows = new List<Row>();
        Row? row = null;
        foreach (UIElement c in Children)
        {
            if (c.Visibility == Visibility.Collapsed) continue;
            var d = c.DesiredSize;
            if (row == null || (row.Items.Count > 0 && row.Width + HorizontalSpacing + d.Width > width))
            {
                if (row != null) TrimDivider(row, hidden);
                if (IsDivider(c)) { hidden?.Add(c); continue; }
                rows.Add(row = new Row([]));
            }
            row.Width += (row.Items.Count > 0 ? HorizontalSpacing : 0) + d.Width;
            row.Height = Math.Max(row.Height, d.Height);
            row.Items.Add(c);
        }
        if (row != null) TrimDivider(row, hidden);
        return rows;
    }

    void TrimDivider(Row row, List<UIElement>? hidden)
    {
        if (row.Items.Count == 0 || !IsDivider(row.Items[^1])) return;
        var last = row.Items[^1];
        row.Items.RemoveAt(row.Items.Count - 1);
        row.Width -= last.DesiredSize.Width + (row.Items.Count > 0 ? HorizontalSpacing : 0);
        hidden?.Add(last);
    }
}
