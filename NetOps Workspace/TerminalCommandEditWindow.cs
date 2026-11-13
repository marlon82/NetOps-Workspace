using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    internal sealed class TerminalCommandEditWindow : Window
    {
        private readonly TextBox name = new TextBox(), command = new TextBox();
        public TerminalCommandButton Value => new TerminalCommandButton { Name = name.Text.Trim(), Command = command.Text };
        public TerminalCommandEditWindow(TerminalCommandButton value = null)
        {
            Title = LocalizationService.Text(value == null ? "Add terminal button" : "Edit terminal button"); Width = 540; Height = 320; MinWidth = 460; MinHeight = 300; ResizeMode = ResizeMode.CanResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ThemeWindowManager.Prepare(this);
            var grid = new Grid { Margin = new Thickness(26) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var nameLabel = new TextBlock { Text = LocalizationService.Text("BUTTON NAME"), Margin = new Thickness(0, 0, 0, 6) }; Grid.SetRow(nameLabel, 0); grid.Children.Add(nameLabel);
            name.Text = value?.Name ?? ""; name.MinHeight = 36; Grid.SetRow(name, 1); grid.Children.Add(name);
            var commandLabel = new TextBlock { Text = LocalizationService.Text("TERMINAL COMMAND"), Margin = new Thickness(0, 18, 0, 6) }; Grid.SetRow(commandLabel, 2); grid.Children.Add(commandLabel);
            command.Text = value?.Command ?? ""; command.MinHeight = 36; Grid.SetRow(command, 3); grid.Children.Add(command);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            var cancel = new Button { Content = LocalizationService.Text("Cancel"), MinWidth = 96, IsCancel = true }; cancel.SetResourceReference(StyleProperty, "CommandButton");
            var save = new Button { Content = LocalizationService.Text("Save"), MinWidth = 96, IsDefault = true }; save.SetResourceReference(StyleProperty, "PrimaryButton"); save.Click += (_, __) => { if (name.Text.Trim().Length > 0 && command.Text.Length > 0) DialogResult = true; };
            buttons.Children.Add(cancel); buttons.Children.Add(save); Grid.SetRow(buttons, 5); grid.Children.Add(buttons); Content = grid; Loaded += (_, __) => { name.Focus(); name.SelectAll(); };
        }
    }
}
