using NetOps.Workspace.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace NetOps.Workspace.Services
{
    internal static class TerminalCommandBarPolicy
    {
        internal static TerminalCommandBar Match(IEnumerable<TerminalCommandBar> bars, string deviceDescription, string sessionTitle)
        {
            var value = ((deviceDescription ?? "") + " " + (sessionTitle ?? "")).Trim();
            if (value.Length == 0) return null;
            return bars?.FirstOrDefault(bar => Patterns(bar.DevicePatterns).Any(pattern => value.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        internal static IEnumerable<string> Patterns(string value) => (value ?? "")
            .Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(pattern => pattern.Trim()).Where(pattern => pattern.Length > 0);
    }
}
