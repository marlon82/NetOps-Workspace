using System;
using System.Diagnostics;
using System.IO;

namespace ACLISessionManager.Wpf.Services
{
    public static class LegacyDialogLauncher
    {
        private static string ExtractEmbeddedRuntime()
        {
            var assembly = typeof(LegacyDialogLauncher).Assembly;
            var version = assembly.GetName().Version?.ToString() ?? "3.0.0.0";
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ACLI Session Manager", "Compatibility", version);
            Directory.CreateDirectory(folder);
            Extract(assembly, "ACLISessionManager.Compatibility.Runtime.exe", Path.Combine(folder, "ACLI Session Manager.exe"));
            Extract(assembly, "ACLISessionManager.Compatibility.Runtime.exe.config", Path.Combine(folder, "ACLI Session Manager.exe.config"));
            Extract(assembly, "ACLISessionManager.Compatibility.WebView2Loader.dll", Path.Combine(folder, "WebView2Loader.dll"));
            return Path.Combine(folder, "ACLI Session Manager.exe");
        }
        private static void Extract(System.Reflection.Assembly assembly, string resourceName, string target)
        {
            using (var resource = assembly.GetManifestResourceStream(resourceName))
            {
                if (resource == null) throw new FileNotFoundException("Embedded compatibility resource is missing: " + resourceName);
                if (File.Exists(target) && new FileInfo(target).Length == resource.Length) return;
                var temporary = target + ".new";
                using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None)) resource.CopyTo(output);
                if (File.Exists(target)) File.Delete(target);
                File.Move(temporary, target);
            }
        }
        private static string FindRuntime()
        {
            var applicationDirectory = AppContext.BaseDirectory;
            var candidates = new System.Collections.Generic.List<string>
            {
                ExtractEmbeddedRuntime(),
                Path.Combine(applicationDirectory, "ACLI Session Manager.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Visual Studio 2022", "ACLI Session Manager 3.00", "ACLI Session Manager", "bin", "Release", "ACLI Session Manager.exe")
            };
            var directory = new DirectoryInfo(applicationDirectory);
            for (var level = 0; directory != null && level < 7; level++, directory = directory.Parent)
            {
                candidates.Add(Path.Combine(directory.FullName, "ACLI Session Manager", "bin", "Release", "ACLI Session Manager.exe"));
                candidates.Add(Path.Combine(directory.FullName, "ACLI Session Manager", "bin", "Debug", "ACLI Session Manager.exe"));
            }
            foreach (var candidate in candidates) if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            throw new FileNotFoundException("The ACLI compatibility runtime was not found. Expected ACLI Session Manager.exe beside the WPF application or in the legacy bin\\Release folder.");
        }
        public static Process Open(string dialog)
        {
            var exe = FindRuntime();
            return ApplicationLifetimeService.Register(Process.Start(new ProcessStartInfo(exe, "--dialog=" + dialog) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }), isActiveSession: false);
        }
        public static Process RunXiq(string ip)
        {
            var exe = FindRuntime();
            var value = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(ip));
            return ApplicationLifetimeService.Register(Process.Start(new ProcessStartInfo(exe, "--xiq-run=" + value) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }), isActiveSession: false);
        }
    }
}
