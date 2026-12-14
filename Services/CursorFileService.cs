
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NOVACursors.Services;

public static class CursorFileService
{
    // Wandelt die Größenstufe 1–15 in Pixel um.
    public static int GetPixelSize(int level)
    {
        level = Math.Clamp(level, 1, 15);
        return 32 + (level - 1) * 16;
    }

    public static void Create(
        string source,
        string target,
        int level,
        double hx,
        double hy)
    {
        // Tatsächliche Pixelgröße berechnen.
        int size = GetPixelSize(level);

        // Quellbild laden.
        var bitmap = new BitmapImage();

        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(Path.GetFullPath(source));
        bitmap.EndInit();
        bitmap.Freeze();

        // Bild proportional in die Cursorfläche einpassen.
        double scale = Math.Min(
            (double)size / bitmap.PixelWidth,
            (double)size / bitmap.PixelHeight);

        int width = Math.Max(
            1,
            (int)Math.Round(bitmap.PixelWidth * scale));

        int height = Math.Max(
            1,
            (int)Math.Round(bitmap.PixelHeight * scale));

        double left = (size - width) / 2d;
        double top = (size - height) / 2d;

        var visual = new DrawingVisual();

        RenderOptions.SetBitmapScalingMode(
            visual,
            BitmapScalingMode.HighQuality);

        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(
                bitmap,
                new Rect(left, top, width, height));
        }

        // Bild in 32-Bit-Bitmap umwandeln.
        var rendered = new RenderTargetBitmap(
            size,
            size,
            96,
            96,
            PixelFormats.Pbgra32);

        rendered.Render(visual);

        var converted = new FormatConvertedBitmap(
            rendered,
            PixelFormats.Bgra32,
            null,
            0);

        byte[] pixels = new byte[size * size * 4];

        converted.CopyPixels(
            pixels,
            size * 4,
            0);

        // Transparenzmaske erstellen.
        int maskStride = ((size + 31) / 32) * 4;
        byte[] mask = new byte[maskStride * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int alphaIndex = (y * size + x) * 4 + 3;

                if (pixels[alphaIndex] == 0)
                {
                    mask[(size - 1 - y) * maskStride + x / 8]
                        |= (byte)(128 >> (x % 8));
                }
            }
        }

        // CUR-Datei aufbauen.
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);

        // CUR-Dateikopf.
        writer.Write((ushort)0);
        writer.Write((ushort)2);
        writer.Write((ushort)1);

        // Hotspot bestimmen.
        int hotspotX = GetHotspot(hx, size);
        int hotspotY = GetHotspot(hy, size);

        // Bilddaten vorbereiten.
        using var imageStream = new MemoryStream();
        using var imageWriter = new BinaryWriter(imageStream);

        imageWriter.Write((uint)40);
        imageWriter.Write(size);
        imageWriter.Write(size * 2);
        imageWriter.Write((ushort)1);
        imageWriter.Write((ushort)32);
        imageWriter.Write((uint)0);
        imageWriter.Write((uint)pixels.Length);
        imageWriter.Write(0);
        imageWriter.Write(0);
        imageWriter.Write(0);
        imageWriter.Write(0);

        // Pixel von unten nach oben schreiben.
        for (int y = size - 1; y >= 0; y--)
        {
            imageWriter.Write(
                pixels,
                y * size * 4,
                size * 4);
        }

        imageWriter.Write(mask);

        byte[] imageData = imageStream.ToArray();

        // CUR-Verzeichniseintrag.
        writer.Write((byte)(size == 256 ? 0 : size));
        writer.Write((byte)(size == 256 ? 0 : size));
        writer.Write((byte)0);
        writer.Write((byte)0);

        // Hotspot-Koordinaten.
        writer.Write((ushort)hotspotX);
        writer.Write((ushort)hotspotY);

        writer.Write((uint)imageData.Length);
        writer.Write((uint)22);

        // Bilddaten anhängen.
        writer.Write(imageData);

        // Zielordner erstellen.
        string? directory = Path.GetDirectoryName(target);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // CUR-Datei speichern.
        File.WriteAllBytes(target, output.ToArray());
    }

    private static int GetHotspot(double value, int size)
    {
        int result;

        if (value >= 0 && value <= 1)
        {
            result = (int)Math.Round(value * (size - 1));
        }
        else
        {
            result = (int)Math.Round(value);
        }

        return Math.Clamp(result, 0, size - 1);
    }
}
