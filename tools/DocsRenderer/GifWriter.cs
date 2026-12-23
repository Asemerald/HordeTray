using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DocsRenderer;

/// <summary>
/// WPF can encode a GIF frame but not a looping animation with delays.
/// This takes the frames WPF encodes and assembles them into one animated GIF.
/// </summary>
internal static class GifWriter
{
    public static void Write(string path, IReadOnlyList<(BitmapSource Image, int DelayMs)> frames)
    {
        using BinaryWriter output = new(File.Create(path));
        output.Write(Encoding.ASCII.GetBytes("GIF89a"));
        output.Write((ushort)frames[0].Image.PixelWidth);
        output.Write((ushort)frames[0].Image.PixelHeight);
        output.Write([0x70, 0, 0]);
        output.Write([0x21, 0xFF, 11, .. Encoding.ASCII.GetBytes("NETSCAPE2.0"), 3, 1, 0, 0, 0]); // loop forever

        foreach ((BitmapSource image, int delay) in frames)
        {
            output.Write([0x21, 0xF9, 4, 0x04]);
            output.Write((ushort)(delay / 10));
            output.Write([0, 0]);
            WriteFrame(output, Encode(image));
        }
        output.Write((byte)0x3B);
    }

    private static byte[] Encode(BitmapSource image)
    {
        GifBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(ToIndexed(image)));
        using MemoryStream stream = new();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Maps each pixel to the nearest palette color. WPF would dither, which triples the file size of a flat UI.</summary>
    private static BitmapSource ToIndexed(BitmapSource image)
    {
        BitmapPalette palette = new(image, 256);
        FormatConvertedBitmap source = new(image, PixelFormats.Bgr32, null, 0);
        int[] pixels = new int[image.PixelWidth * image.PixelHeight];
        source.CopyPixels(pixels, image.PixelWidth * 4, 0);

        Dictionary<int, byte> nearest = [];
        byte[] indexes = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            int pixel = pixels[i] & 0xFFFFFF;
            if (!nearest.TryGetValue(pixel, out byte index))
            {
                (int r, int g, int b) = (pixel >> 16, (pixel >> 8) & 255, pixel & 255);
                index = (byte)Enumerable.Range(0, palette.Colors.Count).MinBy(c =>
                {
                    Color color = palette.Colors[c];
                    return (color.R - r) * (color.R - r) + (color.G - g) * (color.G - g) + (color.B - b) * (color.B - b);
                });
                nearest[pixel] = index;
            }
            indexes[i] = index;
        }
        return BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Indexed8, palette, indexes, image.PixelWidth);
    }

    private static void WriteFrame(BinaryWriter output, byte[] gif)
    {
        int at = 13;
        byte[] palette = ReadPalette(gif, gif[10], ref at);
        while (gif[at] == 0x21)
        {
            at += 2;
            SkipBlocks(gif, ref at);
        }
        if (gif[at] != 0x2C)
        {
            throw new InvalidDataException("Unexpected GIF structure.");
        }
        byte[] descriptor = gif[at..(at + 10)];
        at += 10;
        if ((descriptor[9] & 0x80) != 0)
        {
            palette = ReadPalette(gif, descriptor[9], ref at);
        }
        int start = at++;
        SkipBlocks(gif, ref at);

        int sizeBits = (int)Math.Log2(palette.Length / 3) - 1;
        descriptor[9] = (byte)(0x80 | (descriptor[9] & 0x40) | sizeBits);
        output.Write(descriptor);
        output.Write(palette);
        output.Write(gif[start..at]);
    }

    private static byte[] ReadPalette(byte[] gif, byte flags, ref int at)
    {
        if ((flags & 0x80) == 0)
        {
            return [];
        }
        int length = 3 * (2 << (flags & 7));
        byte[] palette = gif[at..(at + length)];
        at += length;
        return palette;
    }

    private static void SkipBlocks(byte[] gif, ref int at)
    {
        while (gif[at] != 0)
        {
            at += gif[at] + 1;
        }
        at++;
    }
}
