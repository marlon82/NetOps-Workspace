using System;
using System.Collections.Generic;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    internal static class DisplayResolutionService
    {
        private static readonly (int Width, int Height)[] Common =
        {
            (1024, 768), (1280, 720), (1280, 800), (1366, 768), (1440, 900),
            (1600, 900), (1680, 1050), (1920, 1080), (1920, 1200), (2560, 1080),
            (2560, 1440), (2560, 1600), (3440, 1440), (3840, 1600), (3840, 2160),
            (5120, 1440), (5120, 2160), (5120, 2880), (7680, 2160), (7680, 4320),
        };

        internal static IReadOnlyList<string> SupportedWindowSizes(IEnumerable<(int Width, int Height)> screens)
        {
            var displays = screens.Where(size => size.Width >= 640 && size.Height >= 480).Distinct().ToArray();
            if (displays.Length == 0) displays = new[] { (1024, 768) };
            return Common.Concat(displays)
                .Where(size => displays.Any(display => size.Width <= display.Width && size.Height <= display.Height))
                .Distinct()
                .OrderBy(size => (long)size.Width * size.Height)
                .ThenBy(size => size.Width)
                .Select(size => size.Width + "x" + size.Height)
                .ToArray();
        }
    }
}
