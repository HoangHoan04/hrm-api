using HrmApi.Infrastructure.Services.Upload;
using SkiaSharp;

namespace HrmApi.Tests;

public sealed class ImageResizerTests
{
    private static byte[] Png(int width, int height)
    {
        using SKBitmap bitmap = new(width, height);
        bitmap.Erase(SKColors.Red);
        return bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    [Theory]
    [InlineData(2000, 1000, 500, 500, 500, 250)]
    [InlineData(100, 50, 500, 500, 100, 50)]
    public void Thu_nho_giu_ti_le_va_khong_phong_to(int w, int h, int maxW, int maxH, int expectedW, int expectedH)
    {
        using SKCodec codec = SKCodec.Create(new MemoryStream(ImageResizer.Convert(Png(w, h), maxW, maxH, 80, "webp")));
        Assert.Equal((expectedW, expectedH, SKEncodedImageFormat.Webp), (codec.Info.Width, codec.Info.Height, codec.EncodedFormat));
    }
}
