using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace LegendaTV
{
    // Writes LegendaTV.ico from Logo.Draw (src\Logo.cs). build.cmd runs it before compiling the app.
    static class MakeIcon
    {
        static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };

        static int Main(string[] args)
        {
            if (args.Length != 1)
            {
                Console.Error.WriteLine("uso: MakeIcon <arquivo.ico>");
                return 2;
            }
            var images = new List<byte[]>();
            foreach (int size in Sizes) images.Add(Encode(size));

            using (var file = new FileStream(args[0], FileMode.Create, FileAccess.Write))
            using (var writer = new BinaryWriter(file))
            {
                writer.Write((short)0); // reserved
                writer.Write((short)1); // icon
                writer.Write((short)Sizes.Length);
                int offset = 6 + 16 * Sizes.Length;
                for (int i = 0; i < Sizes.Length; i++)
                {
                    byte side = (byte)(Sizes[i] >= 256 ? 0 : Sizes[i]); // 0 means 256
                    writer.Write(side);
                    writer.Write(side);
                    writer.Write((byte)0); // palette size
                    writer.Write((byte)0); // reserved
                    writer.Write((short)1); // planes
                    writer.Write((short)32); // bits per pixel
                    writer.Write(images[i].Length);
                    writer.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] image in images) writer.Write(image);
            }
            return 0;
        }

        static Bitmap Render(int size)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                Shapes.Smooth(g);
                Logo.Draw(g, new RectangleF(0, 0, size, size));
            }
            return bitmap;
        }

        // 256 px as PNG; smaller sizes as a 32-bit bottom-up DIB followed by the 1-bit AND mask,
        // which marks fully transparent pixels for programs that ignore the alpha channel.
        static byte[] Encode(int size)
        {
            using (Bitmap bitmap = Render(size))
            using (var stream = new MemoryStream())
            {
                if (size >= 256)
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    return stream.ToArray();
                }
                int maskStride = (size + 31) / 32 * 4;
                var mask = new byte[maskStride * size];
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(40); // BITMAPINFOHEADER size
                    writer.Write(size);
                    writer.Write(size * 2); // color and mask
                    writer.Write((short)1);
                    writer.Write((short)32);
                    writer.Write(0); // BI_RGB
                    writer.Write(size * size * 4 + mask.Length);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(0);
                    for (int row = size - 1; row >= 0; row--)
                    {
                        int maskRow = (size - 1 - row) * maskStride;
                        for (int column = 0; column < size; column++)
                        {
                            Color pixel = bitmap.GetPixel(column, row);
                            writer.Write(pixel.B);
                            writer.Write(pixel.G);
                            writer.Write(pixel.R);
                            writer.Write(pixel.A);
                            if (pixel.A == 0) mask[maskRow + column / 8] |= (byte)(0x80 >> (column % 8));
                        }
                    }
                    writer.Write(mask);
                    writer.Flush();
                    return stream.ToArray();
                }
            }
        }
    }
}
