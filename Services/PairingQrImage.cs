using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;

namespace LocalCompanion.Services;

/// <summary>接続情報 JSON を、暗い画面でも読める白地の QR 画像にする。</summary>
public static class PairingQrImage
{
    public static WriteableBitmap Create(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;
        var count = modules.Count;
        const int scale = 8;
        const int quiet = 4;
        var size = (count + quiet * 2) * scale;
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
            pixels[i + 1] = 255;
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        for (var y = 0; y < count; y++)
        {
            var row = modules[y];
            for (var x = 0; x < count; x++)
            {
                if (!row[x])
                    continue;

                var originX = (x + quiet) * scale;
                var originY = (y + quiet) * scale;
                for (var dy = 0; dy < scale; dy++)
                {
                    var pixelY = originY + dy;
                    for (var dx = 0; dx < scale; dx++)
                    {
                        var index = ((pixelY * size) + originX + dx) * 4;
                        pixels[index] = 0;
                        pixels[index + 1] = 0;
                        pixels[index + 2] = 0;
                        pixels[index + 3] = 255;
                    }
                }
            }
        }

        var bitmap = new WriteableBitmap(size, size);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels, 0, pixels.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }
}
