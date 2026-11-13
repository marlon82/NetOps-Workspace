using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace ACLISessionManager.Wpf.Models
{
    /// <summary>
    /// Common adapter used by tools that present a selectable session hierarchy.
    /// </summary>
    public interface ISessionSelectionItem : INotifyPropertyChanged
    {
        SessionNode Session { get; }
        bool IsSelected { get; set; }
        string SelectionName { get; }
        string SelectionSubtitle { get; }
        string SelectionStatus { get; }
        string SelectionDetail { get; }
    }

    public sealed class SessionSelectionTreeNode : INotifyPropertyChanged
    {
        readonly ISessionSelectionItem item;
        SessionSelectionTreeNode parent;
        bool isExpanded = true;

        public SessionSelectionTreeNode(string name) => Name = name ?? string.Empty;

        public SessionSelectionTreeNode(ISessionSelectionItem item)
        {
            this.item = item ?? throw new ArgumentNullException(nameof(item));
            Name = item.SelectionName;
            item.PropertyChanged += Item_PropertyChanged;
        }

        public string Name { get; }
        public ISessionSelectionItem Item => item;
        public bool IsFolder => item == null;
        public ObservableCollection<SessionSelectionTreeNode> Children { get; } = new();
        public bool IsExpanded { get => isExpanded; set { if (isExpanded == value) return; isExpanded = value; Notify(); } }
        public int TotalCount => IsFolder ? Children.Sum(child => child.TotalCount) : 1;
        public int SelectedCount => IsFolder ? Children.Sum(child => child.SelectedCount) : item.IsSelected ? 1 : 0;
        public bool? IsChecked => SelectedCount == 0 ? false : SelectedCount == TotalCount ? true : null;
        public string Subtitle => IsFolder ? $"{SelectedCount} of {TotalCount} selected" : item.SelectionSubtitle;
        public string Status => IsFolder ? $"{SelectedCount} / {TotalCount}" : item.SelectionStatus;
        public string Detail => IsFolder ? string.Empty : item.SelectionDetail;
        public string IconKind => IsFolder ? "Folder" : item.Session?.DeviceIconKind ?? "Laptop";

        public void Add(SessionSelectionTreeNode child)
        {
            if (child == null) return;
            child.parent = this;
            Children.Add(child);
        }

        public void SetSelected(bool selected)
        {
            if (IsFolder)
                foreach (var child in Children) child.SetSelected(selected);
            else item.IsSelected = selected;
            NotifySelectionUp();
        }

        public void Sort()
        {
            foreach (var child in Children) child.Sort();
            var ordered = Children.OrderByDescending(child => child.IsFolder)
                .ThenBy(child => child.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Children.Clear();
            foreach (var child in ordered) Children.Add(child);
        }

        void Item_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(ISessionSelectionItem.IsSelected))
                NotifySelectionUp();
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is "Status" or "Detail" or nameof(ISessionSelectionItem.SelectionStatus) or nameof(ISessionSelectionItem.SelectionDetail))
            {
                Notify(nameof(Status));
                Notify(nameof(Detail));
            }
        }

        void NotifySelectionUp()
        {
            Notify(nameof(IsChecked));
            Notify(nameof(SelectedCount));
            Notify(nameof(Subtitle));
            Notify(nameof(Status));
            parent?.NotifySelectionUp();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public static class SessionSelectionTreeBuilder
    {
        public static IReadOnlyList<SessionSelectionTreeNode> Build(
            IEnumerable<ISessionSelectionItem> source,
            IEnumerable<SessionNode> selectedScopes,
            bool preserveSelectedScopes,
            string rootName)
        {
            var items = (source ?? Array.Empty<ISessionSelectionItem>()).ToList();
            var scopes = (selectedScopes ?? Array.Empty<SessionNode>()).Where(scope => scope != null).Distinct().ToList();
            if (preserveSelectedScopes && scopes.Count > 0)
            {
                var byKey = items.ToDictionary(item => Key(item.Session), StringComparer.OrdinalIgnoreCase);
                var topScopes = scopes.Where(candidate => !scopes.Any(parent =>
                    !ReferenceEquals(parent, candidate) && parent.IsFolder && IsDescendantPath(candidate.FilePath, parent.FilePath))).ToList();
                var roots = topScopes.Select(scope => BuildScope(scope, byKey)).Where(node => node != null)
                    .OrderByDescending(node => node.IsFolder).ThenBy(node => node.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                return roots;
            }
            return BuildFromPaths(items, rootName);
        }

        static SessionSelectionTreeNode BuildScope(SessionNode scope, IReadOnlyDictionary<string, ISessionSelectionItem> items)
        {
            if (scope == null) return null;
            if (!scope.IsFolder)
                return items.TryGetValue(Key(scope), out var item) ? new SessionSelectionTreeNode(item) : null;
            var folder = new SessionSelectionTreeNode(scope.Name);
            foreach (var child in scope.Children.Select(node => BuildScope(node, items)).Where(node => node != null)) folder.Add(child);
            folder.Sort();
            return folder.Children.Count > 0 ? folder : null;
        }

        static IReadOnlyList<SessionSelectionTreeNode> BuildFromPaths(IReadOnlyList<ISessionSelectionItem> items, string rootName)
        {
            if (items.Count == 0) return Array.Empty<SessionSelectionTreeNode>();
            var directories = items.Select(item => Path.GetDirectoryName(item.Session?.FilePath))
                .Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
            if (directories.Count == 0) return items.Select(item => new SessionSelectionTreeNode(item)).ToList();

            var common = directories[0];
            while (!directories.All(path => IsSameOrBelow(path, common)))
            {
                common = Path.GetDirectoryName(common);
                if (string.IsNullOrWhiteSpace(common)) break;
            }

            var root = new SessionSelectionTreeNode(rootName);
            foreach (var item in items)
            {
                var parent = root;
                var directory = Path.GetDirectoryName(item.Session?.FilePath) ?? string.Empty;
                var relative = string.IsNullOrWhiteSpace(common) ? directory : Path.GetRelativePath(common, directory);
                if (!string.IsNullOrWhiteSpace(relative) && relative != ".")
                    foreach (var part in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var folder = parent.Children.FirstOrDefault(child => child.IsFolder && child.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
                        if (folder == null) { folder = new SessionSelectionTreeNode(part); parent.Add(folder); }
                        parent = folder;
                    }
                parent.Add(new SessionSelectionTreeNode(item));
            }
            root.Sort();
            return new[] { root };
        }

        static bool IsSameOrBelow(string candidate, string parent) =>
            candidate.Equals(parent, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        static bool IsDescendantPath(string candidate, string folder)
        {
            if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(folder)) return false;
            try
            {
                var child = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var parent = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static string Key(SessionNode session) => !string.IsNullOrWhiteSpace(session?.FilePath)
            ? session.FilePath : (session?.Host ?? string.Empty) + ":" + (session?.Port ?? 0);
    }
}
