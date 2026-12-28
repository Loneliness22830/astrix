using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Lumen
{
    static class Pages
    {
        public static FrameworkElement Create(string url, MainWindow w)
        {
            switch (url)
            {
                case Urls.History: return new HistoryPage(w);
                case Urls.Bookmarks: return new BookmarksPage(w);
                case Urls.Downloads: return new DownloadsPage(w);
                case Urls.Settings: return new SettingsPage(w);
                case Urls.Load: return new LoadPage(w);
                default: return w.Private ? new PrivatePage(w) : (FrameworkElement)new NewTabPage(w);
            }
        }
    }

    // ---------- нова вкладка ----------

    class NewTabPage : Grid, IPage
    {
        readonly MainWindow _w; readonly WrapPanel _tiles = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 640, Margin = new Thickness(0, 26, 0, 0) };
        readonly OmniBox _box = new OmniBox(); readonly Scene _scene = new Scene();

        public NewTabPage(MainWindow w)
        {
            _w = w; Children.Add(_scene);
            var col = new StackPanel { MaxWidth = 640, Margin = new Thickness(24, 0, 24, 0), VerticalAlignment = VerticalAlignment.Top };
            SizeChanged += (s, e) => col.Margin = new Thickness(24, Math.Max(24, ActualHeight * .20), 24, 0);
            var card = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(7) }; card.SetResourceReference(Border.BackgroundProperty, "Card");
            card.Child = _box; col.Children.Add(card); col.Children.Add(_tiles); Children.Add(col);
            _box.More = q => Seek.Hints(q, w.Private); _box.Source = q => q.Trim() == "" ? new List<OmniItem>() : OmniBox.Find(w, q);
            _box.Typed += () => { bool empty = _box.Input.Text.Trim() == ""; _tiles.Visibility = empty ? Visibility.Visible : Visibility.Collapsed; if (!empty) _w.Current?.Prewarm(); };
            _box.Cancelled += Clear;
            _box.Picked += (i, alt) => { Clear(); if (i.Run != null) Dispatcher.BeginInvoke(i.Run); else if (alt) _w.OpenTab(i.Url, true); else { _w.Current?.Navigate(i.Url); _w.FocusTab(); } };
        }
        void Clear() { _box.Set("", false); _box.Fill(""); _tiles.Visibility = Visibility.Visible; }
        public OmniBox Box => _box;
        public void FocusInput() { _box.Input.Focus(); Keyboard.Focus(_box.Input); }

        public void Refresh()
        {
            _scene.InvalidateVisual(); Clear();
            _tiles.Children.Clear();
            foreach (var f in Store.Favorites) _tiles.Children.Add(Tile(f));
            if (Store.Favorites.Count < 14) _tiles.Children.Add(Tile(null));
        }

        Button Tile(Site f)
        {
            var img = f == null ? null : Icons.Get(f.Url);
            var face = new Grid { Width = 52, Height = 52 };
            var back = new Border { CornerRadius = new CornerRadius(16) }; back.SetResourceReference(Border.BackgroundProperty, "Card"); face.Children.Add(back);
            if (img != null) face.Children.Add(new Image { Source = img, Width = 26, Height = 26 });
            else if (f == null) { var g = Ui.Glyph("\uE710", 16); g.HorizontalAlignment = HorizontalAlignment.Center; face.Children.Add(g); }
            else { var t = Ui.Text((f.Title + "?").Substring(0, 1).ToUpper(), 21, true); t.Foreground = Brushes.White; back.Background = TabView.Paint(Urls.Host(f.Url)); t.HorizontalAlignment = HorizontalAlignment.Center; face.Children.Add(t); }
            var p = new StackPanel { Width = 92, Margin = new Thickness(0, 10, 0, 10) }; p.Children.Add(face);
            var n = Ui.Text(f?.Title ?? "Додати", 12.5); n.TextWrapping = TextWrapping.NoWrap; n.TextTrimming = TextTrimming.CharacterEllipsis; n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new Thickness(4, 8, 4, 0); p.Children.Add(n);
            var b = Ui.Button("", "BaseButton", () => { if (f == null) Edit(null); else if (Keyboard.Modifiers == ModifierKeys.Control) _w.OpenTab(f.Url, false); else _w.Current?.Navigate(f.Url); });
            b.Content = p; b.Opacity = 1;
            if (f != null)
            {
                b.ToolTip = Urls.Pretty(f.Url);
                b.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) _w.OpenTab(f.Url, false); };
                b.MouseRightButtonUp += (s, e) =>
                {
                    int i = Store.Favorites.IndexOf(f);
                    _w.ShowMenu(b, new object[]
                    {
                        _w.Item("Відкрити в новій вкладці", "\uE8A7", () => _w.OpenTab(f.Url, true)), _w.Item("Змінити", "\uE70F", () => Edit(f)),
                        _w.Item("Посунути ліворуч", "\uE76B", () => Swap(i, i - 1), null, i > 0), _w.Item("Посунути праворуч", "\uE76C", () => Swap(i, i + 1), null, i < Store.Favorites.Count - 1),
                        new Separator(), _w.Item("Прибрати", "\uE74D", () => { Store.Favorites.Remove(f); Save(); })
                    });
                };
            }
            return b;
        }
        void Swap(int a, int b) { var t = Store.Favorites[a]; Store.Favorites[a] = Store.Favorites[b]; Store.Favorites[b] = t; Save(); }
        void Save() { Store.SaveFavorites(); Refresh(); }
        void Edit(Site f)
        {
            var r = Ask.Fields(_w, f == null ? "Додати улюблений сайт" : "Змінити сайт", "Зберегти", ("Адреса, наприклад youtube.com", f == null ? "" : Urls.Pretty(f.Url)), ("Назва", f?.Title));
            if (r == null || r[0] == "") return;
            if (!Urls.LooksLikeAddress(r[0])) { _w.ShowNotice("Це не схоже на адресу сайту: " + r[0], null, null); return; }
            var url = Urls.Parse(r[0]); var title = r[1] == "" ? Urls.Host(url) : r[1];
            if (f == null) Store.Favorites.Add(new Site { Url = url, Title = title }); else { f.Url = url; f.Title = title; }
            Save();
        }
    }

    class PrivatePage : Grid, IPage
    {
        readonly Scene _s = new Scene();
        public PrivatePage(MainWindow w)
        {
            Children.Add(_s);
            var p = new StackPanel { MaxWidth = 520, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(30, 0, 30, 90) };
            var g = Ui.Glyph("\uED1A", 34, "Accent"); g.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(g);
            var t = Ui.Text("Приватне вікно", 28, true); t.Margin = new Thickness(0, 14, 0, 4); p.Children.Add(t);
            foreach (var x in new[] { "Історія, пошуки, паролі й файли cookie зникнуть, коли закриєте всі приватні вікна.", "Завантажені файли й додані закладки залишаться.", "Сайти, ваш провайдер і роботодавець усе одно можуть бачити, що ви відвідуєте." })
            { var n = Ui.Note(x, 9); n.FontSize = 14.5; n.LineHeight = 21; p.Children.Add(n); }
            Children.Add(p);
        }
        public void Refresh() => _s.InvalidateVisual();
    }

    // ---------- спільна основа сторінок ----------

    abstract class ListPage : Border, IPage
    {
        protected readonly MainWindow W; protected readonly DockPanel Body = new DockPanel(); protected readonly DockPanel Head = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 18) };
        protected ListPage(MainWindow w, string title)
        {
            W = w; CornerRadius = new CornerRadius(12); SetResourceReference(BackgroundProperty, "Surface");
            var g = new Grid { MaxWidth = 860, Margin = new Thickness(28, 30, 28, 0) };
            var t = Ui.Text(title, 26, true); t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); DockPanel.SetDock(t, Dock.Left);
            Head.Children.Add(t); DockPanel.SetDock(Head, Dock.Top); Body.Children.Add(Head);
            g.Children.Add(Body); Child = g;
        }
        protected void Side(UIElement e) { DockPanel.SetDock(e, Dock.Right); Head.Children.Add(e); }
        protected TextBox SearchBox(string hint, Action act)
        {
            var q = new TextBox { Tag = hint, Margin = new Thickness(0, 0, 0, 12) }; q.SetResourceReference(StyleProperty, "Input");
            q.TextChanged += (s, e) => act(); DockPanel.SetDock(q, Dock.Top); Body.Children.Add(q); return q;
        }
        protected static ListBox List() { var l = new ListBox(); l.SetResourceReference(StyleProperty, "List"); return l; }
        public abstract void Refresh();
    }

    // ---------- історія ----------

    class HistoryPage : ListPage
    {
        class Row { public Visit V; public string Day; public HistoryPage Page; }
        readonly TextBox _q; readonly ListBox _l = List(); readonly TextBlock _none = Ui.Note("");
        public HistoryPage(MainWindow w) : base(w, "Історія")
        {
            Side(Ui.Button("Очистити історію", "Soft", () => { if (Ask.Show(W, "Очистити історію?", "Список відвіданих сайтів зникне назавжди. Закладки й паролі залишаться.", "Очистити", "Скасувати")) { Store.History.Clear(); Store.SaveHistory(); Refresh(); } }));
            _q = SearchBox("Шукати в історії", Fill);
            DockPanel.SetDock(_none, Dock.Top); Body.Children.Add(_none); Body.Children.Add(_l);
            _l.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(RowView)) };
        }
        class RowView : DockPanel
        {
            public RowView() { DataContextChanged += (s, e) => Build(); Background = Brushes.Transparent; }
            Row _built;
            void Build()
            {
                var r = DataContext as Row; var page = r?.Page;
                if (r == null || _built == r) return;
                _built = r; Children.Clear(); Cursor = null;
                if (r.Day != null) { var d = Ui.Text(r.Day, 14.5, true); d.Margin = new Thickness(0, 12, 0, 2); Children.Add(d); return; }
                var time = Ui.Note(Store.Local(r.V.Time).ToString("HH:mm"), 0); time.Width = 52; time.VerticalAlignment = VerticalAlignment.Center; Children.Add(time);
                var del = Ui.Button("\uE711", "TinyButton", () => { Store.History.Remove(r.V); Store.SaveHistory(); page.Fill(); }); del.ToolTip = "Прибрати з історії"; SetDock(del, Dock.Right); Children.Add(del);
                var ic = Icons.Get(r.V.Url);
                Children.Add(ic != null ? new Image { Source = ic, Width = 16, Height = 16, Margin = new Thickness(0, 0, 12, 0) } : new Border { Width = 28, Child = Ui.Glyph("\uE774", 14) } as UIElement);
                var t = Ui.Text("", 14); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.Inlines.Add(string.IsNullOrEmpty(r.V.Title) ? Urls.Pretty(r.V.Url) : r.V.Title);
                var sub = new System.Windows.Documents.Run("   " + Urls.Host(r.V.Url)) { FontSize = 12.5 }; sub.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted"); t.Inlines.Add(sub);
                Children.Add(t);
                ToolTip = Urls.Pretty(r.V.Url);
            }
            protected override void OnMouseUp(MouseButtonEventArgs e)
            {
                base.OnMouseUp(e);
                var r = DataContext as Row; if (r?.V == null || e.Handled) return;
                var w = r.Page.W;
                if (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers != ModifierKeys.Control) w.Current?.Navigate(r.V.Url);
                else if (e.ChangedButton != MouseButton.Right) w.OpenTab(r.V.Url, false);
            }
        }
        static readonly CultureInfo Uk = new CultureInfo("uk-UA");
        void Fill()
        {
            var words = _q.Text.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var rows = new List<Row>(); var day = DateTime.MaxValue;
            foreach (var v in Store.History)
            {
                var hay = ((v.Title ?? "") + " " + Urls.Pretty(v.Url)).ToLowerInvariant();
                if (words.Any(x => hay.IndexOf(x, StringComparison.Ordinal) < 0)) continue;
                var d = Store.Local(v.Time).Date;
                if (d != day) { day = d; rows.Add(new Row { Page = this, Day = d == DateTime.Today ? "Сьогодні" : d == DateTime.Today.AddDays(-1) ? "Учора" : d.ToString("d MMMM, dddd", Uk) }); }
                rows.Add(new Row { Page = this, V = v });
            }
            _l.ItemsSource = rows;
            _none.Text = rows.Count > 0 ? "" : words.Length > 0 ? "Нічого не знайдено." : "Тут з'являться сайти, які ви відвідали. Історія зберігається лише на цьому комп'ютері.";
            _none.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        public override void Refresh() => Fill();
    }

    // ---------- закладки ----------

    class BookmarksPage : ListPage
    {
        readonly TextBox _q; readonly StackPanel _l = new StackPanel(); readonly ScrollViewer _sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        public BookmarksPage(MainWindow w) : base(w, "Закладки")
        {
            Side(Ui.Button("Додати", "Soft", () => Edit(null)));
            _q = SearchBox("Шукати в закладках", Refresh); _sv.Content = _l; Body.Children.Add(_sv);
        }
        public override void Refresh()
        {
            _l.Children.Clear();
            var q = _q.Text.Trim();
            foreach (var b in Store.Bookmarks.Where(b => (b.Title + " " + Urls.Pretty(b.Url)).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList())
            {
                var row = new DockPanel { Background = Brushes.Transparent };
                var del = Ui.Button("\uE74D", "TinyButton", () => { Store.Bookmarks.Remove(b); Store.SaveBookmarks(); Refresh(); }); del.FontSize = 13; del.ToolTip = "Видалити"; DockPanel.SetDock(del, Dock.Right); row.Children.Add(del);
                var ed = Ui.Button("\uE70F", "TinyButton", () => Edit(b)); ed.FontSize = 13; ed.ToolTip = "Змінити"; DockPanel.SetDock(ed, Dock.Right); row.Children.Add(ed);
                var ic = Icons.Get(b.Url);
                row.Children.Add(ic != null ? new Image { Source = ic, Width = 18, Height = 18, Margin = new Thickness(2, 0, 14, 0) } : new Border { Width = 34, Child = Ui.Glyph("\uE774", 15) } as UIElement);
                var t = new StackPanel(); var a = Ui.Text(b.Title, 14); a.TextWrapping = TextWrapping.NoWrap; a.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(a);
                var n = Ui.Note(Urls.Pretty(b.Url), 0); n.FontSize = 12.5; n.TextWrapping = TextWrapping.NoWrap; n.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(n); row.Children.Add(t);
                var item = new ListBoxItem { Content = row }; item.SetResourceReference(StyleProperty, "Row");
                row.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers != ModifierKeys.Control) W.Current?.Navigate(b.Url); else if (e.ChangedButton != MouseButton.Right) W.OpenTab(b.Url, false); };
                _l.Children.Add(item);
            }
            if (_l.Children.Count == 0) _l.Children.Add(Ui.Note(q != "" ? "Нічого не знайдено." : "Закладок поки немає. Відкрийте сайт і натисніть зірочку в адресному рядку або Ctrl+D."));
        }
        void Edit(Site b)
        {
            var r = Ask.Fields(W, b == null ? "Нова закладка" : "Змінити закладку", "Зберегти", ("Адреса", b?.Url), ("Назва", b?.Title));
            if (r == null || !Urls.LooksLikeAddress(r[0])) return;
            var u = Urls.Parse(r[0]); var t = r[1] == "" ? Urls.Host(u) : r[1];
            if (b == null) Store.Bookmarks.Add(new Site { Url = u, Title = t }); else { b.Url = u; b.Title = t; }
            Store.SaveBookmarks(); Refresh();
        }
    }

    // ---------- завантаження ----------

    class DownloadsView : Grid
    {
        readonly StackPanel _l = new StackPanel(); readonly bool _p; readonly int _max;
        readonly List<(DownloadItem d, PropertyChangedEventHandler h)> _subs = new List<(DownloadItem, PropertyChangedEventHandler)>();
        public DownloadsView(bool isPrivate, int max)
        {
            _p = isPrivate; _max = max;
            Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _l });
            Loaded += (s, e) => { Downloads.Changed -= Fill; Downloads.Changed += Fill; Fill(); };
            Unloaded += (s, e) => { Downloads.Changed -= Fill; Unsub(); };
        }
        void Unsub() { foreach (var x in _subs) x.d.PropertyChanged -= x.h; _subs.Clear(); }
        public void Fill()
        {
            Unsub(); _l.Children.Clear();
            foreach (var d in Downloads.For(_p).Take(_max)) _l.Children.Add(Row(d));
            if (_l.Children.Count == 0) _l.Children.Add(Ui.Note("Завантажених файлів поки немає."));
        }
        UIElement Row(DownloadItem d)
        {
            var row = new DockPanel();
            var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(acts, Dock.Right); row.Children.Add(acts);
            var g = Ui.Glyph("\uE8A5", 20, "Accent"); g.Margin = new Thickness(2, 0, 14, 0); row.Children.Add(g);
            var t = new StackPanel(); row.Children.Add(t);
            var name = Ui.Text(d.Name, 14); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = d.Path; t.Children.Add(name);
            var info = Ui.Note("", 1); info.FontSize = 12.5; t.Children.Add(info);
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 8, 1) }; track.SetResourceReference(Border.BackgroundProperty, "Hover");
            var fill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; fill.SetResourceReference(Border.BackgroundProperty, "Accent"); track.Child = fill; t.Children.Add(track);
            Button B(string gl, string tip, Action a) { var b = Ui.Button(gl, "IconButton", a); b.Width = 32; b.Height = 32; b.FontSize = 14; b.ToolTip = tip; return b; }
            string state = null;
            void Show()
            {
                info.Text = d.Info; name.Text = d.Name;
                track.Visibility = d.Active ? Visibility.Visible : Visibility.Collapsed;
                fill.Width = d.Total > 0 ? track.ActualWidth * d.Percent / 100 : track.ActualWidth * .3;
                if (state == d.State) return;
                state = d.State; acts.Children.Clear();
                if (d.Active) { acts.Children.Add(B(d.State == "pause" ? "\uE768" : "\uE769", d.PauseText, d.TogglePause)); acts.Children.Add(B("\uE711", "Скасувати", d.Cancel)); return; }
                if (d.CanShow) { acts.Children.Add(B("\uE8E5", "Відкрити", d.Open)); acts.Children.Add(B("\uE838", "Показати в папці", d.Show)); }
                acts.Children.Add(B("\uE711", "Прибрати зі списку", () => Downloads.Remove(d)));
            }
            PropertyChangedEventHandler h = (s, e) => Show(); d.PropertyChanged += h; _subs.Add((d, h));
            track.SizeChanged += (s, e) => fill.Width = d.Total > 0 ? track.ActualWidth * d.Percent / 100 : track.ActualWidth * .3;
            Show();
            row.Margin = new Thickness(0, 6, 0, 6); row.Background = Brushes.Transparent;
            row.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) d.Open(); };
            return row;
        }
    }
    class DownloadsPage : ListPage
    {
        readonly DownloadsView _v;
        public DownloadsPage(MainWindow w) : base(w, "Завантаження") { Side(Ui.Button("Очистити список", "Soft", () => Downloads.Clear(w.Private))); _v = new DownloadsView(w.Private, 200); Body.Children.Add(_v); }
        public override void Refresh() => _v.Fill();
    }

    // ---------- налаштування ----------

    class SettingsPage : ListPage
    {
        readonly StackPanel _l = new StackPanel { Margin = new Thickness(0, 0, 8, 30) }; readonly TextBlock _upd = Ui.Note("");
        public SettingsPage(MainWindow w) : base(w, "Налаштування")
        {
            Body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _l });
            Loaded += (s, e) => { Updater.Changed -= Upd; Updater.Changed += Upd; }; Unloaded += (s, e) => Updater.Changed -= Upd;
        }
        void Upd() => _upd.Text = "Версія " + App.Version + (Updater.Status == "" ? "" : ". " + Updater.Status);

        void Row(string title, string note, UIElement side, TextBlock live = null)
        {
            var d = new DockPanel(); DockPanel.SetDock(side, Dock.Right); (side as FrameworkElement).VerticalAlignment = VerticalAlignment.Center; (side as FrameworkElement).Margin = new Thickness(20, 0, 0, 0); d.Children.Add(side);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Ui.Text(title, 14.5)); if (live != null) { (live.Parent as Panel)?.Children.Remove(live); t.Children.Add(live); } else if (note != null) t.Children.Add(Ui.Note(note)); d.Children.Add(t);
            var c = Ui.Card(d, new Thickness(18, 13, 18, 14)); c.Margin = new Thickness(0, 0, 0, 8); _l.Children.Add(c);
        }
        void Title(string s) { var t = Ui.Text(s, 15, true); t.Margin = new Thickness(2, _l.Children.Count == 0 ? 0 : 18, 0, 10); _l.Children.Add(t); }
        CheckBox Sw(bool on, Action<bool> set) { var c = new CheckBox { IsChecked = on }; c.SetResourceReference(StyleProperty, "Switch"); c.Click += (s, e) => { set(c.IsChecked == true); Store.SaveSettings(); }; return c; }
        static int _group;
        UIElement Choice<T>(T now, Action<T> set, params (string text, T val)[] opts)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal }; var g = "g" + ++_group;
            foreach (var o in opts) { var r = new RadioButton { Content = o.text, GroupName = g, IsChecked = Equals(o.val, now) }; r.SetResourceReference(StyleProperty, "Segment"); r.Click += (s, e) => { set(o.val); Store.SaveSettings(); }; p.Children.Add(r); }
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(3), Child = p }; b.SetResourceReference(Border.BackgroundProperty, "Field"); return b;
        }

        public static bool IsDefault()
        {
            try { return (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId", null) as string) == "LumenHTML"; } catch (Exception) { return false; }
        }
        public static void MakeDefault() { try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Lumen") { UseShellExecute = true }); } catch (Exception) { } }

        public override void Refresh()
        {
            var s = Store.Settings; _l.Children.Clear();
            Title("Загальне");
            var who = Profiles.Me; Row("Профіль: " + Profiles.Shown(who), who.Google ?? "Свої вкладки, закладки, історія, паролі та входи на сайти. Акаунт Google не підключено.", Ui.Button("Керувати", "Soft", () => W.Profile_Click(null, null)));
            if (IsDefault()) Row("Браузер за замовчуванням", "Посилання з інших програм відкриваються в Lumen.", Ui.Glyph("\uE73E", 18, "Accent"));
            else Row("Браузер за замовчуванням", "Відкриються налаштування Windows: виберіть Lumen і натисніть «Зробити стандартним».", Ui.Button("Зробити основним", "Primary", MakeDefault));
            Row("Відкривати вкладки з минулого разу", null, Sw(s.Restore, v => s.Restore = v));
            Title("Пошук");
            Row("Шукати в", null, Choice(Seek.Now.Id, v => { s.Engine = v; foreach (var w in MainWindow.All) w.Refresh(w.Current); }, Seek.Engines.Select(e => (e.Name, e.Id)).ToArray()));
            Row("Підказки під час набору", "Набраний текст одразу надсилається в " + Seek.Now.Name + ", щоб отримати підказки. Адреси сайтів не надсилаються. У приватному вікні підказок немає.", Sw(s.Suggest, v => s.Suggest = v));
            Title("Вкладки");
            Row("Де стоять вкладки", "Зміниться одразу, відкриті сторінки не перезавантажаться.", Choice(s.Tabs, v => { MainWindow.MoveTabs(v); Dispatcher.BeginInvoke(new Action(Refresh)); }, ("Зліва", "left"), ("Справа", "right"), ("Зверху", "top"), ("Знизу", "bottom")));
            if (s.Tabs != "top" && s.Tabs != "bottom") Row("Згорнута полиця", "Вкладки лишаються значками, сайту більше місця. Ctrl+B", Sw(s.Compact, v => { s.Compact = v; foreach (var w in MainWindow.All) w.Place(); }));
            Row("Знімок сторінки при наведенні на вкладку", null, Sw(s.Peek, v => { s.Peek = v; foreach (var w in MainWindow.All) foreach (var i in w.Shelf.Items) i.Renew(); }));
            Row("Ctrl+Tab за порядком користування", "Спершу попередня вкладка, на якій ви були, а не сусідня.", Sw(s.Recent, v => s.Recent = v));
            Title("Вигляд");
            Row("Затемнювати світлі сайти", s.DarkSkip.Count > 0 ? "Не затемнюються: " + string.Join(", ", s.DarkSkip) : "Рушій перефарбовує сайти, у яких немає темної теми. Для окремого сайту вимикається в меню сторінки.", Sw(s.DarkPages, v => { s.DarkPages = v; MainWindow.DarkAll(); }));
            Row("Тема", null, Choice(s.Theme, v => { s.Theme = v; App.ApplyTheme(); }, ("Темна", "dark"), ("Світла", "light"), ("Як у Windows", "auto")));
            Title("Пам'ять");
            Row("Присипляти вкладки", "Якщо вкладку не чіпали стільки хвилин, вона звільняє пам'ять. Закріплені вкладки, музика, завантаження й недописаний текст не засинають.", Choice(s.SleepMinutes, v => s.SleepMinutes = v, ("5", 5), ("10", 10), ("30", 30), ("Ніколи", 0)));
            Title("Захист");
            Row("Блокувати рекламу й трекери", s.AdAllow.Count > 0 ? "Вимкнено на сайтах: " + string.Join(", ", s.AdAllow) : "uBlock Origin Lite, працює на всіх сайтах. Для окремого сайту вимикається щитом в адресному рядку.", Sw(s.AdBlock, v => _ = Guard.Switch(v)));
            Row("Не давати сайтам надсилати сповіщення", "Жоден сайт навіть не питатиме.", Sw(s.NoNotify, v => s.NoNotify = v));
            var pb = Ui.Button("Показати", "Soft", () => { }); pb.Click += (a, e) => W.PermsPanel(pb); Row("Дозволи сайтів", "Кому ви дозволили камеру, мікрофон, місце чи сповіщення.", pb);
            Row("Очистити дані", "Історія, файли cookie й кеш. На сайтах доведеться увійти знову. Закладки й паролі залишаться.", Ui.Button("Очистити", "Soft", Clear));
            Title("Оновлення");
            Upd();
            var b = new StackPanel { Orientation = Orientation.Horizontal };
            if (Updater.Ready != null) b.Children.Add(Ui.Button("Що нового", "Primary", () => W.Update_Click(null, null))); else b.Children.Add(Ui.Button("Перевірити", "Soft", async () => { await Updater.Check(); if (IsVisible) Refresh(); }));
            Row("Lumen", null, b, _upd);
            Row("Перевіряти нові версії самостійно", null, Sw(s.AutoUpdate, v => s.AutoUpdate = v));
            _l.Children.Add(Ui.Note("Рекламу блокує uBlock Origin Lite, вільна програма Raymond Hill (GPL 3), github.com/uBlockOrigin/uBOL-home. Режим читання: Mozilla Readability (Apache 2.0). Шрифт Onest (OFL).", 10));
            _l.Children.Add(Ui.Note("Закладки, історія та налаштування зберігаються лише на цьому комп'ютері. Паролі зашифровано й зберігає рушій WebView2.", 10));
        }

        async void Clear()
        {
            if (!Ask.Show(W, "Очистити дані?", "Історія, файли cookie й кеш зникнуть назавжди. На сайтах доведеться увійти знову.", "Очистити", "Скасувати")) return;
            Store.History.Clear(); Store.SaveHistory(); Icons.Clear();
            var live = MainWindow.All.SelectMany(w => w.Tabs).FirstOrDefault(t => !t.Private && t.Core != null);
            bool temp = live == null;
            if (temp) { live = W.OpenTab(Urls.NewTab, false); await live.EnsureCore(); }
            if (live.Core != null) await live.Core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllSite | CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.BrowsingHistory | CoreWebView2BrowsingDataKinds.DownloadHistory);
            if (temp) W.CloseTab(live, false);
            W.ShowNotice("Дані очищено.", null, null);
        }
    }
}
