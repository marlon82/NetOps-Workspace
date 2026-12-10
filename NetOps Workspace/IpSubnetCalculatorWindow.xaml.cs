using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NetOps.Workspace
{
    public partial class IpSubnetCalculatorWindow : Window
    {
        private readonly List<PrefixOption> prefixOptions;
        private bool synchronizing;

        public IpSubnetCalculatorWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.SubnetCalculator"); };
            prefixOptions = Enumerable.Range(0, 33)
                .Select(prefix => new PrefixOption(prefix, ToIp(PrefixToMask(prefix))))
                .ToList();

            PrefixBox.ItemsSource = prefixOptions;
            MaskBox.ItemsSource = prefixOptions;
            synchronizing = true;
            PrefixBox.SelectedIndex = 23;
            MaskBox.SelectedIndex = 23;
            PrefixSlider.Value = 23;
            synchronizing = false;
            Calculate();
        }

        private void AddressBox_TextChanged(object sender, TextChangedEventArgs e) => Calculate();
        private void ViewBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => Calculate();

        private void PrefixBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (synchronizing || PrefixBox.SelectedItem is not PrefixOption option) return;
            SetPrefix(option.Prefix);
        }

        private void MaskBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (synchronizing || MaskBox.SelectedItem is not PrefixOption option) return;
            SetPrefix(option.Prefix);
        }

        private void PrefixSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (synchronizing || PrefixBox == null) return;
            SetPrefix((int)Math.Round(e.NewValue));
        }

        private void ClassA_Click(object sender, RoutedEventArgs e) => SetPrefix(8);
        private void ClassB_Click(object sender, RoutedEventArgs e) => SetPrefix(16);
        private void ClassC_Click(object sender, RoutedEventArgs e) => SetPrefix(24);

        private void CopyResult_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button
                || button.Tag is not string targetName
                || FindName(targetName) is not TextBlock valueText
                || string.IsNullOrWhiteSpace(valueText.Text)
                || valueText.Text == "â€”")
                return;

            Clipboard.SetText(valueText.Text);
            if (button.Content is not TextBlock icon) return;
            var original = icon.Text;
            icon.Text = "\uE73E";
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            timer.Tick += (_, __) =>
            {
                timer.Stop();
                icon.Text = original;
            };
            timer.Start();
        }

        private void SetPrefix(int prefix)
        {
            prefix = Math.Clamp(prefix, 0, 32);
            synchronizing = true;
            PrefixBox.SelectedIndex = prefix;
            MaskBox.SelectedIndex = prefix;
            PrefixSlider.Value = prefix;
            synchronizing = false;
            Calculate();
        }

        private void Calculate()
        {
            if (!IsLoaded && PrefixBox?.SelectedItem == null) return;
            if (string.IsNullOrWhiteSpace(AddressBox?.Text))
            {
                ValidationText.Visibility = Visibility.Collapsed;
                foreach (var text in new[] { InputAddressText, InputMaskText, InputWildcardText, InputPrefixText,
                             InputAddressDetailText, InputMaskDetailText, InputWildcardDetailText, InputPrefixDetailText,
                             NetworkText, FirstIpText, LastIpText, BroadcastText, TotalAddressesText, UsableHostsText,
                             UsableRangeText, CidrText })
                {
                    if (text != null) text.Text = "—";
                }
                return;
            }
            if (!TryParseIpv4(AddressBox?.Text, out var address))
            {
                ShowInvalid("Enter a valid IPv4 address, for example 192.168.1.10.");
                return;
            }

            var prefix = (PrefixBox?.SelectedItem as PrefixOption)?.Prefix ?? (int)(PrefixSlider?.Value ?? 24);
            var mask = PrefixToMask(prefix);
            var wildcard = ~mask;
            var network = address & mask;
            var broadcast = network | wildcard;
            var total = 1UL << (32 - prefix);

            uint first;
            uint last;
            ulong usable;
            if (prefix == 32)
            {
                first = last = network;
                usable = 1;
            }
            else if (prefix == 31)
            {
                first = network;
                last = broadcast;
                usable = 2;
            }
            else
            {
                first = network + 1;
                last = broadcast - 1;
                usable = total - 2;
            }

            ValidationText.Visibility = Visibility.Collapsed;
            var addressText = ToIp(address);
            var maskText = ToIp(mask);
            var wildcardText = ToIp(wildcard);

            InputAddressText.Text = addressText;
            InputMaskText.Text = maskText;
            InputWildcardText.Text = wildcardText;
            InputPrefixText.Text = "/" + prefix.ToString(CultureInfo.InvariantCulture);

            var view = ((ViewBox.SelectedItem as ComboBoxItem)?.Tag as string) ?? "Binary";
            InputAddressDetailText.Text = FormatRepresentation(address, view);
            InputMaskDetailText.Text = FormatRepresentation(mask, view);
            InputWildcardDetailText.Text = FormatRepresentation(wildcard, view);
            InputPrefixDetailText.Text = prefix == 32 ? "Single host" : $"{32 - prefix} host bits";

            NetworkText.Text = ToIp(network);
            FirstIpText.Text = ToIp(first);
            LastIpText.Text = ToIp(last);
            BroadcastText.Text = ToIp(broadcast);
            TotalAddressesText.Text = total.ToString("N0", CultureInfo.CurrentCulture);
            UsableHostsText.Text = usable.ToString("N0", CultureInfo.CurrentCulture);
            UsableRangeText.Text = $"{ToIp(first)}  –  {ToIp(last)}";
            CidrText.Text = $"{ToIp(network)}/{prefix}";
        }

        private void ShowInvalid(string message)
        {
            ValidationText.Text = message;
            ValidationText.Visibility = Visibility.Visible;
            foreach (var text in new[] { InputAddressText, InputMaskText, InputWildcardText, InputPrefixText,
                         InputAddressDetailText, InputMaskDetailText, InputWildcardDetailText, InputPrefixDetailText,
                         NetworkText, FirstIpText, LastIpText, BroadcastText, TotalAddressesText, UsableHostsText,
                         UsableRangeText, CidrText })
            {
                if (text != null) text.Text = "—";
            }
        }

        private static bool TryParseIpv4(string text, out uint value)
        {
            value = 0;
            if (!IPAddress.TryParse(text?.Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            var bytes = ip.GetAddressBytes();
            value = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
            return true;
        }

        private static uint PrefixToMask(int prefix) => prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);

        private static string ToIp(uint value) => string.Create(CultureInfo.InvariantCulture,
            $"{(value >> 24) & 255}.{(value >> 16) & 255}.{(value >> 8) & 255}.{value & 255}");

        private static string FormatRepresentation(uint value, string view)
        {
            var bytes = new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
            return view switch
            {
                "Decimal" => string.Join(".", bytes.Select(b => b.ToString(CultureInfo.InvariantCulture))),
                "Hexadecimal" => string.Join(".", bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))),
                _ => string.Join(".", bytes.Select(b => Convert.ToString(b, 2).PadLeft(8, '0')))
            };
        }

        private sealed class PrefixOption
        {
            public PrefixOption(int prefix, string mask) { Prefix = prefix; Mask = mask; }
            public int Prefix { get; }
            public string Mask { get; }
            public string Display => "/" + Prefix.ToString(CultureInfo.InvariantCulture);
        }
    }
}
