using System;
using System.Collections.Generic;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    internal static class RelayWizardWindowManager
    {
        static readonly Dictionary<string, WeakReference<Window>> Windows = new(StringComparer.OrdinalIgnoreCase);

        public static T Show<T>(string key, Window owner, Func<T> create, Action<T> closed = null) where T : Window
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A wizard window key is required.", nameof(key));
            if (Windows.TryGetValue(key, out var reference) && reference.TryGetTarget(out var open) && open.IsLoaded)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return (T)open;
            }

            var window = create() ?? throw new InvalidOperationException("The Relay wizard window could not be created.");
            if (owner?.IsLoaded == true) window.Owner = owner;
            ThemeWindowManager.Prepare(window);
            Windows[key] = new WeakReference<Window>(window);
            window.Closed += (_, __) =>
            {
                if (Windows.TryGetValue(key, out var current) && current.TryGetTarget(out var registered) && ReferenceEquals(registered, window)) Windows.Remove(key);
                closed?.Invoke(window);
            };
            window.Show();
            window.Activate();
            return window;
        }
    }
}
