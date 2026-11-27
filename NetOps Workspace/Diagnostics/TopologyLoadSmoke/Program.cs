using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using NetOps.Workspace;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("Topology path required.");
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new TopologyDiscoveryWindow();
        window.Show();
        window.Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(500);
            var load = typeof(TopologyDiscoveryWindow).GetMethod(
                "LoadTopologyFromFileAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("LoadTopologyFromFileAsync");
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var task = (Task)load.Invoke(window, new object[] { args[0], true })!;
                await task.WaitAsync(TimeSpan.FromMinutes(3));
                stopwatch.Stop();
                var process = Process.GetCurrentProcess();
                Console.WriteLine($"PASS elapsed={stopwatch.Elapsed.TotalSeconds:F2}s workingSet={process.WorkingSet64 / 1024 / 1024}MB private={process.PrivateMemorySize64 / 1024 / 1024}MB");
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("FAIL " + (exception.InnerException ?? exception));
                Environment.ExitCode = 1;
            }
            finally
            {
                window.Close();
                app.Shutdown(Environment.ExitCode);
            }
        }, DispatcherPriority.ApplicationIdle);
        app.Run();
    }
}
