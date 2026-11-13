using System.Runtime.InteropServices;

namespace NetOps.Relay;

internal static class RelaySystemInformation
{
    public static string Description { get; } = ReadOperatingSystem();

    private static string ReadOperatingSystem()
    {
        if (System.OperatingSystem.IsLinux())
        {
            try
            {
                const string osRelease = "/etc/os-release";
                if (File.Exists(osRelease))
                {
                    var prettyName = File.ReadLines(osRelease)
                        .FirstOrDefault(line => line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal));
                    if (!string.IsNullOrWhiteSpace(prettyName))
                        return Unquote(prettyName.Substring("PRETTY_NAME=".Length));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        if (System.OperatingSystem.IsWindows())
        {
            try
            {
                var productName = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName", null)?.ToString();
                var displayVersion = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", null)?.ToString();
                var build = Environment.OSVersion.Version.Build;
                if (build >= 22000 && productName?.Contains("Windows 10", StringComparison.OrdinalIgnoreCase) == true)
                    productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(productName))
                    return productName + (string.IsNullOrWhiteSpace(displayVersion) ? "" : " " + displayVersion) + " (Build " + build + ")";
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        }

        return RuntimeInformation.OSDescription.Trim();
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            value = value.Substring(1, value.Length - 2);
        return value.Replace("\\\"", "\"").Replace("\\\\", "\\");
    }
}
