using System;
using System.IO;

namespace ACLISessionManager.Wpf.Services
{
    internal static class TopologyFileDialogDefaults
    {
        public static string SaveDirectory(string defaultTopologyPath)
        {
            if (string.IsNullOrWhiteSpace(defaultTopologyPath)) return null;
            try
            {
                var fullPath = Path.GetFullPath(defaultTopologyPath.Trim());
                if (Directory.Exists(fullPath)) return fullPath;
                var directory = Path.GetDirectoryName(fullPath);
                return !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory)
                    ? directory
                    : null;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                return null;
            }
        }
    }
}
