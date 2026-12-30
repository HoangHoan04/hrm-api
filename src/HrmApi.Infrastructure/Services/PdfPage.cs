using System.Text;
using SkiaSharp;

namespace HrmApi.Infrastructure.Services;

/// <summary>Một tài liệu A4 đang vẽ, tự sang trang.</summary>
internal sealed class PdfPage
{
    public const float Width = 595;
    public const float Height = 842;
    public const float Margin = 48;
    public const float Right = Width - Margin;
    public static readonly SKTypeface Regular = Load("DejaVuSans.ttf");
    public static readonly SKTypeface Bold = Load("DejaVuSans-Bold.ttf");
    public static readonly SKColor Ink = new(0x1F, 0x29, 0x37);
    public static readonly SKColor Muted = new(0x6B, 0x72, 0x80);
    public static readonly SKColor Line = new(0xD1, 0xD5, 0xDB);
    private readonly SKDocument _document;
    private SKCanvas _canvas;
    private float _y = Margin;

    public PdfPage(SKDocument document)
    {
        _document = document;
        _canvas = document.BeginPage(Width, Height);
    }

    public void Down(float distance) => _y += distance;

    public void Need(float space)
    {
        if (_y + space <= Height - Margin)
        {
            return;
        }

        _document.EndPage();
        _canvas = _document.BeginPage(Width, Height);
        _y = Margin;
    }

    public void Text(string? text, float x, float size, SKTypeface typeface, SKColor color, SKTextAlign align = SKTextAlign.Left, float maxWidth = float.MaxValue)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // Chữ gõ kiểu tổ hợp (dấu rời) phải gộp lại, nếu không dấu sẽ lệch
        text = text.Normalize(NormalizationForm.FormC).ReplaceLineEndings(" ");
        using SKFont font = new(typeface, size);
        using SKPaint paint = new() { Color = color, IsAntialias = true };
        if (font.MeasureText(text) > maxWidth)
        {
            while (text.Length > 1 && font.MeasureText(text + "…") > maxWidth)
            {
                text = text[..^1];
            }

            text += "…";
        }

        _canvas.DrawText(text, x, _y, align, font, paint);
    }

    public void Fill(float x, float height, SKColor color)
    {
        using SKPaint paint = new() { Color = color };
        _canvas.DrawRect(x, _y, Right - x, height, paint);
    }

    public void Rule(float below)
    {
        using SKPaint paint = new() { Color = Line, StrokeWidth = 0.5f };
        _canvas.DrawLine(Margin, _y + below, Right, _y + below, paint);
    }

    /// <summary>Đoạn văn tự xuống dòng.</summary>
    public void Paragraph(string text, float size, SKTypeface typeface, SKTextAlign align = SKTextAlign.Left)
    {
        text = text.Normalize(NormalizationForm.FormC);
        using SKFont font = new(typeface, size);
        float x = align == SKTextAlign.Center ? Width / 2 : Margin;
        string line = string.Empty;
        foreach (string word in text.Split(' '))
        {
            string next = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && font.MeasureText(next) > Right - Margin)
            {
                Flush(line);
                next = word;
            }

            line = next;
        }

        Flush(line);

        void Flush(string value)
        {
            Need(size * 1.6f);
            Text(value, x, size, typeface, Ink, align, Right - Margin);
            Down(size * 1.6f);
        }
    }

    private static SKTypeface Load(string name)
    {
        using var stream = typeof(PdfPage).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Thiếu phông chữ {name}.");
        return SKTypeface.FromStream(stream);
    }
}
