using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ACLISessionManager.Wpf.Services
{
    public static class AccentWindowIconService
    {
        static BitmapSource source, blueIcon, purpleIcon;

        public static void Apply(Window window)
        {
            if (window == null) return;
            try
            {
                var purple = string.Equals(AppSettings.Load().AccentColor, "Purple", StringComparison.OrdinalIgnoreCase);
                window.Icon = purple ? purpleIcon ??= Create(Color.FromRgb(126, 55, 201)) : blueIcon ??= Create(Color.FromRgb(23, 105, 224));
            }
            catch
            {
                // An optional visual enhancement must never prevent application startup.
                // WPF continues to use the icon embedded in the executable.
            }
        }

        static BitmapSource Create(Color accent)
        {
            source ??= LoadSource();
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var stride = converted.PixelWidth * 4;
            var pixels = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(pixels, stride, 0);
            var targetMax = Math.Max(accent.R, Math.Max(accent.G, accent.B));
            var tr = accent.R / (double)targetMax;
            var tg = accent.G / (double)targetMax;
            var tb = accent.B / (double)targetMax;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] == 0) continue;
                var b = pixels[i] / 255d; var g = pixels[i + 1] / 255d; var r = pixels[i + 2] / 255d;
                var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b));
                var saturation = max <= .001 ? 0 : (max - min) / max;
                if (saturation < .34 || max < .25) continue;
                pixels[i + 2] = Channel(max * (1 - saturation + saturation * tr));
                pixels[i + 1] = Channel(max * (1 - saturation + saturation * tg));
                pixels[i] = Channel(max * (1 - saturation + saturation * tb));
            }
            var result = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight, converted.DpiX, converted.DpiY, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }

        static byte Channel(double value) => (byte)Math.Clamp((int)Math.Round(value * 255), 0, 255);

        static BitmapSource LoadSource()
        {
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri("pack://application:,,,/Resources/netops-workspace.png", UriKind.Absolute);
            image.EndInit(); image.Freeze(); return image;
        }
    }
}
