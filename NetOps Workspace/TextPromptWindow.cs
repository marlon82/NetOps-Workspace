using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    internal sealed class TextPromptWindow : Window
    {
        private readonly TextBox input;
        public string Value => input.Text.Trim();

        public TextPromptWindow(string title, string label, string value = "")
        {
            Title = Services.LocalizationService.Text(title); Width = 420; Height = 190; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);
            var panel = new Grid { Margin = new Thickness(22) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            panel.Children.Add(new TextBlock { Text = Services.LocalizationService.Text(label), Margin = new Thickness(0, 0, 0, 8) });
            input = new TextBox { Text = value };
            Grid.SetRow(input, 1); panel.Children.Add(input);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            var cancel = new Button { Content = Services.LocalizationService.Text("Cancel"), MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            cancel.SetResourceReference(StyleProperty, "CommandButton");
            var ok = new Button { Content = Services.LocalizationService.Text("Save"), MinWidth = 88, IsDefault = true };
            ok.SetResourceReference(StyleProperty, "PrimaryButton"); ok.Click += (_, __) => { if (Value.Length > 0) DialogResult = true; };
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            Grid.SetRow(buttons, 2); panel.Children.Add(buttons); Content = panel;
            Loaded += (_, __) => { input.Focus(); input.SelectAll(); };
        }
    }
}
