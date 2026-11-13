using System;
using System.Reflection;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var assembly = typeof(ACLISessionManager.Wpf.MainWindow).Assembly;
        var type = assembly.GetType("ACLISessionManager.Wpf.RdpActiveXHost", true)!;
        using var control = (System.Windows.Forms.Control)Activator.CreateInstance(type, true)!;
        type.GetMethod("EnsureCreated", BindingFlags.Instance | BindingFlags.Public)!.Invoke(control, null);
        var client = type.GetProperty("Client", BindingFlags.Instance | BindingFlags.Public)!.GetValue(control);
        if (client == null) throw new InvalidOperationException("The Windows RDP ActiveX object was not created.");
        dynamic rdp = client;
        rdp.Server = "127.0.0.1";
        rdp.UserName = "smoke-test";
        rdp.ColorDepth = 32;
        rdp.AdvancedSettings2.RDPPort = 3389;
        if (!string.Equals((string)rdp.Server, "127.0.0.1", StringComparison.Ordinal)) throw new InvalidOperationException("RDP properties could not be configured.");
        Console.WriteLine("RDP ActiveX creation test: OK (" + client.GetType().FullName + ")");
    }
}
