using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ACLISessionManager.Wpf.Models
{
    public sealed class TerminalTab : INotifyPropertyChanged
    {
        private bool hasActivity, isSplitSelected, isActive, isMultiCommandSelected;
        private string title;
        public string Title { get => title; set { if (title == value) return; title = value; Changed(); } }
        public TerminalView View { get; set; }
        public string LogIdentity { get; set; }
        public System.DateTime Started { get; set; }
        public bool HasActivity { get => hasActivity; set { if (hasActivity == value) return; hasActivity = value; Changed(); } }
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
}
