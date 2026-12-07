using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace NetOps.Workspace.Models
{
    public sealed class TerminalTab : INotifyPropertyChanged
    {
        private bool hasActivity, isActivityBlinking, isSplitSelected, isActive, isMultiCommandSelected;
        private System.DateTime? activityStartedUtc;
        private string title;
        public string Title { get => title; set { if (title == value) return; title = value; Changed(); } }
        public TerminalView View { get; set; }
        public string LogIdentity { get; set; }
        public string DeviceDescription { get; set; }
        public System.DateTime Started { get; set; }
        public bool HasActivity { get => hasActivity; set { if (hasActivity == value) return; hasActivity = value; Changed(); if (!value) { activityStartedUtc = null; IsActivityBlinking = false; } } }
        public bool IsActivityBlinking { get => isActivityBlinking; private set { if (isActivityBlinking == value) return; isActivityBlinking = value; Changed(); } }
        public void MarkActivity() { if (!HasActivity) { HasActivity = true; activityStartedUtc = System.DateTime.UtcNow; } IsActivityBlinking = true; }
        public void UpdateActivityBlinking(System.DateTime utcNow) { if (IsActivityBlinking && activityStartedUtc.HasValue && utcNow - activityStartedUtc.Value >= System.TimeSpan.FromMinutes(1)) IsActivityBlinking = false; }
        public bool IsSplitSelected { get => isSplitSelected; set { if (isSplitSelected == value) return; isSplitSelected = value; Changed(); } }
        public bool IsActive { get => isActive; set { if (isActive == value) return; isActive = value; Changed(); } }
        public bool IsMultiCommandSelected { get => isMultiCommandSelected; set { if (isMultiCommandSelected == value) return; isMultiCommandSelected = value; Changed(); } }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    public sealed class TerminalSplitHeader
    {
        public string Title { get; set; }
        public TerminalTab Tab { get; set; }
        public bool IsGroup => Tab == null;
    }
    public sealed class TerminalCommandButton
    {
        public string Name { get; set; }
        public string Command { get; set; }
    }
    public sealed class TerminalCommandBar
    {
        public string Id { get; set; } = System.Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Default";
        public string DevicePatterns { get; set; } = "";
        public List<TerminalCommandButton> Buttons { get; set; } = new List<TerminalCommandButton>();
        public override string ToString() => Name;
    }
}
