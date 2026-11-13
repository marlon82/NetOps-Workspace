using System;
using System.Windows;

namespace SnmpMibBrowser;

/// <summary>
/// Allows the integrated host to prepare MIB Browser windows before their first
/// visible frame without introducing a dependency from the browser to NetOps.
/// </summary>
public static class WindowHostIntegration
{
    public static Action<Window>? PrepareWindow { get; set; }

    internal static void Prepare(Window window) => PrepareWindow?.Invoke(window);
}
