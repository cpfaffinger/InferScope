using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using InferScope.Core.Util;

namespace InferScope.App.Controls;

/// <summary>Read-only, syntax highlighted JSON (or plain text) viewer.</summary>
public sealed class JsonViewer : System.Windows.Controls.RichTextBox
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(JsonViewer), new PropertyMetadata(null, (d, _) => ((JsonViewer)d).Render()));

    private const int HighlightLimit = 400_000;

    private static readonly Brush PropertyBrush = Make(0x4F, 0xA3, 0xE8);
    private static readonly Brush StringBrush = Make(0xD4, 0x82, 0x3A);
    private static readonly Brush NumberBrush = Make(0x3F, 0xAE, 0x6A);
    private static readonly Brush LiteralBrush = Make(0xB0, 0x6C, 0xE6);
    private static readonly Brush PunctuationBrush = Make(0x8A, 0x8F, 0x98);

    public JsonViewer()
    {
        IsReadOnly = true;
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        IsDocumentEnabled = false;
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New");
        FontSize = 12;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        Padding = new Thickness(4);
        Document = new FlowDocument { PageWidth = 4000 };
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static SolidColorBrush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Render()
    {
        var text = Text ?? string.Empty;
        var paragraph = new Paragraph { Margin = new Thickness(0), LineHeight = 1 };
        var isJson = text.Length <= HighlightLimit && JsonTools.IsValidJson(text);

        if (isJson)
        {
            var pretty = JsonTools.Pretty(text);
            foreach (var token in JsonSyntaxTokenizer.Tokenize(pretty))
            {
                var run = new Run(token.Text);
                switch (token.Kind)
                {
                    case JsonTokenKind.PropertyName: run.Foreground = PropertyBrush; break;
                    case JsonTokenKind.String: run.Foreground = StringBrush; break;
                    case JsonTokenKind.Number: run.Foreground = NumberBrush; break;
                    case JsonTokenKind.Literal: run.Foreground = LiteralBrush; break;
                    case JsonTokenKind.Punctuation: run.Foreground = PunctuationBrush; break;
                }

                paragraph.Inlines.Add(run);
            }
        }
        else
        {
            paragraph.Inlines.Add(new Run(text));
        }

        var document = new FlowDocument(paragraph)
        {
            PageWidth = isJson ? 4000 : Math.Max(200, ActualWidth - 30),
            PagePadding = new Thickness(0),
            FontFamily = FontFamily,
            FontSize = FontSize,
        };
        Document = document;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (Document is not null && sizeInfo.WidthChanged && !(Text is { } t && JsonTools.IsValidJson(t)))
        {
            Document.PageWidth = Math.Max(200, sizeInfo.NewSize.Width - 30);
        }
    }
}
