internal sealed class WindowCloser(ACLISessionManager.Wpf.RelaySetupWindow window) : IDisposable
{
    public ACLISessionManager.Wpf.RelaySetupWindow Window { get; } = window;
    public void Dispose() => Window.Close();
}
