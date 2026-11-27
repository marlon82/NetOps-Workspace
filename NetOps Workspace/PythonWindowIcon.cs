using System.Windows;

namespace NetOps.Workspace
{
    internal static class PythonWindowIcon
    {
        internal static void Apply(Window window)
        {
            window.SetResourceReference(Window.IconProperty, "PythonScriptingWindowIcon");
        }
    }
}
