using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonSyntaxColorizer : DocumentColorizingTransformer
    {
        static readonly Regex Tokens = new(
            """"(?<comment>\#.*$)|(?<string>'''[^']*'''|"""[^"]*"""|'(?:\\.|[^'\\])*'|"(?:\\.|[^"\\])*")|(?<decorator>@[A-Za-z_]\w*)|(?<keyword>\b(?:and|as|assert|async|await|break|case|class|continue|def|del|elif|else|except|finally|for|from|global|if|import|in|is|lambda|match|nonlocal|not|or|pass|raise|return|try|while|with|yield)\b)|(?<constant>\b(?:True|False|None|Ellipsis|NotImplemented)\b)|(?<number>\b(?:0[xX][0-9a-fA-F]+|0[bB][01]+|0[oO][0-7]+|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)\b)"""",
            RegexOptions.Compiled);

        readonly Brush comment, text, decorator, keyword, constant, number;

        internal PythonSyntaxColorizer()
        {
            var background = Application.Current?.TryFindResource("ElevatedBrush") as SolidColorBrush;
            var dark = background == null || (background.Color.R + background.Color.G + background.Color.B) < 390;
            comment = Brush(dark ? "#78917D" : "#55725B");
            text = Brush(dark ? "#B7C98A" : "#526B2E");
            decorator = Brush(dark ? "#D6AE72" : "#8A641F");
            keyword = Brush(dark ? "#B997D4" : "#76508E");
            constant = Brush(dark ? "#D6A57A" : "#9A572E");
            number = Brush(dark ? "#D7B77D" : "#865F24");
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            var value = CurrentContext.Document.GetText(line);
            foreach (Match match in Tokens.Matches(value))
            {
                var brush = match.Groups["comment"].Success ? comment
                    : match.Groups["string"].Success ? text
                    : match.Groups["decorator"].Success ? decorator
                    : match.Groups["keyword"].Success ? keyword
                    : match.Groups["constant"].Success ? constant : number;
                ChangeLinePart(line.Offset + match.Index, line.Offset + match.Index + match.Length,
                    element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }

        static SolidColorBrush Brush(string value)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze(); return brush;
        }
    }
}
