using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WorkflowRecorder.Layout;

public sealed class WpfTextMeasurer : ITextMeasurer
{
    public double PixelsPerDip { get; set; } = 1.0;

    public LayoutSize MeasureText(string text, double fontSize, string fontFamily, double maxWidth)
    {
        var sample = string.IsNullOrEmpty(text) ? "新建节点" : text;
        var typeface = new Typeface(
            new FontFamily(fontFamily),
            FontStyles.Normal,
            FontWeights.Normal,
            FontStretches.Normal);

        var formatted = new FormattedText(
            sample,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.Black,
            PixelsPerDip);

        if (!double.IsInfinity(maxWidth) && maxWidth > 0)
        {
            formatted.MaxTextWidth = maxWidth;
        }

        double width = Math.Ceiling(formatted.WidthIncludingTrailingWhitespace) + 4;
        double height = Math.Ceiling(formatted.Height) + 2;
        return new LayoutSize(width, height);
    }
}
