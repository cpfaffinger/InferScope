using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using InferScope.Core.Util;

namespace InferScope.App.Controls;

/// <summary>Renders <see cref="TextDiff"/> segments with inserted/deleted highlighting.</summary>
public sealed class DiffViewer : System.Windows.Controls.RichTextBox
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<DiffSegment>), typeof(DiffViewer), new PropertyMetadata(null, (d, _) => ((DiffViewer)d).Render()));

    private static readonly Brush InsertedBackground = Make(0x55, 0x2E, 0xA0, 0x43);
    private static readonly Brush DeletedBackground = Make(0x55, 0xDA, 0x36, 0x33);

    public DiffViewer()
    {
        IsReadOnly = true;
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        FontSize = 13;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
    }

    public IReadOnlyList<DiffSegment>? Segments
    {
        get => (IReadOnlyList<DiffSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    private static SolidColorBrush Make(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Render()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        foreach (var segment in Segments ?? [])
        {
            var run = new Run(segment.Text);
            switch (segment.Kind)
            {
                case DiffKind.Inserted:
                    run.Background = InsertedBackground;
                    break;
                case DiffKind.Deleted:
                    run.Background = DeletedBackground;
                    run.TextDecorations = TextDecorations.Strikethrough;
                    break;
            }

            paragraph.Inlines.Add(run);
        }

        Document = new FlowDocument(paragraph) { PagePadding = new Thickness(4) };
    }
}
