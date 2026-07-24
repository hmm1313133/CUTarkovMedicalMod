using System;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: PixelateTool <input.webp> <output.png> [intermediateWidth=16]");
            return;
        }

        string input = args[0];
        string output = args[1];
        int midWidth = args.Length >= 3 ? int.Parse(args[2]) : 16;
        int maxWidth = args.Length >= 4 ? int.Parse(args[3]) : 16;

        using (var image = Image.Load<Rgba32>(input))
        {
            Console.WriteLine($"Source size: {image.Width}x{image.Height}");

            // 1. Find non-transparent bounding box
            int minX = image.Width, minY = image.Height, maxX = 0, maxY = 0;
            image.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        if (row[x].A > 5)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
            });

            int cropW = maxX - minX + 1;
            int cropH = maxY - minY + 1;
            Console.WriteLine($"Crop area: ({minX},{minY}) {cropW}x{cropH}");

            if (cropW <= 0 || cropH <= 0)
            {
                Console.WriteLine("No non-transparent pixels found!");
                return;
            }

            // 2. Crop
            image.Mutate(ctx => ctx.Crop(new Rectangle(minX, minY, cropW, cropH)));

            // 3. Downscale to intermediate size (bilinear)
            int midH = Math.Max(1, (int)Math.Round((double)cropH / cropW * midWidth));
            Console.WriteLine($"Intermediate size: {midWidth}x{midH}");
            image.Mutate(ctx => ctx.Resize(midWidth, midH, KnownResamplers.Triangle));

            // 4. Upscale to final size keeping aspect ratio (nearest neighbor = pixelated)
            int finalW = maxWidth;
            int finalH = Math.Max(1, (int)Math.Round((double)cropH / cropW * maxWidth));
            image.Mutate(ctx => ctx.Resize(finalW, finalH, KnownResamplers.NearestNeighbor));

            // 5. Save as PNG
            image.Save(output);
            Console.WriteLine($"Saved: {output} ({finalW}x{finalH})");
        }
    }
}
