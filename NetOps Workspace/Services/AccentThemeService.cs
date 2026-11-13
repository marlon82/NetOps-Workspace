using System;
using System.Windows;
using System.Windows.Media;

namespace ACLISessionManager.Wpf.Services
{
    public static class AccentThemeService
    {
        public static void Apply(AppSettings settings)
        {
            if(Application.Current==null||settings==null)return;
            var purple=string.Equals(settings.AccentColor,"Purple",StringComparison.OrdinalIgnoreCase);var dark=settings.DarkMode;
            var accent=purple?(dark?Color.FromRgb(177,122,230):Color.FromRgb(95,37,159)):(dark?Color.FromRgb(75,145,247):Color.FromRgb(23,105,224));
            var hover=purple?(dark?Color.FromRgb(199,155,240):Color.FromRgb(122,61,184)):(dark?Color.FromRgb(109,167,250):Color.FromRgb(15,86,189));
            var selection=purple?(dark?Color.FromRgb(58,37,77):Color.FromRgb(233,221,244)):(dark?Color.FromRgb(36,60,96):Color.FromRgb(219,234,254));var selectionText=dark?Colors.White:Color.FromRgb(23,32,51);
            SetColor("AccentColor",accent);SetBrush("AccentBrush",accent);SetColor("AccentHoverColor",hover);SetBrush("AccentHoverBrush",hover);SetBrush("ScrollThumbPressedBrush",accent);SetBrush("SelectionBrush",selection);SetBrush("SelectionTextBrush",selectionText);SetBrush(SystemColors.InactiveSelectionHighlightBrushKey,selection);SetBrush(SystemColors.InactiveSelectionHighlightTextBrushKey,selectionText);
            SetBrush("PingHopBorderBrush",accent);SetBrush("PingHopBackgroundBrush",purple?(dark?Color.FromRgb(48,31,65):Color.FromRgb(244,237,250)):(dark?Color.FromRgb(24,57,90):Color.FromRgb(232,242,255)));SetBrush("PingHopLineBrush",purple?(dark?Color.FromRgb(132,96,162):Color.FromRgb(147,111,178)):(dark?Color.FromRgb(84,113,143):Color.FromRgb(83,126,174)));SetBrush("PingProfileBackgroundBrush",purple?(dark?Color.FromRgb(55,31,76):Color.FromRgb(240,230,248)):(dark?Color.FromRgb(23,59,97):Color.FromRgb(226,239,255)));
        }
        private static void SetColor(object key,Color value)=>Application.Current.Resources[key]=value;
        private static void SetBrush(object key,Color value)=>Application.Current.Resources[key]=new SolidColorBrush(value);
    }
}
