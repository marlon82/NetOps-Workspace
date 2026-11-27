using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace NetOps.Workspace
{
    internal sealed class FolderSettingsWindow : Window
    {
        private sealed class PollingChoice
        {
            public int? Minutes { get; set; }
            public string Label { get; set; }
            public override string ToString() => Label;
        }

        private readonly TextBox nameBox;
        private readonly ComboBox pollingBox;
        private readonly ComboBox routeBox;
        private readonly string originalRoute;
        public string ConnectionRoute => RelayFeatureAccess.IsUnlocked ? (routeBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default" : originalRoute;

        public string FolderName => nameBox.Text.Trim();
        public int? PollingIntervalMinutes => (pollingBox.SelectedItem as PollingChoice)?.Minutes;

        public FolderSettingsWindow(string folderName, int? pollingIntervalMinutes, int? inheritedPollingIntervalMinutes, string connectionRoute = "Default")
        {
            Title = LocalizationService.Text("Folder settings");
            Width = 500;
            Height = RelayFeatureAccess.IsUnlocked ? 405 : 310;
            MinWidth = 460;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);

            var root = new Grid { Margin = new Thickness(24) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            root.Children.Add(Label(LocalizationService.Text("Folder name"), 0));
            nameBox = new TextBox
            {
                Text = folderName ?? string.Empty,
                Height = 36,
                Padding = new Thickness(10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 18)
            };
            Grid.SetRow(nameBox, 1);
            root.Children.Add(nameBox);

            root.Children.Add(Label(LocalizationService.Text("Polling interval"), 2));
            pollingBox = new ComboBox
            {
                Height = 36,
                Padding = new Thickness(10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 8)
            };
            var choices = new List<PollingChoice>();
            var inheritedSuffix = inheritedPollingIntervalMinutes.HasValue ? $" ({inheritedPollingIntervalMinutes} min)" : string.Empty;
            choices.Add(new PollingChoice { Minutes = null, Label = LocalizationService.Text(LocalizationService.Text("Default / inherit")) + inheritedSuffix });
            foreach (var minutes in new[] { 1, 2, 5, 10, 15, 30, 60 })
                choices.Add(new PollingChoice { Minutes = minutes, Label = minutes + " min" });
            if (pollingIntervalMinutes.HasValue && choices.All(choice => choice.Minutes != pollingIntervalMinutes))
                choices.Add(new PollingChoice { Minutes = pollingIntervalMinutes, Label = pollingIntervalMinutes + " min" });
            pollingBox.ItemsSource = choices;
            pollingBox.SelectedItem = choices.First(choice => choice.Minutes == pollingIntervalMinutes);
            Grid.SetRow(pollingBox, 3);
            root.Children.Add(pollingBox);

            var hint = new TextBlock
            {
                Text = LocalizationService.Text("Uses the nearest parent folder setting. Devices set to Default inherit this value."),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            };
            hint.SetResourceReference(ForegroundProperty, "MutedTextBrush");
            Grid.SetRow(hint, 4);
            originalRoute = connectionRoute;
            routeBox = new ComboBox
            {
                ItemsSource = RelayRouteResolver.Choices(connectionRoute),
                Height = 36,
                Padding = new Thickness(10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 12)
            };
            routeBox.SelectedItem = ((List<RelayRouteChoice>)routeBox.ItemsSource).FirstOrDefault(x => x.Id == connectionRoute) ?? ((List<RelayRouteChoice>)routeBox.ItemsSource)[0];
            var routePanel = new StackPanel { Visibility = RelayFeatureAccess.IsUnlocked ? Visibility.Visible : Visibility.Collapsed };
            routePanel.Children.Add(new TextBlock { Text = LocalizationService.Text("Connection route"), FontWeight = FontWeights.SemiBold }); routePanel.Children.Add(routeBox);
            var middle = new StackPanel(); middle.Children.Add(hint); middle.Children.Add(routePanel); Grid.SetRow(middle, 4); root.Children.Add(middle);
            Action refreshRouteVisibility = () => { routePanel.Visibility = RelayFeatureAccess.IsUnlocked ? Visibility.Visible : Visibility.Collapsed; Height = RelayFeatureAccess.IsUnlocked ? 405 : 310; };
            RelayFeatureAccess.Changed += refreshRouteVisibility;
            Closed += (_, __) => RelayFeatureAccess.Changed -= refreshRouteVisibility;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = LocalizationService.Text("Cancel"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            cancel.SetResourceReference(StyleProperty, "CommandButton");
            var save = new Button { Content = LocalizationService.Text("Save"), MinWidth = 90, IsDefault = true };
            save.SetResourceReference(StyleProperty, "PrimaryButton");
            save.Click += (_, __) => Save();
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            Grid.SetRow(buttons, 5);
            root.Children.Add(buttons);

            Content = root;
            Loaded += (_, __) => { nameBox.Focus(); nameBox.SelectAll(); };
        }

        private static TextBlock Label(string text, int row)
        {
            var label = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold };
            Grid.SetRow(label, row);
            return label;
        }

        private void Save()
        {
            if (FolderName.Length == 0 || FolderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Folder settings"), LocalizationService.Text("Please enter a valid folder name."), ModernMessageKind.Warning);
                return;
            }
            DialogResult = true;
        }
    }
}
