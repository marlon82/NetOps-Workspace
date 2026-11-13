internal sealed class WindowCloser(NetOps.Workspace.RelaySetupWindow window) : IDisposable
{
    public NetOps.Workspace.RelaySetupWindow Window { get; } = window;
    public void Dispose() => Window.Close();
}
