using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Principal;

namespace NetOps.Relay;

internal static class WindowsRelayInstaller
{
    public const string ServiceName = "NetOpsRelay";
    public const string ServiceDisplayName = "NetOps Relay";
    private const string FirewallRule = "NetOps Relay HTTPS";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\NetOpsRelay";
    private static string ProductVersion => typeof(WindowsRelayInstaller).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    private static string InstallDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NetOps Relay");
    private static string InstallExecutable => Path.Combine(InstallDirectory, "NetOps.Relay.Windows.exe");
    private static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetOps Relay");
    private static string ConfigDirectory => Path.Combine(DataDirectory, "Config");
    private static string ImageDirectory => Path.Combine(DataDirectory, "Images");
    internal static string UpdateDirectory => Path.Combine(DataDirectory, "Updates");
    internal static string InstalledExecutable => InstallExecutable;

    public static bool TryHandle(string[] args, out int exitCode)
    {
        exitCode = 0;
        var command = args.FirstOrDefault()?.ToLowerInvariant();
        if (command is "--service" or "--initialize" or "--console") return false;
        if (command is "--help" or "-h" or "/?") { PrintHelp(); return true; }
        if (command == "--uninstall-worker") { exitCode = UninstallWorker(args); return true; }
        if (command == "--remote-update-worker") { exitCode = RemoteUpdateWorker(args); return true; }
        if (command == "--uninstall") { exitCode = Uninstall(args); return true; }
        if (command == "--install" || args.Length == 0) { exitCode = Install(args); return true; }
        return false;
    }

    private static int Install(string[] args)
    {
        if (!IsAdministrator()) return RelaunchElevated(args.Length == 0 ? new[] { "--install" } : args);
        try
        {
            Console.Title = "NetOps Relay for Windows Setup";
            Console.WriteLine("NetOps Relay for Windows " + ProductVersion);
            Console.WriteLine("=================================");
            var update = File.Exists(Path.Combine(ConfigDirectory, "appsettings.json"));
            int apiPort;
            if (!update)
            {
                var targets = Option(args, "--targets") ?? PromptRequired("Allowed target CIDR networks (comma separated)");
                var clients = Option(args, "--client-networks") ?? Prompt("Allowed NetOps client CIDRs (optional)");
                var hostname = Option(args, "--hostname") ?? Prompt("Certificate DNS name or IP (Enter = detect automatically)");
                var portText = Option(args, "--api-port") ?? Prompt("Relay API port [7443]");
                if (string.IsNullOrWhiteSpace(portText)) portText = "7443";
                if (!int.TryParse(portText, out apiPort) || apiPort is < 1 or > 65535) throw new InvalidOperationException("The API port is invalid.");
                var passwordFile = Option(args, "--pfx-password-file");
                var password = string.IsNullOrWhiteSpace(passwordFile)
                    ? ReadSecret("New client-PFX password (at least 12 characters): ")
                    : ReadSecretFile(passwordFile);
                var repeat = string.IsNullOrWhiteSpace(passwordFile)
                    ? ReadSecret("Repeat client-PFX password: ")
                    : password;
                if (password != repeat) throw new InvalidOperationException("The PFX passwords do not match.");

                Directory.CreateDirectory(DataDirectory);
                var bootstrapArgs = new List<string> { "--config-dir", ConfigDirectory, "--image-dir", ImageDirectory, "--targets", targets, "--client-networks", clients, "--api-port", apiPort.ToString() };
                if (!string.IsNullOrWhiteSpace(hostname)) { bootstrapArgs.Add("--hostname"); bootstrapArgs.Add(hostname.Trim()); }
                if (RelayBootstrap.Initialize(bootstrapArgs.ToArray(), password) != 0) throw new InvalidOperationException("Certificate and Relay configuration creation failed.");
                password = repeat = null;
            }
            else
            {
                apiPort = ReadConfiguredPort();
                Console.WriteLine("Existing configuration and certificates detected. They will be preserved.");
            }

            Directory.CreateDirectory(InstallDirectory);
            Directory.CreateDirectory(ImageDirectory);
            Directory.CreateDirectory(UpdateDirectory);
            StopServiceIfPresent();
            var source = Environment.ProcessPath ?? throw new InvalidOperationException("The installer executable path is unavailable.");
            if (!Path.GetFullPath(source).Equals(Path.GetFullPath(InstallExecutable), StringComparison.OrdinalIgnoreCase))
                File.Copy(source, InstallExecutable, true);

            if (ServiceExists())
            {
                Run("sc.exe", true, "config", ServiceName, "binPath=", ServiceCommandLine(), "start=", "auto", "obj=", @"NT SERVICE\NetOpsRelay");
            }
            else
            {
                Run("sc.exe", true, "create", ServiceName, "binPath=", ServiceCommandLine(), "DisplayName=", ServiceDisplayName, "start=", "auto", "obj=", @"NT SERVICE\NetOpsRelay");
            }
            Run("sc.exe", true, "description", ServiceName, "Secure NetOps network operations relay using HTTPS, WebSocket and mutual TLS.");
            Run("sc.exe", true, "sidtype", ServiceName, "unrestricted");
            Run("sc.exe", true, "failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/15000/restart/30000");
            ApplyPermissions();
            ConfigureFirewall(apiPort);
            WriteUninstallRegistration();
            Run("sc.exe", true, "start", ServiceName);
            for (var i = 0; i < 60 && !ServiceIsRunning(); i++) Thread.Sleep(500);
            if (!ServiceIsRunning()) throw new InvalidOperationException("The Windows service did not remain in the Running state. Check the Windows Event Log.");

            Console.WriteLine();
            Console.WriteLine(update ? "NetOps Relay was updated successfully." : "NetOps Relay was installed successfully.");
            PrintConnectionInformation(apiPort);
            Console.WriteLine("Add this Relay manually in NetOps Workspace under Settings > Relays.");
            Console.WriteLine("Press Enter to close.");
            if (!HasOption(args, "--quiet")) Console.ReadLine();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("Installation failed: " + ex.Message);
            Console.Error.WriteLine("No passwords were written to the installation log.");
            if (!HasOption(args, "--quiet")) { Console.Error.WriteLine("Press Enter to close."); Console.ReadLine(); }
            return 1;
        }
    }

