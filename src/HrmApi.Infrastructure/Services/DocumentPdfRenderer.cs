using HrmApi.Application.Common.Interfaces;
using SkiaSharp;

namespace HrmApi.Infrastructure.Services;

public sealed class DocumentPdfRenderer : IDocumentPdfRenderer
{
    private const string SignMark = "[ký]";

    public byte[] Render(string title, string content)
    {
        using MemoryStream stream = new();
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = title, Creation = DateTime.UtcNow }))
        {
            PdfPage page = new(document);
            foreach (string raw in content.ReplaceLineEndings("\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0)
                {
                    page.Down(6);
                }
                else if (line.StartsWith("# ", StringComparison.Ordinal))
                {
                    page.Down(6);
                    page.Paragraph(line[2..], 14, PdfPage.Bold, SKTextAlign.Center);
                }
                else if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    page.Need(40);
                    page.Down(4);
                    page.Paragraph(line[3..], 10.5f, PdfPage.Bold);
                }
                else if (line.StartsWith("> ", StringComparison.Ordinal))
                {
                    page.Paragraph(line[2..], 10, PdfPage.Regular, SKTextAlign.Center);
                }
                else if (line.StartsWith(SignMark, StringComparison.Ordinal))
                {
                    Sign(page, line[SignMark.Length..]);
                }
                else
                {
                    page.Paragraph(line, 10, PdfPage.Regular);
                }
            }

            document.EndPage();
        }

        return stream.ToArray();
    }

    private static void Sign(PdfPage page, string text)
    {
        page.Need(130);
        page.Down(16);
        string[] sides = text.Split('|', 2, StringSplitOptions.TrimEntries);
        for (int i = 0; i < sides.Length; i++)
        {
            float x = sides.Length == 1 ? 430 : i == 0 ? 160 : 430;
            page.Text(sides[i], x, 10, PdfPage.Bold, PdfPage.Ink, SKTextAlign.Center);
        }

        page.Down(110);
    }
}
