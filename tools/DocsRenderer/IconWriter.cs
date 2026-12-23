using HordeTray.Ui;

namespace DocsRenderer;

/// <summary>Writes a multi-size .ico made of PNG images.</summary>
internal static class IconWriter
{
    public static void Write(string path, TrayLook look, int[] sizes)
    {
        byte[][] images = [.. sizes.Select(size =>
        {
            using System.Drawing.Bitmap bitmap = TrayIconRenderer.Draw(look, size);
            using MemoryStream stream = new();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        })];

        using BinaryWriter output = new(File.Create(path));
        output.Write([0, 0, 1, 0]);
        output.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            byte side = (byte)(sizes[i] % 256);
            output.Write([side, side, 0, 0, 1, 0, 32, 0]);
            output.Write(images[i].Length);
            output.Write(offset);
            offset += images[i].Length;
        }
        foreach (byte[] image in images)
        {
            output.Write(image);
        }
    }
}