    private static int Uninstall(string[] args)
    {
        if (!IsAdministrator()) return RelaunchElevated(args);
        var deleteData = HasOption(args, "--delete-data");
        if (!HasOption(args, "--yes"))
        {
            Console.Write("Remove service, program, configuration, certificates and staged images? Type REMOVE: ");
            if (!string.Equals(Console.ReadLine(), "REMOVE", StringComparison.Ordinal)) return 1;
            deleteData = true;
        }
        var current = Path.GetFullPath(Environment.ProcessPath ?? "");
        if (current.Equals(Path.GetFullPath(InstallExecutable), StringComparison.OrdinalIgnoreCase))
        {
            var temporary = Path.Combine(Path.GetTempPath(), "NetOpsRelay-Uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(current, temporary, true);
            var psi = new ProcessStartInfo(temporary) { UseShellExecute = false };
            psi.ArgumentList.Add("--uninstall-worker"); psi.ArgumentList.Add("--parent-pid"); psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.ArgumentList.Add(deleteData ? "--delete-data" : "--keep-data");
            Process.Start(psi);
            return 0;
        }
        return RemoveInstallation(deleteData);
    }

    private static int UninstallWorker(string[] args)
    {
        var parentText = Option(args, "--parent-pid");
        if (int.TryParse(parentText, out var parentId)) { try { Process.GetProcessById(parentId).WaitForExit(15000); } catch { } }
        var result = RemoveInstallation(HasOption(args, "--delete-data"));
        try { File.Delete(Environment.ProcessPath ?? ""); } catch { }
        return result;
    }

    private static int RemoteUpdateWorker(string[] args)
    {
        try
        {
            var parentText = Option(args, "--parent-pid");
            var target = Path.GetFullPath(Option(args, "--target") ?? throw new InvalidOperationException("The update target is missing."));
            if (!target.Equals(Path.GetFullPath(InstallExecutable), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The update target is invalid.");
            if (int.TryParse(parentText, out var parentId))
                try { Process.GetProcessById(parentId).WaitForExit(30000); } catch { }
            var source = Path.GetFullPath(Environment.ProcessPath ?? throw new InvalidOperationException("The staged installer path is unavailable."));
            File.Copy(source, target, true);
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(UpdateDirectory, "last-update-error.txt"), DateTimeOffset.Now + " " + ex.Message); } catch { }
            return 1;
        }
    }

    private static int RemoveInstallation(bool deleteData)
    {
        try
        {
            StopServiceIfPresent();
            if (ServiceExists()) Run("sc.exe", true, "delete", ServiceName);
            Run("netsh.exe", false, "advfirewall", "firewall", "delete", "rule", "name=" + FirewallRule);
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
            if (Directory.Exists(InstallDirectory)) Directory.Delete(InstallDirectory, true);
            if (deleteData && Directory.Exists(DataDirectory)) Directory.Delete(DataDirectory, true);
            Console.WriteLine(deleteData ? "NetOps Relay and all managed data were removed." : "NetOps Relay was removed; configuration and certificates were retained.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("Uninstall failed: " + ex.Message); return 1; }
    }

    private static void ApplyPermissions()
    {
        var userSid = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Cannot determine the installing user SID.");
        Run("icacls.exe", true, InstallDirectory, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", @"NT SERVICE\NetOpsRelay:(OI)(CI)M");
        Run("icacls.exe", true, ConfigDirectory, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", "*" + userSid + ":(OI)(CI)F", @"NT SERVICE\NetOpsRelay:(OI)(CI)RX");
        Run("icacls.exe", true, ImageDirectory, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", @"NT SERVICE\NetOpsRelay:(OI)(CI)M");
        Run("icacls.exe", true, UpdateDirectory, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", @"NT SERVICE\NetOpsRelay:(OI)(CI)M");
    }

    private static void ConfigureFirewall(int port)
    {
        Run("netsh.exe", false, "advfirewall", "firewall", "delete", "rule", "name=" + FirewallRule);
        Run("netsh.exe", true, "advfirewall", "firewall", "add", "rule", "name=" + FirewallRule, "dir=in", "action=allow", "protocol=TCP", "localport=" + port, "program=" + InstallExecutable, "profile=domain,private");
    }

    private static void WriteUninstallRegistration()
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey, true) ?? throw new InvalidOperationException("Cannot create uninstall registration.");
        key.SetValue("DisplayName", "NetOps Relay for Windows");
        key.SetValue("DisplayVersion", ProductVersion);
        key.SetValue("Publisher", "NetOps Workspace");
        key.SetValue("InstallLocation", InstallDirectory);
        key.SetValue("DisplayIcon", InstallExecutable);
        key.SetValue("UninstallString", "\"" + InstallExecutable + "\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void PrintConnectionInformation(int apiPort)
    {
        var info = Path.Combine(ConfigDirectory, "connection-info.txt");
        var details = WindowsConnectionInformation.Merge(File.Exists(info) ? File.ReadAllText(info) : string.Empty, ServiceDisplayName, ServiceName, ConfigDirectory, apiPort);
        File.WriteAllText(info, details);
        Console.WriteLine(details.TrimEnd());
    }

    private static int ReadConfiguredPort()
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(ConfigDirectory, "appsettings.json")));
        return document.RootElement.GetProperty("Relay").GetProperty("ApiPort").GetInt32();
    }

    private static bool ServiceExists() => Run("sc.exe", false, "query", ServiceName) == 0;
    private static int ServiceState()
    {
        var output = RunCapture("sc.exe", "query", ServiceName);
        if (output.ExitCode != 0) return 0;
        var match = System.Text.RegularExpressions.Regex.Match(output.Output, @"STATE\s*:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success && int.TryParse(match.Groups[1].Value, out var state) ? state : 0;
    }
    private static bool ServiceIsRunning() => ServiceState() == 4;
    private static void StopServiceIfPresent()
    {
        if (!ServiceExists()) return;
        Run("sc.exe", false, "stop", ServiceName);
        for (var i = 0; i < 60; i++) { if (ServiceState() is 0 or 1) return; Thread.Sleep(500); }
        throw new InvalidOperationException("The existing NetOps Relay service did not stop within 30 seconds.");
    }
    private static string ServiceCommandLine() => "\"" + InstallExecutable + "\" --service --config-dir \"" + ConfigDirectory + "\"";

    private static int Run(string file, bool required, params string[] arguments)
    {
        var result = RunCapture(file, arguments);
        if (required && result.ExitCode != 0) throw new InvalidOperationException(file + " failed with exit code " + result.ExitCode + ". " + result.Output.Trim());
        return result.ExitCode;
    }
    private static (int ExitCode, string Output) RunCapture(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start " + file + ".");
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd(); process.WaitForExit();
        return (process.ExitCode, output);
    }

    private static int RelaunchElevated(string[] args)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException()) { UseShellExecute = true, Verb = "runas" };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start); process?.WaitForExit(); return process?.ExitCode ?? 1;
        }
        catch (Exception ex) { Console.Error.WriteLine("Administrator elevation was cancelled or failed: " + ex.Message); return 1; }
    }
    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
    private static string Option(string[] args, string name)
    {
        var index = Array.FindIndex(args, value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
    private static bool HasOption(string[] args, string name) => args.Any(value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));
    private static string Prompt(string label) { Console.Write(label + ": "); return Console.ReadLine()?.Trim() ?? ""; }
    private static string PromptRequired(string label) { var value = Prompt(label); return string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException(label + " is required.") : value; }
    private static string ReadSecret(string label)
    {
        Console.Write(label); var value = new List<char>();
        while (true)
        {
            var key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return new string(value.ToArray()); }
            if (key.Key == ConsoleKey.Backspace) { if (value.Count > 0) { value.RemoveAt(value.Count - 1); Console.Write("\b \b"); } continue; }
            if (!char.IsControl(key.KeyChar)) { value.Add(key.KeyChar); Console.Write('*'); }
        }
    }
    private static string ReadSecretFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new InvalidOperationException("The PFX password file path is invalid.");
        var fullPath = Path.GetFullPath(path);
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length is < 12 or > 4096 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("The PFX password file is invalid.");
            var value = File.ReadAllText(fullPath, System.Text.Encoding.UTF8);
            if (value.Length < 12 || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                throw new InvalidOperationException("The PFX password file is invalid.");
            return value;
        }
        finally
        {
            try { File.Delete(fullPath); } catch { }
        }
    }
    private static void PrintHelp()
    {
        Console.WriteLine("NetOps Relay for Windows " + ProductVersion);
        Console.WriteLine("  NetOps.Relay.Windows.exe                 Interactive installation or update");
        Console.WriteLine("  NetOps.Relay.Windows.exe --uninstall     Complete removal");
        Console.WriteLine("Optional install arguments: --targets CIDR[,CIDR] --client-networks CIDR[,CIDR] --hostname NAME --api-port PORT --pfx-password-file PATH --quiet");
    }
}
