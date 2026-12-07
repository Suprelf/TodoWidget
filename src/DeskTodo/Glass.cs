using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskTodo.Core;
using Microsoft.Win32;

namespace DeskTodo
{
    /// <summary>
    /// Builds the glass background. A transparent window cannot blur what is behind it reliably, so we
    /// take the current Windows wallpaper, cut out the part that lies behind the widget, and blur that.
    /// </summary>
    internal static class Glass
    {
        public sealed class Result
        {
            public BitmapSource Image = null!;
            public double Brightness;
        }

        private static string WallpaperPath()
        {
            try
            {
                var sb = new StringBuilder(520);
                if (Native.SystemParametersInfo(Native.SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                {
                    var p = sb.ToString();
                    if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) return p;
                }
            }
            catch { }

            // Windows keeps a copy of the current wallpaper here (also for slideshows).
            var cached = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Themes\TranscodedWallpaper");
            return File.Exists(cached) ? cached : "";
        }

        private static (int style, bool tile) WallpaperStyle()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
                int style = int.TryParse(key?.GetValue("WallpaperStyle") as string, out var s) ? s : 10;
                bool tile = (key?.GetValue("TileWallpaper") as string) == "1";
                return (style, tile);
            }
            catch
            {
                return (10, false);
            }
        }

        /// <summary>Changes whenever the wallpaper (file, fit mode or colour) changes.</summary>
        public static string Signature()
        {
            try
            {
                var path = WallpaperPath();
                var (style, tile) = WallpaperStyle();
                string stamp = "";
                if (path.Length > 0)
                {
                    var fi = new FileInfo(path);
                    stamp = fi.LastWriteTimeUtc.Ticks + ":" + fi.Length;
                }
                return path + "|" + stamp + "|" + style + "|" + tile + "|" + SystemColors.DesktopColor;
            }
            catch
            {
                return "";
            }
        }

        private static BitmapSource? LoadImage(string path)
        {
            if (path.Length == 0) return null;
            try
            {
                var ms = new MemoryStream(File.ReadAllBytes(path));
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch
            {
                return null;   // unknown format or file busy
            }
        }

        /// <summary>
        /// Renders the piece of the desktop background behind the given screen rectangle (in pixels),
        /// blurred. Returns null only if rendering fails altogether.
        /// </summary>
        public static Result? Build(int x, int y, int w, int h, int screenW, int screenH, int blurPx, double dpi)
        {
            if (w <= 0 || h <= 0 || screenW <= 0 || screenH <= 0) return null;
            try
            {
                var img = LoadImage(WallpaperPath());
                var (style, tile) = WallpaperStyle();

                var visual = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                using (var dc = visual.RenderOpen())
                {
                    var back = new SolidColorBrush(SystemColors.DesktopColor);
                    back.Freeze();
                    dc.DrawRectangle(back, null, new Rect(0, 0, w, h));

                    if (img != null && img.PixelWidth > 0 && img.PixelHeight > 0)
                    {
                        dc.PushTransform(new TranslateTransform(-x, -y));
                        double iw = img.PixelWidth, ih = img.PixelHeight;

                        if (style == 0 && tile)
                        {
                            for (double ty = 0; ty < screenH; ty += ih)
                                for (double tx = 0; tx < screenW; tx += iw)
                                    if (tx < x + w && tx + iw > x && ty < y + h && ty + ih > y)
                                        dc.DrawImage(img, new Rect(tx, ty, iw, ih));
                        }
                        else
                        {
                            double scale;
                            switch (style)
                            {
                                case 0: scale = 1; break;                                               // centre
                                case 6: scale = Math.Min(screenW / iw, screenH / ih); break;           // fit
                                case 2: scale = double.NaN; break;                                      // stretch
                                default: scale = Math.Max(screenW / iw, screenH / ih); break;          // fill (10), span (22)
                            }
                            Rect dest = double.IsNaN(scale)
                                ? new Rect(0, 0, screenW, screenH)
                                : new Rect((screenW - iw * scale) / 2, (screenH - ih * scale) / 2, iw * scale, ih * scale);
                            dc.DrawImage(img, dest);
                        }
                        dc.Pop();
                    }
                }

                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);

                int stride = w * 4;
                var buf = new byte[stride * h];
                rtb.CopyPixels(buf, stride, 0);

                Blur.Apply(buf, w, h, stride, blurPx);
                double brightness = Blur.Brightness(buf, w, h, stride);

                var result = BitmapSource.Create(w, h, dpi, dpi, PixelFormats.Bgr32, null, buf, stride);
                result.Freeze();
                return new Result { Image = result, Brightness = brightness };
            }
            catch
            {
                return null;
            }
        }
    }
}
