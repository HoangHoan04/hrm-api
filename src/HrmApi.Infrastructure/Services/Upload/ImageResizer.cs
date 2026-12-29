using SkiaSharp;

namespace HrmApi.Infrastructure.Services.Upload;

/// <summary>Thu nhỏ và đổi định dạng ảnh tải lên. Không phóng to ảnh nhỏ; xoay ảnh theo hướng chụp ghi trong EXIF.</summary>
public static class ImageResizer
{
    private const long MaxPixels = 100_000_000;
    private const int DefaultQuality = 85;

    public static byte[] Convert(byte[] buffer, int maxWidth, int maxHeight, int quality, string format)
    {
        SKEncodedImageFormat target = format switch
        {
            "webp" => SKEncodedImageFormat.Webp,
            "png" => SKEncodedImageFormat.Png,
            _ => SKEncodedImageFormat.Jpeg,
        };
        return Render(buffer, maxWidth, maxHeight, quality, target);
    }

    /// <summary>Thu nhỏ theo chiều ngang, giữ định dạng gốc. Định dạng không ghi lại được (ví dụ GIF động) thì giữ nguyên tệp.</summary>
    public static byte[] ShrinkToWidth(byte[] buffer, int maxWidth)
    {
        using SKCodec codec = Open(buffer);
        return codec.EncodedFormat is SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp
            ? Render(buffer, maxWidth, int.MaxValue, DefaultQuality, codec.EncodedFormat)
            : buffer;
    }

    private static SKCodec Open(byte[] buffer)
    {
        SKCodec codec = SKCodec.Create(new MemoryStream(buffer)) ?? throw new BusinessException("Tệp ảnh không đọc được.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            codec.Dispose();
            throw new BusinessException("Ảnh có kích thước quá lớn.");
        }

        return codec;
    }

    private static byte[] Render(byte[] buffer, int maxWidth, int maxHeight, int quality, SKEncodedImageFormat format)
    {
        using SKCodec codec = Open(buffer);
        using SKBitmap source = SKBitmap.Decode(codec) ?? throw new BusinessException("Tệp ảnh không đọc được.");
        SKEncodedOrigin origin = codec.EncodedOrigin;
        bool swapped = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int width = swapped ? source.Height : source.Width;
        int height = swapped ? source.Width : source.Height;
        double scale = Math.Min(1d, Math.Min((double)maxWidth / width, (double)maxHeight / height));

        SKImageInfo info = new(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        using SKSurface surface = SKSurface.Create(info);
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(format == SKEncodedImageFormat.Jpeg ? SKColors.White : SKColors.Transparent);
        canvas.Scale((float)scale);
        canvas.Concat(Orientation(origin, width, height));
        using SKImage image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKCubicResampler.Mitchell));
        using SKImage result = surface.Snapshot();
        using SKData data = result.Encode(format, quality);
        return data.ToArray();
    }

    private static SKMatrix Orientation(SKEncodedOrigin origin, float w, float h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, w, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, w, -1, 0, h, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, h, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
