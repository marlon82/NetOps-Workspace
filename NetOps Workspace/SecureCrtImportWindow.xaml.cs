using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class SecureCrtImportWindow : Window
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes(
            "ACLI Session Manager password storage v1"
        );

        public SecureCrtImportWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
        }

        void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                InitialDirectory = Source.Text,
                Title = LocalizationService.Text("Select the SecureCRT sessions folder"),
            };
            if (dialog.ShowDialog(this) == true)
                Source.Text = dialog.FolderName;
        }

        void Import_Click(object sender, RoutedEventArgs e)
        {
            if (!Directory.Exists(Source.Text))
                return;

            var count = 0;
            var targetRoot = NetOpsDataPath.Combine("Sessions", Safe(Root.Text));

            foreach (var file in Directory.EnumerateFiles(Source.Text, "*.ini", SearchOption.AllDirectories))
            {
                // SecureCRT uses this file only for folder metadata.
                if (string.Equals(Path.GetFileName(file), "__FolderData__.ini", StringComparison.OrdinalIgnoreCase))
                    continue;

                var values = File.ReadAllLines(file);
                var host = Value(values, "S:\"Hostname\"");
                var protocol = Value(values, "S:\"Protocol Name\"");
                var user = Value(values, "S:\"Username\"");
                var password = Value(values, "S:\"Password V2\"");

                if (
                    SupportedOnly.IsChecked == true
                    && !new[] { "SSH", "SSH2", "Telnet", "RDP" }.Contains(
                        protocol,
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                    continue;

                var protocolId = protocol.StartsWith("SSH", StringComparison.OrdinalIgnoreCase)
                    ? 1
                    : string.Equals(protocol, "RDP", StringComparison.OrdinalIgnoreCase) ? 3 : 0;
                var port = SessionPort(values, protocol);
                var relativeFolder = Path.GetDirectoryName(Path.GetRelativePath(Source.Text, file)) ?? "";
                var folder = Path.Combine(targetRoot, relativeFolder);
                Directory.CreateDirectory(folder);
                var output = Path.Combine(folder, Safe(Path.GetFileNameWithoutExtension(file)) + ".ini");
                var encryptedPassword = "DPAPI1:" + Convert.ToBase64String(
                    ProtectedData.Protect(
                        Encoding.UTF8.GetBytes(password ?? ""),
                        Entropy,
                        DataProtectionScope.CurrentUser
                    )
                );
                File.WriteAllLines(
                    output,
                    new[]
                    {
                        "name=" + Path.GetFileNameWithoutExtension(file),
                        "host=" + host,
                        "port=" + port,
                        "prot=" + protocolId,
                        "profile=0",
                        "username=" + user,
                        "password=" + encryptedPassword,
                        "interactive=True",
                        "sockets=",
                    },
                    Encoding.Default
                );
                count++;
            }

            Status.Text = LocalizationService.Format("SessionsImported", count);
        }

        static int SessionPort(string[] lines, string protocol)
        {
            var defaultPort = protocol.StartsWith("SSH", StringComparison.OrdinalIgnoreCase)
                ? 22
                : string.Equals(protocol, "RDP", StringComparison.OrdinalIgnoreCase) ? 3389 : 23;
            var keys = protocol.StartsWith("SSH", StringComparison.OrdinalIgnoreCase)
                ? new[] { "D:\"[SSH2] Port\"", "D:\"Port\"" }
                : new[] { "D:\"Port\"" };

            foreach (var key in keys)
            {
                var raw = Value(lines, key);
                if (
                    int.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port)
                    && port > 0
                    && port <= 65535
                )
                    return port;
            }
            return defaultPort;
        }

        static string Value(string[] lines, string key)
        {
            var prefix = key + "=";
            var line = lines.FirstOrDefault(value =>
                value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            );
            return line == null ? "" : line.Substring(prefix.Length).Trim();
        }

        static string Safe(string value)
        {
            value ??= "";
            foreach (var character in Path.GetInvalidFileNameChars())
                value = value.Replace(character, '_');
            return value;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
