using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace Lumen
{
    interface IPage { void Refresh(); }

    static class Ui
    {
        public static TextBlock Text(string s, double size = 14, bool bold = false)
        {
            var t = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            if (bold) t.FontWeight = FontWeights.SemiBold;
            t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            return t;
        }
        public static TextBlock Note(string s, double top = 2)
        {
            var t = new TextBlock { Text = s, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), LineHeight = 19 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            return t;
        }
        public static TextBlock Glyph(string s, double size = 16, string color = "Muted")
        {
            var t = new TextBlock { Text = s, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont"); t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }
        public static Button Button(string s, string style, Action act)
        {
            var b = new Button { Content = s };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            b.Click += (a, e) => act();
            return b;
        }
        public static Border Card(UIElement child, Thickness pad)
        {
            var b = new Border { CornerRadius = new CornerRadius(12), Padding = pad, Child = child };
            b.SetResourceReference(Border.BackgroundProperty, "Card");
            return b;
        }
    }

    /// Невелике вікно-запитання у стилі програми
    class Ask : Window
    {
        public static bool Open;
        readonly StackPanel _body = new StackPanel(), _buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        TextBox[] _inputs = new TextBox[0];

        Ask(MainWindow owner, string title, string text)
        {
            if (owner != null && owner.IsVisible) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; } else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Resources.MergedDictionaries.Add(Theme.Make(owner?.Private ?? false));
            Width = 430; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Title = title; UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Card"); SetResourceReference(FontFamilyProperty, "TextFont");
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, GlassFrameThickness = new Thickness(1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });
            SourceInitialized += (s, e) => { var h = new System.Windows.Interop.WindowInteropHelper(this).Handle; Native.Dwm(h, 33, 2); Native.Dwm(h, 34, Theme.Ref(Theme.Get(this, "Line"))); };
            var p = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
            p.Children.Add(Ui.Text(title, 18, true));
            if (text != null) p.Children.Add(Ui.Note(text, 8));
            p.Children.Add(_body); p.Children.Add(_buttons);
            Content = p;
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) DialogResult = false; else if (e.Key == Key.Return) DialogResult = true; };
        }

        bool Run(string yes, string no)
        {
            var n = Ui.Button(no, "Soft", () => DialogResult = false); n.Margin = new Thickness(0, 0, 8, 0);
            WindowChrome.SetIsHitTestVisibleInChrome(_buttons, true); WindowChrome.SetIsHitTestVisibleInChrome(_body, true);
            _buttons.Children.Add(n); _buttons.Children.Add(Ui.Button(yes, "Primary", () => DialogResult = true));
            Open = true;
            try { return ShowDialog() == true; } finally { Open = false; }
        }

        public static bool Show(MainWindow o, string title, string text, string yes, string no) => new Ask(o, title, text).Run(yes, no);

        public static string[] Fields(MainWindow o, string title, string yes, params (string hint, string value)[] fields)
        {
            var a = new Ask(o, title, null);
            a._inputs = new TextBox[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                var t = new TextBox { Tag = fields[i].hint, Text = fields[i].value ?? "", Margin = new Thickness(0, i == 0 ? 16 : 10, 0, 0) };
                t.SetResourceReference(StyleProperty, "Input");
                a._inputs[i] = t; a._body.Children.Add(t);
            }
            a.Loaded += (s, e) => { a._inputs[0].Focus(); a._inputs[0].SelectAll(); };
            return a.Run(yes, "Скасувати") ? Array.ConvertAll(a._inputs, x => x.Text.Trim()) : null;
        }
    }
}
