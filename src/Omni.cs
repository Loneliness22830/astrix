using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Lumen
{
    public class OmniItem
    {
        public string Glyph { get; set; } public ImageSource Icon { get; set; } public string Title { get; set; } public string Sub { get; set; } public string Key { get; set; }
        public string Url; public Action Run;
        public Visibility HasIcon => Icon != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility NoIcon => Icon == null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// Одне поле для всього: сайт, пошук, відкрита вкладка або дія
    class OmniBox : StackPanel
    {
        public readonly TextBox Input = new TextBox { Height = 58, FontSize = 18, Tag = "Сайт, пошук, вкладка або дія" };
        public readonly ListBox List = new ListBox { Margin = new Thickness(0, 8, 0, 0), MaxHeight = 420 };
        public Func<string, List<OmniItem>> Source; public Func<string, System.Threading.Tasks.Task<List<string>>> More; int _more;
        public event Action<OmniItem, bool> Picked; public event Action Cancelled, Typed;
        bool _own;

        public OmniBox()
        {
            Input.SetResourceReference(StyleProperty, "Omni"); List.SetResourceReference(StyleProperty, "List"); List.ItemTemplate = (DataTemplate)Application.Current.FindResource("OmniRow");
            Children.Add(Input); Children.Add(List);
            Input.TextChanged += Changed; Input.PreviewKeyDown += Keys; Input.LostKeyboardFocus += (s, e) => _more++;
            List.PreviewMouseLeftButtonUp += (s, e) => { if (Item(e) is OmniItem i) Picked?.Invoke(i, Keyboard.Modifiers == ModifierKeys.Control); };
            List.PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle && Item(e) is OmniItem i) Picked?.Invoke(i, true); };
        }
        static OmniItem Item(RoutedEventArgs e) => (e.OriginalSource as FrameworkElement)?.DataContext as OmniItem ?? (e.OriginalSource as FrameworkContentElement)?.DataContext as OmniItem;

        public void Set(string text, bool select) { _own = true; Input.Text = text; _own = false; if (select) Input.SelectAll(); else Input.CaretIndex = text.Length; }
        public void Fill(string q) { var l = Source(q); List.ItemsSource = l; List.SelectedIndex = q.Trim() == "" || l.Count == 0 ? -1 : 0; List.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed; }

        void Changed(object s, TextChangedEventArgs e)
        {
            if (_own) return;
            var text = Input.Text;
            if (e.Changes.Any(c => c.AddedLength > 0) && Input.CaretIndex == text.Length)
            {
                var full = Urls.Complete(text);
                if (full != null && full.Length > text.Length) { _own = true; Input.Text = text + full.Substring(text.Length); Input.Select(text.Length, full.Length - text.Length); _own = false; }
            }
            Fill(Input.Text); Typed?.Invoke(); Ask(Input.Text.Substring(0, Input.SelectionLength > 0 ? Input.SelectionStart : Input.Text.Length));
        }

        /// Підказки пошуковика приходять трохи пізніше й лише дописуються знизу, щоб список не стрибав під рукою
        async void Ask(string q)
        {
            int n = ++_more; if (More == null) return;
            await System.Threading.Tasks.Task.Delay(130); if (n != _more) return;
            var got = await More(q); if (n != _more || got.Count == 0 || !(List.ItemsSource is List<OmniItem> now)) return;
            var seen = new HashSet<string>(now.Select(i => i.Title.ToLowerInvariant())) { q.Trim().ToLowerInvariant() };
            var all = now.Take(7).Concat(got.Where(x => seen.Add(x.ToLowerInvariant())).Take(5).Select(x => new OmniItem { Glyph = "\uE721", Title = x, Url = Urls.Search(x) })).ToList();
            int sel = List.SelectedIndex; List.ItemsSource = all; List.SelectedIndex = Math.Min(sel, all.Count - 1); Typed?.Invoke();
        }
        void Forget(OmniItem i)
        {
            if (Store.History.RemoveAll(v => v.Url == i.Url) == 0) return;
            Store.SaveHistory(); int at = List.SelectedIndex; Fill(Input.Text); List.SelectedIndex = Math.Min(at, List.Items.Count - 1);
        }

        void Keys(object s, KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key; int n = List.Items.Count;
            if (k == Key.Down || k == Key.Up)
            {
                if (n > 0) { int i = List.SelectedIndex + (k == Key.Down ? 1 : -1); List.SelectedIndex = i < 0 ? n - 1 : i >= n ? 0 : i; List.ScrollIntoView(List.SelectedItem); }
                e.Handled = true;
            }
            else if (k == Key.Return)
            {
                e.Handled = true;
                var i = List.SelectedItem as OmniItem ?? (Input.Text.Trim() == "" ? null : new OmniItem { Url = Urls.Parse(Input.Text) });
                if (i != null) Picked?.Invoke(i, Keyboard.Modifiers == ModifierKeys.Alt || Keyboard.Modifiers == ModifierKeys.Control);
            }
            else if (k == Key.Escape) { e.Handled = true; _more++; Cancelled?.Invoke(); }
            else if (k == Key.Delete && Keyboard.Modifiers == ModifierKeys.Shift && List.SelectedIndex > 0 && List.SelectedItem is OmniItem old && old.Url != null) { e.Handled = true; Forget(old); }
        }

        public static List<OmniItem> Find(MainWindow w, string q)
        {
            q = q.Trim(); var low = q.ToLowerInvariant();
            var acts = w.Actions();
            if (q == "") return acts.Take(6).ToList();
            var found = Urls.Suggest(q).Select(x => new OmniItem { Glyph = x.Glyph, Icon = x.Glyph == "\uE721" || x.Glyph == "\uE774" ? null : Icons.Get(x.Url), Title = x.Title, Sub = x.Sub, Url = x.Url }).ToList();
            var tabs = MainWindow.All.Where(x => x.Private == w.Private).SelectMany(x => x.Tabs).Where(t => t != w.Current && !t.Internal && (t.Shown.ToLowerInvariant().Contains(low) || Urls.Pretty(t.Url).ToLowerInvariant().Contains(low))).Take(3)
                .Select(t => new OmniItem { Glyph = "\uE8A7", Icon = t.Icon, Title = t.Title, Sub = "Перейти на відкриту вкладку", Run = () => { t.Window.Select(t); t.Window.Activate(); } }).ToList();
            var open = new HashSet<string>(tabs.Select(t => t.Title)); var list = new List<OmniItem> { found[0] };
            var place = Seek.Site(q, out bool sure); if (place != null) list.Insert(sure ? 0 : 1, place);
            if (Calc.Try(q, out var sum)) list.Add(new OmniItem { Glyph = "\uE8EF", Title = sum, Sub = "Скопіювати відповідь", Run = () => w.Copy(sum.Replace("\u00A0", ""), "Скопійовано: " + sum) });
            list.AddRange(tabs); list.AddRange(acts.Where(a => a.Title.ToLowerInvariant().Contains(low)).Take(3)); list.AddRange(found.Skip(1).Where(f => !open.Contains(f.Title)).Take(6));
            return list;
        }

        /// Лише відкриті вкладки, Ctrl+Shift+A
        public static List<OmniItem> Open(MainWindow w, string q)
        {
            var words = q.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return MainWindow.All.Where(x => x.Private == w.Private).SelectMany(x => x.Tabs).Where(t => words.All(z => (t.Shown + " " + Urls.Pretty(t.Url) + " " + t.Group?.Name).ToLowerInvariant().Contains(z)))
                .OrderBy(t => t == w.Current).ThenByDescending(t => t.LastUsed).Take(60)
                .Select(t => new OmniItem { Glyph = t.Internal ? "\uE7C3" : "\uE774", Icon = t.Icon, Title = t.Shown, Sub = Urls.Host(t.Url), Key = t == w.Current ? "ця вкладка" : t.Audio ? "грає звук" : t.Asleep ? "спить" : t.Group?.Name ?? "", Run = () => { t.Window?.Select(t); t.Window?.Activate(); } }).ToList();
        }
    }

    /// Вікно Ctrl+Пробіл поверх сторінки
    class Palette : Window
    {
        public static Palette Now;
        readonly MainWindow _w; readonly OmniBox _box = new OmniBox(); readonly bool _tabs; bool _gone;
        readonly UniformGridEx _cards = new UniformGridEx { Margin = new Thickness(0, 6, 0, 0) }; readonly TextBlock _hint = Ui.Note("", 10), _head = Ui.Text("Відкриті вкладки", 13.5, true);
        public OmniBox Box => _box;

        public Palette(MainWindow w, bool tabs)
        {
            _w = w; _tabs = tabs; Now = this; Owner = w; Title = "Lumen: пошук"; ShowInTaskbar = false; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; UseLayoutRounding = true;
            Resources.MergedDictionaries.Add(Theme.Make(w.Private)); SetResourceReference(FontFamilyProperty, "TextFont");
            var o = w.Root.PointToScreen(new Point(0, 0)); WindowStartupLocation = WindowStartupLocation.Manual; Left = o.X / w.Scale; Top = o.Y / w.Scale; Width = w.Root.ActualWidth; Height = w.Root.ActualHeight;
            Background = Brushes.Transparent;
            var dim = new Border { CornerRadius = new CornerRadius(w.WindowState == WindowState.Normal ? 8 : 0), Background = new SolidColorBrush(Color.FromArgb(150, 6, 10, 28)) };
            dim.MouseDown += (s, e) => Leave();
            var card = new Border { CornerRadius = new CornerRadius(22), Padding = new Thickness(14, 14, 14, 12), MaxWidth = 780, Margin = new Thickness(24, Math.Max(20, Height * .10), 24, 24), VerticalAlignment = VerticalAlignment.Top, RenderTransform = new TranslateTransform(0, 0) };
            card.SetResourceReference(Border.BackgroundProperty, "Card"); card.SetResourceReference(Border.BorderBrushProperty, "Line"); card.BorderThickness = new Thickness(1);
            var glow = new Border { CornerRadius = new CornerRadius(30), MaxWidth = 760, Height = 260, Margin = new Thickness(40, Math.Max(40, Height * .13), 40, 0), VerticalAlignment = VerticalAlignment.Top, Opacity = .34, Effect = new BlurEffect { Radius = 70 }, IsHitTestVisible = false };
            glow.SetResourceReference(Border.BackgroundProperty, "Accent");
            _head.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); _head.Margin = new Thickness(8, 16, 0, 4);
            var p = new StackPanel(); p.Children.Add(_box); p.Children.Insert(0, new Border()); p.Children.Add(_hint); _hint.Margin = new Thickness(8, 8, 0, 0);
            _box.Children.Insert(1, _head); _box.Children.Insert(2, _cards); card.Child = p;
            var g = new Grid(); g.Children.Add(dim); g.Children.Add(glow); g.Children.Add(card); Content = g;
            if (tabs) { _box.Source = q => OmniBox.Open(w, q); _box.Input.Tag = "Назва вкладки або сайту"; } else { _box.Source = q => OmniBox.Find(w, q); _box.More = q => Seek.Hints(q, w.Private); }
            _box.Typed += () => { if (tabs) { if (_box.List.SelectedIndex < 0 && _box.List.Items.Count > 0) _box.List.SelectedIndex = 0; return; } Empty(_box.Input.Text.Trim() == ""); _w.Current?.PrewarmIf(false); };
            _box.Picked += Pick; _box.Cancelled += Leave;
            Deactivated += (s, e) => Leave();
            PreviewKeyDown += (s, e) => { var k = e.Key == Key.System ? e.SystemKey : e.Key; if (Keyboard.Modifiers == ModifierKeys.Control && k == Key.Space) { e.Handled = true; Leave(); } };
            Loaded += (s, e) =>
            {
                Empty(!tabs); _box.Fill(""); if (tabs && _box.List.Items.Count > 0) _box.List.SelectedIndex = 0; _box.Input.Focus(); Keyboard.Focus(_box.Input);
                card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
                card.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            };
            _hint.Text = tabs ? "Enter перейде на вкладку" : "Enter відкриє сайт у новій вкладці";
        }

        void Empty(bool on)
        {
            _cards.Visibility = _head.Visibility = on && Fill() ? Visibility.Visible : Visibility.Collapsed;
        }
        bool Fill()
        {
            if (_cards.Children.Count > 0) return true;
            var l = MainWindow.All.Where(x => x.Private == _w.Private).SelectMany(x => x.Tabs).Where(t => !t.Internal).OrderByDescending(t => t == _w.Current ? DateTime.MaxValue : t.LastUsed).Take(4).ToList();
            foreach (var t in l) _cards.Children.Add(Card(t));
            return l.Count > 0;
        }
        UIElement Card(Tab t)
        {
            var img = new Image { Stretch = Stretch.UniformToFill, Source = t.Thumb, Opacity = t.Asleep ? .5 : 1, VerticalAlignment = VerticalAlignment.Top };
            var pic = new Grid { Height = 92 };
            pic.SizeChanged += (s, e) => pic.Clip = new RectangleGeometry(new Rect(0, 0, pic.ActualWidth, pic.ActualHeight), 10, 10);
            pic.Children.Add(new Border { Background = TabView.Paint(Urls.Host(t.Url)), Opacity = t.Asleep ? .4 : .9 });
            if (t.Thumb == null) { var l = Ui.Text(Urls.Host(t.Url) == "" ? "?" : Urls.Host(t.Url).Substring(0, 1).ToUpper(), 30, true); l.Foreground = Brushes.White; l.HorizontalAlignment = HorizontalAlignment.Center; pic.Children.Add(l); }
            pic.Children.Add(img);
            if (t == _w.Current) t.Snap(() => { if (!_gone) img.Source = t.Thumb; });
            var n = Ui.Text(t.Shown, 13.5); n.TextWrapping = TextWrapping.NoWrap; n.TextTrimming = TextTrimming.CharacterEllipsis; n.Margin = new Thickness(4, 9, 4, 0);
            var m = Ui.Note(t.Asleep ? "спить" : (t.Mb >= 1 ? t.Mb.ToString("0") + " МБ" : "відкрита") + (t.Audio ? ", грає" : ""), 1); m.Margin = new Thickness(4, 1, 4, 3); m.FontSize = 12.5;
            var p = new StackPanel(); p.Children.Add(pic); p.Children.Add(n); p.Children.Add(m);
            var b = Ui.Button("", "CardButton", () => { Leave(); t.Window.Select(t); t.Window.Activate(); }); b.Content = p; b.Margin = new Thickness(4);
            if (t == _w.Current) b.SetResourceReference(BackgroundProperty, "Selected");
            return b;
        }

        void Pick(OmniItem i, bool alt)
        {
            Leave();
            if (i.Run != null) { _w.Dispatcher.BeginInvoke(i.Run); return; }
            bool fresh = _w.Current == null || _w.Current.Url == Urls.NewTab;
            if (fresh) { _w.Current.Navigate(i.Url); _w.FocusTab(); } else _w.OpenTab(i.Url, true);
        }
        public void Leave() { if (_gone) return; _gone = true; Now = null; Close(); _w.Activate(); _w.FocusTab(); }

        public static void Toggle(MainWindow w, bool tabs = false) { if (Now != null) { Now.Leave(); return; } if (w.WindowState == WindowState.Minimized) return; new Palette(w, tabs).Show(); }
    }
    class UniformGridEx : System.Windows.Controls.Primitives.UniformGrid { public UniformGridEx() { Columns = 4; Rows = 1; } }
}
