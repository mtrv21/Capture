using System.Runtime.InteropServices.WindowsRuntime;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ScrollCapture.Platform.Windows;

public sealed class WinRtImageCodec : IImageCodec
{
    public byte[] EncodePng(RawImage image)
    {
        return Encode(image, BitmapEncoder.PngEncoderId, null);
    }

    public byte[] EncodeJpeg(RawImage image, double quality = 0.92)
    {
        var props = new BitmapPropertySet
        {
            { "ImageQuality", new BitmapTypedValue(Math.Clamp(quality, 0.1, 1.0), global::Windows.Foundation.PropertyType.Single) }
        };
        return Encode(image, BitmapEncoder.JpegEncoderId, props);
    }

    private static byte[] Encode(RawImage image, Guid encoderId, BitmapPropertySet? properties)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = properties is null
            ? BitmapEncoder.CreateAsync(encoderId, stream).AsTask().GetAwaiter().GetResult()
            : BitmapEncoder.CreateAsync(encoderId, stream, properties).AsTask().GetAwaiter().GetResult();

        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Straight,
            (uint)image.Width,
            (uint)image.Height,
            96.0,
            96.0,
            image.Pixels);

        encoder.FlushAsync().AsTask().GetAwaiter().GetResult();

        var size = (int)stream.Size;
        var buffer = new byte[size];
        stream.Seek(0);
        stream.ReadAsync(buffer.AsBuffer(), (uint)size, InputStreamOptions.None).AsTask().GetAwaiter().GetResult();
        return buffer;
    }
}
