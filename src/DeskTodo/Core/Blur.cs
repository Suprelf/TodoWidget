using System;

namespace DeskTodo.Core
{
    /// <summary>Pixel maths for the glass: blur and brightness of a BGRA buffer.</summary>
    public static class Blur
    {
        /// <summary>Three box-blur passes, which is very close to a Gaussian blur. Edges are clamped.</summary>
        public static void Apply(byte[] buf, int w, int h, int stride, int radius)
        {
            if (radius < 1 || w < 2 || h < 2) return;
            var tmp = new byte[buf.Length];
            for (int pass = 0; pass < 3; pass++)
            {
                Horizontal(buf, tmp, w, h, stride, Math.Min(radius, w - 1));
                Vertical(tmp, buf, w, h, stride, Math.Min(radius, h - 1));
            }
        }

        private static void Horizontal(byte[] src, byte[] dst, int w, int h, int stride, int r)
        {
            int win = 2 * r + 1;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int i = -r; i <= r; i++) sum += src[row + Clamp(i, w) * 4 + c];
                    for (int x = 0; x < w; x++)
                    {
                        dst[row + x * 4 + c] = (byte)(sum / win);
                        sum += src[row + Clamp(x + r + 1, w) * 4 + c] - src[row + Clamp(x - r, w) * 4 + c];
                    }
                }
                for (int x = 0; x < w; x++) dst[row + x * 4 + 3] = 255;
            }
        }

        private static void Vertical(byte[] src, byte[] dst, int w, int h, int stride, int r)
        {
            int win = 2 * r + 1;
            for (int x = 0; x < w; x++)
            {
                int col = x * 4;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int i = -r; i <= r; i++) sum += src[Clamp(i, h) * stride + col + c];
                    for (int y = 0; y < h; y++)
                    {
                        dst[y * stride + col + c] = (byte)(sum / win);
                        sum += src[Clamp(y + r + 1, h) * stride + col + c] - src[Clamp(y - r, h) * stride + col + c];
                    }
                }
                for (int y = 0; y < h; y++) dst[y * stride + col + 3] = 255;
            }
        }

        private static int Clamp(int v, int size) => v < 0 ? 0 : (v >= size ? size - 1 : v);

        /// <summary>Average perceived brightness 0..1, nudged up when part of the area is very bright.</summary>
        public static double Brightness(byte[] buf, int w, int h, int stride)
        {
            if (w <= 0 || h <= 0) return 0;
            double sum = 0, sumSq = 0;
            long n = 0;
            for (int y = 0; y < h; y += 2)
            {
                int row = y * stride;
                for (int x = 0; x < w; x += 2)
                {
                    int i = row + x * 4;
                    double l = (0.114 * buf[i] + 0.587 * buf[i + 1] + 0.299 * buf[i + 2]) / 255.0;
                    sum += l; sumSq += l * l; n++;
                }
            }
            if (n == 0) return 0;
            double mean = sum / n;
            double dev = Math.Sqrt(Math.Max(0, sumSq / n - mean * mean));
            return Math.Min(1, mean + 0.5 * dev);
        }

        /// <summary>How much black to lay over the glass so white text stays readable.</summary>
        public static double DimFor(double brightness, double extra)
        {
            double dim = (brightness - 0.22) * 0.75;
            dim = Math.Max(0.06, Math.Min(0.5, dim));
            return Math.Max(0, Math.Min(0.85, dim + extra));
        }
    }
}
