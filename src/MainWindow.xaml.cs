using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lumen
{
    public partial class MainWindow : Window
    {
        public static readonly List<MainWindow> All = new List<MainWindow>();
        static readonly List<MainWindow> _recent = new List<MainWindow>();
        static readonly List<SavedTab> _closed = new List<SavedTab>();

        public readonly bool Private;
        public readonly List<Tab> Tabs = new List<Tab>();
        public Tab Current { get; private set; }
        public IntPtr Handle { get; private set; }
        public double Scale => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

        readonly List<SavedTab> _closedPrivate = new List<SavedTab>();
        readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        ContextMenu _menu; Action _noticeAction;
        bool _full, _fullByPage, _typing, _completing; Native.RECT _before; bool _beforeMax;
        List<SavedTab> ClosedTabs => Private ? _closedPrivate : _closed;

        public MainWindow() : this(false) { }
        public MainWindow(bool isPrivate)
        {
            Private = isPrivate;
            InitializeComponent();
            Strip.Owner = this;
            ApplyTheme();
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (Private) { PrivateBadge.Visibility = Visibility.Visible; Title = "Lumen: приватне вікно"; }
            All.Add(this); _recent.Insert(0, this);
            SourceInitialized += (s, e) => { Handle = new WindowInteropHelper(this).Handle; Native.Dwm(Handle, 33, 2); PaintFrame(); };
            Activated += (s, e) => { _recent.Remove(this); _recent.Insert(0, this); };
            Deactivated += (s, e) => { SuggestPopup.IsOpen = false; if (!Ask.Open) Panel.IsOpen = false; };
            LocationChanged += (s, e) => { SuggestPopup.IsOpen = false; Panel.IsOpen = false; };
            StateChanged += (s, e) => { Fit(); Memory(Current, WindowState == WindowState.Minimized); SessionChanged(); };
            SizeChanged += (s, e) => { SuggestPopup.IsOpen = false; Panel.IsOpen = false; };
            PreviewKeyDown += Keys_Down; KeyDown += Keys_Down;
            Closing += OnClosing;
            Store.BookmarksChanged += BookmarksChanged; Downloads.Changed += DownloadsChanged; Updater.Changed += UpdaterChanged;
            DrawBar(); DownloadsChanged(); UpdaterChanged();
        }

        public static MainWindow LastActive(bool? isPrivate) => _recent.FirstOrDefault(w => isPrivate == null || w.Private == isPrivate);

        // ---------- вигляд ----------

        public void ApplyTheme()
        {
            var d = Theme.Make(Private);
            Resources.MergedDictionaries.Clear(); Resources.MergedDictionaries.Add(d);
            var a = (Color)d["AccentColor"];
            var g = new RadialGradientBrush { Center = new Point(.25, -.1), GradientOrigin = new Point(.25, -.1), RadiusX = .6, RadiusY = 1 };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(70, a.R, a.G, a.B), 0)); g.GradientStops.Add(new GradientStop(Color.FromArgb(0, a.R, a.G, a.B), 1));
            g.Freeze(); Glow.Background = g;
            foreach (var t in Tabs) if (t.Core != null) t.Core.Profile.PreferredColorScheme = Theme.Dark || Private ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            foreach (var p in _pages.Values.OfType<IPage>()) p.Refresh();
            PaintFrame();
        }

        void PaintFrame()
        {
            if (Handle == IntPtr.Zero) return;
            Native.Dwm(Handle, 20, Theme.Dark || Private ? 1 : 0);
            Native.Dwm(Handle, 34, Theme.Ref(Theme.Get(this, "Line")));
        }

        void Fit()
        {
            bool max = WindowState == WindowState.Maximized;
            double b = max && !_full ? (Native.GetSystemMetrics(32) + Native.GetSystemMetrics(92)) / SystemScale() : 0;
            Root.Margin = new Thickness(b);
            Bars.Visibility = _full ? Visibility.Collapsed : Visibility.Visible;
            Stage.Margin = _full || max ? new Thickness(0) : new Thickness(4, 0, 4, 4);
            MaxBtn.Content = max ? "\uE923" : "\uE922"; MaxBtn.ToolTip = max ? "Зменшити" : "Розгорнути";
            foreach (var v in Views.Children.OfType<WebView2>()) Round(v);
        }
        static double SystemScale() { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0; }

        void Round(WebView2 v)
        {
            if (v.Handle == IntPtr.Zero || v.ActualWidth < 1) return;
            if (_full || WindowState == WindowState.Maximized) { Native.SetWindowRgn(v.Handle, IntPtr.Zero, true); return; }
            int w = (int)Math.Round(v.ActualWidth * Scale), h = (int)Math.Round(v.ActualHeight * Scale), r = (int)(16 * Scale);
            Native.SetWindowRgn(v.Handle, Native.CreateRoundRectRgn(0, 0, w + 1, h + 1, r, r), true);
        }

        internal bool StripHas(Native.POINT p, double slack)
        {
            if (WindowState == WindowState.Minimized || !IsVisible || _full) return false;
            var a = TitleRow.PointToScreen(new Point(0, 0)); var b = TitleRow.PointToScreen(new Point(TitleRow.ActualWidth, TitleRow.ActualHeight));
            slack *= Scale;
            return p.X >= a.X - slack && p.X <= b.X + slack && p.Y >= a.Y - slack && p.Y <= b.Y + slack;
        }

        // ---------- вкладки ----------

        public Tab OpenTab(string url, bool select, Tab opener = null)
        {
            var t = new Tab(Private) { Window = this };
            int at = opener != null && Tabs.Contains(opener) ? Tabs.IndexOf(opener) + 1 : Tabs.Count;
            if (opener != null) while (at < Tabs.Count && Tabs[at].Opener == opener) at++;
            t.Opener = opener;
            at = Math.Max(at, Tabs.Count(x => x.Pinned));
            Tabs.Insert(at, t); Hook(t);
            Strip.Sync();
            if (url != null && !Urls.IsInternal(url)) t.Navigate(url); else if (url != null) t.Begin(url);
            if (select || Current == null) Select(t);
            SessionChanged();
            return t;
        }

        void Hook(Tab t) { t.Changed -= TabChanged; t.Changed += TabChanged; }
        void TabChanged(Tab t) { if (t == Current) SyncBar(); }

        public void Select(Tab t)
        {
            if (t == null || !Tabs.Contains(t)) return;
            var old = Current;
            if (old == t) return;
            CloseFind(); HideNotice();
            Current = t;
            if (old != null) { old.LastUsed = DateTime.Now; Memory(old, true); }
            t.LastUsed = DateTime.Now; Memory(t, false);
            t.Wake();
            foreach (var i in Strip.Items) i.Look();
            Refresh(t);
            FocusTab();
            SessionChanged();
        }

        static void Memory(Tab t, bool low)
        {
            try { if (t?.Core != null) t.Core.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; } catch (Exception) { }
        }

        void FocusTab()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (TabDrag.Busy || !IsActive || Current == null) return;
                if (Current.Url == Urls.NewTab) { Address.Focus(); Keyboard.Focus(Address); }
                else if (Current.View != null && !Current.Internal) Current.View.Focus();
                else Root.Focus();
            }));
        }

        /// Показати вміст вкладки: сайт або службову сторінку
        public void Refresh(Tab t)
        {
            if (t != Current) return;
            foreach (var v in Views.Children.OfType<WebView2>().ToList())
                v.Visibility = v == t.View && !t.Internal ? Visibility.Visible : Visibility.Hidden;
            if (t.Internal)
            {
                if (!_pages.TryGetValue(t.Url, out var p)) _pages[t.Url] = p = Pages.Create(t.Url, this);
                if (PageHost.Child != p)
                {
                    PageHost.Child = p;
                    p.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
                }
                (p as IPage)?.Refresh();
            }
            else PageHost.Child = null;
            _typing = false;
            SyncBar(); SyncZoom(t);
        }

        public void AddView(Tab t)
        {
            var v = t.View;
            v.SizeChanged += (s, e) => { if (Window.GetWindow(v) is MainWindow w) w.Round(v); };
            Views.Children.Add(v);
        }
        public void RemoveView(WebView2 v) => Views.Children.Remove(v);

        public void CloseTab(Tab t, bool remember = true)
        {
            int i = Tabs.IndexOf(t);
            if (i < 0) return;
            if (remember && t.Url != Urls.NewTab) { ClosedTabs.Add(new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.Pinned }); if (ClosedTabs.Count > 50) ClosedTabs.RemoveAt(0); }
            if (Tabs.Count == 1) { Close(); return; }
            Take(t, i);
            t.Close();
            SessionChanged();
        }

        void Take(Tab t, int i)
        {
            Tabs.RemoveAt(i); t.Changed -= TabChanged;
            if (Current == t)
            {
                Current = null;
                if (Tabs.Count > 0) Select(t.Opener != null && Tabs.Contains(t.Opener) ? t.Opener : Tabs[Math.Min(i, Tabs.Count - 1)]);
            }
            Strip.Sync();
        }

        public void ReopenTab()
        {
            if (ClosedTabs.Count == 0) return;
            var s = ClosedTabs[ClosedTabs.Count - 1]; ClosedTabs.RemoveAt(ClosedTabs.Count - 1);
            var t = OpenTab(s.Url, true); t.Title = s.Title;
            if (s.Pinned) Pin(t, true);
        }

        public void Pin(Tab t, bool on)
        {
            if (t.Pinned == on) return;
            Tabs.Remove(t); int pins = Tabs.Count(x => x.Pinned);
            t.Pinned = on; Tabs.Insert(pins, t);
            Strip.Sync(); SessionChanged();
        }

        public void MoveTo(Tab t, int index)
        {
            Tabs.Remove(t); Tabs.Insert(index, t); Strip.Sync();
        }

        /// Передати вкладку іншому вікну разом зі сторінкою, яка вже працює
        public void SendTab(Tab t, MainWindow to, int index)
        {
            int i = Tabs.IndexOf(t);
            if (i < 0 || to == this) return;
            var v = t.View;
            if (v != null) RemoveView(v);
            bool last = Tabs.Count == 1;
            if (last) { Tabs.Clear(); t.Changed -= TabChanged; Current = null; Strip.Sync(); } else Take(t, i);
            t.Window = to; t.Opener = null;
            int pins = to.Tabs.Count(x => x.Pinned);
            index = t.Pinned ? Math.Min(index, pins) : Math.Max(pins, Math.Min(index, to.Tabs.Count));
            to.Tabs.Insert(index, t); to.Hook(t);
            if (v != null) to.Views.Children.Add(v);
            to.Strip.Sync(); to.Select(t);
            if (last) { _merged = true; Close(); }
            SessionChanged();
        }
        bool _merged;

        public void Detach(Tab t)
        {
            if (Tabs.Count < 2) return;
            var n = new MainWindow(Private) { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left + 50, Top = Top + 50, Width = RestoreBounds.Width, Height = RestoreBounds.Height };
            n.Show(); SendTab(t, n, 0); n.Activate();
        }

        // ---------- верхня панель ----------

        void SyncBar()
        {
            var t = Current;
            if (t == null) return;
            Title = t.Title + (Private ? " (приватне)" : "") + " – Lumen";
            BackBtn.IsEnabled = t.CanBack; FwdBtn.IsEnabled = t.CanForward;
            ReloadBtn.Content = t.Loading ? "\uE711" : "\uE72C"; ReloadBtn.ToolTip = t.Loading ? "Зупинити (Esc)" : "Оновити (F5)";
            if (!Address.IsKeyboardFocused) SetAddress(Urls.Pretty(t.Url)); else if (!_typing) { SetAddress(t.Internal ? "" : t.Url); Address.SelectAll(); }
            bool http = t.Url.StartsWith("http://");
            LockIcon.Text = t.Internal ? "\uE721" : http ? "\uE7BA" : t.Url.StartsWith("https://") ? "\uE72E" : "\uE7C3";
            LockIcon.SetResourceReference(TextBlock.ForegroundProperty, http ? "Danger" : "Muted");
            LockIcon.ToolTip = http ? "З'єднання без захисту: не вводьте тут паролі й картки" : t.Url.StartsWith("https://") ? "Захищене з'єднання" : null;
            LockText.Visibility = http ? Visibility.Visible : Visibility.Collapsed;
            bool web = Urls.IsWeb(t.Url);
            StarBtn.Visibility = ShieldBtn.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
            bool star = Store.Bookmarks.Any(b => b.Url == t.Url);
            StarBtn.Content = star ? "\uE735" : "\uE734"; StarBtn.SetResourceReference(ForegroundProperty, star ? "Accent" : "Muted");
            StarBtn.ToolTip = star ? "Прибрати із закладок (Ctrl+D)" : "Додати в закладки (Ctrl+D)";
            bool on = AdBlock.OnFor(t.Url);
            ShieldIcon.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "Muted"); ShieldIcon.Opacity = on ? 1 : .6;
            ShieldCount.Text = on && t.Blocked > 0 ? t.Blocked.ToString() : ""; ShieldBtn.ToolTip = on ? "Реклама й трекери блокуються" : "Блокування на цьому сайті вимкнено";
        }

        void SetAddress(string s) { if (Address.Text == s) return; _completing = true; Address.Text = s; _completing = false; Hint(); }
        void Hint() => AddressHint.Visibility = Address.Text == "" ? Visibility.Visible : Visibility.Collapsed;

        public void SyncZoom(Tab t)
        {
            if (t != Current) return;
            double z = t.View != null && !t.Internal ? t.View.ZoomFactor : 1;
            ZoomBtn.Content = Math.Round(z * 100) + "%";
            ZoomBtn.Visibility = Math.Abs(z - 1) > .01 ? Visibility.Visible : Visibility.Collapsed;
        }

        static readonly double[] Steps = { .25, .33, .5, .67, .75, .8, .9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5 };
        public void Zoom(int dir)
        {
            var v = Current?.View;
            if (v == null || Current.Internal) return;
            v.ZoomFactor = dir == 0 ? 1 : dir > 0 ? Steps.FirstOrDefault(x => x > v.ZoomFactor + .01) is double u && u > 0 ? u : 5 : Steps.LastOrDefault(x => x < v.ZoomFactor - .01) is double d && d > 0 ? d : .25;
            SyncZoom(Current);
        }

        void BookmarksChanged() { DrawBar(); SyncBar(); }

        public void DrawBar()
        {
            Bar.Children.Clear();
            bool show = Store.Settings.ShowBar && Store.Bookmarks.Count > 0 && !Private;
            Bar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            foreach (var m in Store.Bookmarks.Take(40))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = Icons.Get(m.Url);
                if (icon != null) row.Children.Add(new Image { Source = icon, Width = 15, Height = 15, Margin = new Thickness(0, 0, 7, 0) });
                row.Children.Add(new TextBlock { Text = m.Title, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Style = (Style)FindResource("Flat"), Content = row, ToolTip = m.Title + "\n" + Urls.Pretty(m.Url), Height = 28 };
                b.Click += (s, e) => { if (Keyboard.Modifiers == ModifierKeys.Control) OpenTab(m.Url, false); else Current.Navigate(m.Url); };
                b.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) OpenTab(m.Url, false); };
                b.MouseRightButtonUp += (s, e) => ShowMenu(b, new object[] { Item("Відкрити в новій вкладці", "\uE8A7", () => OpenTab(m.Url, true)), Item("Видалити закладку", "\uE74D", () => { Store.Bookmarks.Remove(m); Store.SaveBookmarks(); }) });
                Bar.Children.Add(b);
            }
        }

        public void ToggleBookmark()
        {
            var t = Current;
            if (t == null || !Urls.IsWeb(t.Url)) return;
            if (Store.Bookmarks.RemoveAll(b => b.Url == t.Url) == 0) Store.Bookmarks.Add(new Site { Url = t.Url, Title = t.Title });
            Store.SaveBookmarks();
        }

        // ---------- адресний рядок ----------

        void Address_Down(object s, MouseButtonEventArgs e) { if (!Address.IsKeyboardFocused) { Address.Focus(); e.Handled = true; } }
        void Address_Focus(object s, KeyboardFocusChangedEventArgs e)
        {
            _typing = false;
            if (Current != null) SetAddress(Current.Internal ? "" : Current.Url);
            Address.SelectAll();
            AddressCard.SetResourceReference(Border.BorderBrushProperty, "Accent");
            AddressGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(.42, TimeSpan.FromMilliseconds(160)));
        }
        void Address_Blur(object s, KeyboardFocusChangedEventArgs e)
        {
            SuggestPopup.IsOpen = false; _typing = false;
            if (Current != null) SetAddress(Urls.Pretty(Current.Url));
            AddressCard.SetResourceReference(Border.BorderBrushProperty, "Line");
            AddressGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        }

        void Address_TextChanged(object s, TextChangedEventArgs e)
        {
            Hint();
            if (_completing || !Address.IsKeyboardFocused) return;
            _typing = true;
            var text = Address.Text;
            Current?.Prewarm();
            bool added = e.Changes.Any(c => c.AddedLength > 0) && Address.CaretIndex == text.Length;
            if (added)
            {
                var full = Urls.Complete(text);
                if (full != null && full.Length > text.Length)
                {
                    _completing = true;
                    Address.Text = text + full.Substring(text.Length);
                    Address.Select(text.Length, full.Length - text.Length);
                    _completing = false;
                }
            }
            var list = Urls.Suggest(Address.Text);
            SuggestList.ItemsSource = list; SuggestList.SelectedIndex = -1;
            SuggestPopup.IsOpen = list.Count > 0;
        }

        void Address_PreviewKeyDown(object s, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Return)
            {
                e.Handled = true;
                var pick = SuggestPopup.IsOpen ? SuggestList.SelectedItem as Suggestion : null;
                Go(pick?.Url ?? Urls.Parse(Address.Text), Keyboard.Modifiers == ModifierKeys.Alt);
            }
            else if ((key == Key.Down || key == Key.Up) && SuggestPopup.IsOpen)
            {
                int n = SuggestList.Items.Count, i = SuggestList.SelectedIndex + (key == Key.Down ? 1 : -1);
                SuggestList.SelectedIndex = i < 0 ? n - 1 : i >= n ? 0 : i;
                var x = (Suggestion)SuggestList.SelectedItem;
                _completing = true; Address.Text = x.Glyph == "\uE721" ? x.Title : x.Url; Address.CaretIndex = Address.Text.Length; _completing = false; Hint();
                e.Handled = true;
            }
            else if (key == Key.Escape)
            {
                e.Handled = true;
                if (SuggestPopup.IsOpen) { SuggestPopup.IsOpen = false; return; }
                _typing = false; FocusTab(); if (Current != null) { SetAddress(Current.Internal ? "" : Current.Url); Address.SelectAll(); }
            }
        }
        void Suggest_Click(object s, MouseButtonEventArgs e)
        {
            var x = (e.OriginalSource as FrameworkElement)?.DataContext as Suggestion ?? (e.OriginalSource as FrameworkContentElement)?.DataContext as Suggestion;
            if (x != null) Go(x.Url, false);
        }

        void Go(string url, bool newTab)
        {
            SuggestPopup.IsOpen = false; _typing = false;
            if (newTab) OpenTab(url, true);
            else if (Current != null) { Current.Navigate(url); FocusTab(); }
        }

        // ---------- пошук на сторінці ----------

        CoreWebView2Find _find; CoreWebView2 _findCore;
        public void OpenFind()
        {
            if (Current == null || Current.Internal) return;
            FindBar.Visibility = Visibility.Visible; FindText.Focus(); FindText.SelectAll();
            if (FindText.Text != "") Find();
        }
        async void Find()
        {
            var core = Current?.Core;
            if (core == null) return;
            try
            {
                if (_findCore != core) { StopFind(); _findCore = core; _find = core.Find; _find.MatchCountChanged += FindChanged; _find.ActiveMatchIndexChanged += FindChanged; }
                if (FindText.Text == "") { _find.Stop(); FindCount.Text = ""; return; }
                var o = core.Environment.CreateFindOptions();
                o.FindTerm = FindText.Text; o.SuppressDefaultFindDialog = true; o.ShouldHighlightAllMatches = true;
                await _find.StartAsync(o);
                FindChanged(null, null);
            }
            catch (Exception ex) { App.Log(ex); FindCount.Text = "Пошук недоступний"; }
        }
        void FindChanged(object s, object e)
        {
            if (_find == null || FindText.Text == "") return;
            int n = _find.MatchCount;
            FindCount.Text = n <= 0 ? "Немає збігів" : Math.Max(1, _find.ActiveMatchIndex) + " з " + n;
        }
        void StopFind()
        {
            if (_find == null) return;
            try { _find.MatchCountChanged -= FindChanged; _find.ActiveMatchIndexChanged -= FindChanged; _find.Stop(); } catch (Exception) { }
            _find = null; _findCore = null;
        }
        public void CloseFind() { if (FindBar.Visibility != Visibility.Visible) return; FindBar.Visibility = Visibility.Collapsed; FindCount.Text = ""; StopFind(); FocusTab(); }
        void Find_TextChanged(object s, TextChangedEventArgs e) { if (FindBar.Visibility == Visibility.Visible) Find(); }
        void Find_PreviewKeyDown(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Return) { FindStep(Keyboard.Modifiers != ModifierKeys.Shift); e.Handled = true; }
            else if (e.Key == Key.Escape) { CloseFind(); e.Handled = true; }
        }
        void FindStep(bool next) { try { if (_find == null) Find(); else if (next) _find.FindNext(); else _find.FindPrevious(); } catch (Exception) { } }
        void FindNext_Click(object s, RoutedEventArgs e) => FindStep(true);
        void FindPrev_Click(object s, RoutedEventArgs e) => FindStep(false);
        void FindClose_Click(object s, RoutedEventArgs e) => CloseFind();

        // ---------- повідомлення ----------

        public void ShowNotice(string text, string button, Action act)
        {
            NoticeText.Text = text; NoticeBtn.Content = button; NoticeBtn.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
            _noticeAction = act; Notice.Visibility = Visibility.Visible;
        }
        void HideNotice() { Notice.Visibility = Visibility.Collapsed; _noticeAction = null; }
        void NoticeClose_Click(object s, RoutedEventArgs e) => HideNotice();
        void Notice_Click(object s, RoutedEventArgs e) { var a = _noticeAction; HideNotice(); a?.Invoke(); }

        public void PopupBlocked(string url) => ShowNotice("Сайт хотів відкрити спливне вікно: " + (Urls.Host(url) == "" ? "без адреси" : Urls.Host(url)), "Відкрити", () => { if (Urls.IsWeb(url)) OpenTab(url, true, Current); });
        public void TabCrashed(Tab t) => ShowNotice("Сторінка перестала відповідати.", "Відкрити знову", () => t.Reload());
        public void EngineFailed(Exception ex)
        {
            App.Log(ex);
            bool none = ex is WebView2RuntimeNotFoundException;
            ShowNotice(none ? "У Windows немає компонента WebView2, без нього сайти не відкриються." : "Не вдалося запустити рушій браузера. " + ex.Message, none ? "Завантажити компонент" : "Спробувати ще раз", () =>
            {
                if (none) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
                else Current?.Reload();
            });
        }
        public void ViewFocused() { SuggestPopup.IsOpen = false; Panel.IsOpen = false; if (_menu != null) _menu.IsOpen = false; }

        // ---------- меню ----------

        public MenuItem Item(string text, string glyph, Action act, string keys = null, bool enabled = true)
        {
            var i = new MenuItem { Header = text, Tag = glyph, InputGestureText = keys ?? "", IsEnabled = enabled };
            i.Click += (s, e) => Dispatcher.BeginInvoke(act);
            return i;
        }
        public void ShowMenu(UIElement target, IEnumerable<object> items, bool atMouse = true)
        {
            var m = new ContextMenu { PlacementTarget = target, Placement = atMouse ? PlacementMode.MousePoint : PlacementMode.Bottom };
            m.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]);
            foreach (var i in items) m.Items.Add(i);
            _menu = m; m.IsOpen = true;
        }

        public void TabMenu(Tab t, UIElement at)
        {
            var host = Urls.Host(t.Url);
            var l = new List<object>
            {
                Item("Нова вкладка поруч", "\uE710", () => OpenTab(Urls.NewTab, true, t)),
                Item("Дублювати", "\uE8C8", () => OpenTab(t.Url, true, t)),
                Item(t.Pinned ? "Відкріпити" : "Закріпити", t.Pinned ? "\uE77A" : "\uE718", () => Pin(t, !t.Pinned)),
                Item(t.Muted ? "Увімкнути звук" : "Вимкнути звук", t.Muted ? "\uE767" : "\uE74F", t.ToggleMute, null, !t.Internal),
                new Separator(),
                Item("Відкрити в окремому вікні", "\uE8A7", () => Detach(t), null, Tabs.Count > 1),
            };
            foreach (var w in All.Where(w => w != this && w.Private == Private).Take(4))
                l.Add(Item("Перенести до вікна «" + Short(w.Current?.Title ?? "Lumen") + "»", "\uE8AB", () => { SendTab(t, w, w.Tabs.Count); w.Activate(); }));
            l.Add(new Separator());
            if (host != "")
            {
                bool never = Store.Settings.NoSleep.Contains(host);
                l.Add(Item("Приспати зараз", "\uE708", () => _ = t.Sleep(true), null, !t.Selected && t.View != null));
                l.Add(Item(never ? "Дозволити сайту засинати" : "Не присипляти " + Short(host), "\uE7BA", () => { if (!Store.Settings.NoSleep.Remove(host)) Store.Settings.NoSleep.Add(host); Store.SaveSettings(); }));
                l.Add(new Separator());
            }
            l.Add(Item("Закрити інші вкладки", "\uE8BB", () => { foreach (var x in Tabs.Where(x => x != t && !x.Pinned).ToList()) CloseTab(x); }, null, Tabs.Any(x => x != t && !x.Pinned)));
            l.Add(Item("Повернути закриту", "\uE7A7", ReopenTab, "Ctrl+Shift+T", ClosedTabs.Count > 0));
            l.Add(Item("Закрити", "\uE711", () => CloseTab(t), "Ctrl+W"));
            ShowMenu(at, l);
        }
        static string Short(string s) => s.Length > 26 ? s.Substring(0, 25) + "…" : s;

        public async Task MainMenu()
        {
            long mb = await Engine.MemoryMb();
            int asleep = All.Sum(w => w.Tabs.Count(t => t.Asleep));
            ShowMenu(MenuBtn, new object[]
            {
                Item("Нова вкладка", "\uE710", () => OpenTab(Urls.NewTab, true), "Ctrl+T"),
                Item("Нове вікно", "\uE78B", () => NewWindow(false), "Ctrl+N"),
                Item("Нове приватне вікно", "\uED1A", () => NewWindow(true), "Ctrl+Shift+N"),
                new Separator(),
                Item("Закладки", "\uE734", () => OpenPage(Urls.Bookmarks), "Ctrl+Shift+O"),
                Item("Історія", "\uE81C", () => OpenPage(Urls.History), "Ctrl+H"),
                Item("Завантаження", "\uE896", () => OpenPage(Urls.Downloads), "Ctrl+J"),
                new Separator(),
                Item("Знайти на сторінці", "\uE721", OpenFind, "Ctrl+F", !Current.Internal),
                Item("Друк", "\uE749", () => Current.Core?.ShowPrintUI(), "Ctrl+P", !Current.Internal),
                Item("На весь екран", "\uE740", () => SetFullScreen(!_full, false), "F11"),
                new Separator(),
                Item("Приспати всі інші вкладки", "\uE708", SleepOthers, null, All.Any(w => w.Tabs.Any(t => !t.Selected && t.View != null))),
                Item("Пам'ять: " + mb + " МБ" + (asleep > 0 ? " · спить вкладок: " + asleep : ""), "\uE9D9", () => OpenPage(Urls.Load), "Shift+Esc"),
                new Separator(),
                Item("Налаштування", "\uE713", () => OpenPage(Urls.Settings)),
                Item("Вийти", "\uE7E8", () => App.Quit()),
            }, false);
        }
        public async void SleepOthers() { foreach (var t in All.SelectMany(w => w.Tabs).Where(t => !t.Selected).ToList()) await t.Sleep(); }

        public static MainWindow NewWindow(bool isPrivate) { var w = new MainWindow(isPrivate); w.Show(); w.OpenTab(Urls.NewTab, true); w.Activate(); return w; }

        public void OpenPage(string url)
        {
            var t = Tabs.FirstOrDefault(x => x.Url == url);
            if (t != null) { Select(t); Refresh(t); return; }
            if (Current != null && Current.Url == Urls.NewTab && Current.View == null) Current.Navigate(url); else OpenTab(url, true);
        }

        // ---------- панелі під кнопками ----------

        public void ShowPanel(UIElement target, UIElement body, double width = 380)
        {
            PanelBody.Child = body; PanelBody.Width = width;
            Panel.PlacementTarget = target; Panel.HorizontalOffset = -width + 40; Panel.IsOpen = true;
            PanelBody.Focus(); Keyboard.Focus(PanelBody);
        }
        void Toggle(UIElement target, Func<UIElement> make, double width = 380) { if (Panel.IsOpen && Panel.PlacementTarget == target) Panel.IsOpen = false; else ShowPanel(target, make(), width); }

        void Shield_Click(object s, RoutedEventArgs e) => Toggle(ShieldBtn, () =>
        {
            var t = Current; bool on = AdBlock.OnFor(t.Url);
            var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, IsEnabled = Store.Settings.AdBlock };
            sw.Click += (a, b) => { AdBlock.Toggle(t.Url); Panel.IsOpen = false; SyncBar(); t.Reload(); };
            var row = new DockPanel(); DockPanel.SetDock(sw, Dock.Right); row.Children.Add(sw);
            row.Children.Add(Ui.Text("Блокувати рекламу й трекери", 15, true));
            var p = new StackPanel(); p.Children.Add(row);
            p.Children.Add(Ui.Note(Urls.Host(t.Url)));
            p.Children.Add(Ui.Note(!Store.Settings.AdBlock ? "Блокування вимкнено для всіх сайтів у налаштуваннях." : on ? "Заблоковано на цій сторінці: " + t.Blocked + ". Якщо сайт працює дивно, вимкніть перемикач." : "На цьому сайті нічого не блокується.", 8));
            return p;
        });

        public void DownloadStarted() { DownBtn.Visibility = Visibility.Visible; Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!Panel.IsOpen && IsActive) Down_Click(null, null); })); }
        void Down_Click(object s, RoutedEventArgs e) => Toggle(DownBtn, () =>
        {
            var p = new DockPanel { MaxHeight = 420 };
            var all = new Button { Style = (Style)FindResource("Flat"), Content = "Усі завантаження", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 8, 0, -8) };
            all.Click += (a, b) => { Panel.IsOpen = false; OpenPage(Urls.Downloads); };
            DockPanel.SetDock(all, Dock.Bottom); p.Children.Add(all);
            p.Children.Add(new DownloadsView(Private, 5));
            return p;
        }, 420);
        void DownloadsChanged()
        {
            var l = Downloads.For(Private);
            if (l.Any(x => x.Active)) DownBtn.Visibility = Visibility.Visible;
            DownDot.Visibility = l.Any(x => x.Active) ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdaterChanged()
        {
            UpdateBtn.Visibility = Updater.Ready != null ? Visibility.Visible : Visibility.Collapsed;
            if (Panel.IsOpen && Panel.PlacementTarget == UpdateBtn) PanelBody.Child = Updater.Card(this);
        }
        public void Update_Click(object s, RoutedEventArgs e) => Toggle(UpdateBtn, () => Updater.Card(this), 420);

        // ---------- кнопки ----------

        void Back_Click(object s, RoutedEventArgs e) => Current?.Back();
        void Fwd_Click(object s, RoutedEventArgs e) => Current?.Forward();
        void Reload_Click(object s, RoutedEventArgs e) { if (Current?.Loading == true) Current.Stop(); else Current?.Reload(); }
        void Star_Click(object s, RoutedEventArgs e) => ToggleBookmark();
        void Zoom_Click(object s, RoutedEventArgs e) => Zoom(0);
        async void Menu_Click(object s, RoutedEventArgs e) => await MainMenu();
        void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void Close_Click(object s, RoutedEventArgs e) => Close();

        // ---------- на весь екран ----------

        public bool IsFull => _full;
        public void SetFullScreen(bool on, bool byPage)
        {
            if (on == _full) { if (on && byPage) _fullByPage = true; return; }
            if (!on && byPage && !_fullByPage) return;      // відкрито через F11, відео лише згорнулося
            var chrome = WindowChrome.GetWindowChrome(this);
            if (on)
            {
                _beforeMax = WindowState == WindowState.Maximized; _fullByPage = byPage;
                if (_beforeMax) WindowState = WindowState.Normal;
                Native.GetWindowRect(Handle, out _before);
                _full = true;
                WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = chrome.GlassFrameThickness, UseAeroCaptionButtons = false });
                ResizeMode = ResizeMode.CanMinimize;
                Native.Dwm(Handle, 33, 1);
                var i = new Native.MONITORINFO { Size = 40 }; Native.GetMonitorInfo(Native.MonitorFromWindow(Handle, 2), ref i);
                Fit();
                Native.SetWindowPos(Handle, IntPtr.Zero, i.Monitor.L, i.Monitor.T, i.Monitor.R - i.Monitor.L, i.Monitor.B - i.Monitor.T, Native.FRAMECHANGED);
            }
            else
            {
                _full = false; _fullByPage = false;
                if (Current?.Core?.ContainsFullScreenElement == true) _ = Current.Core.ExecuteScriptAsync("document.exitFullscreen()");
                ResizeMode = ResizeMode.CanResize;
                WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 42, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
                Native.Dwm(Handle, 33, 2);
                Native.SetWindowPos(Handle, IntPtr.Zero, _before.L, _before.T, _before.R - _before.L, _before.B - _before.T, Native.NOZORDER | Native.FRAMECHANGED);
                if (_beforeMax) WindowState = WindowState.Maximized;
                Fit();
            }
        }

        // ---------- клавіші ----------

        void Keys_Down(object s, KeyEventArgs e)
        {
            if (e.Handled) return;
            var act = Shortcut(e.Key == Key.System ? e.SystemKey : e.Key);
            if (act == null) return;
            e.Handled = true;
            Dispatcher.BeginInvoke(act);
        }

        Action Shortcut(Key k)
        {
            bool c = Native.Down(0x11) || Keyboard.Modifiers.HasFlag(ModifierKeys.Control), sh = Native.Down(0x10), alt = Native.Down(0x12);
            if (alt && !c)
            {
                if (k == Key.Left) return () => Current?.Back();
                if (k == Key.Right) return () => Current?.Forward();
                if (k == Key.Home) return () => Current?.Navigate(Urls.NewTab);
                if (k == Key.D) return FocusAddress;
                return null;
            }
            if (c && alt) return null;      // AltGr
            if (!c)
            {
                if (k == Key.F5) return () => Current?.Reload(sh);
                if (k == Key.F11) return () => SetFullScreen(!_full, false);
                if (k == Key.F6) return FocusAddress;
                if (k == Key.Escape && sh) return () => OpenPage(Urls.Load);
                if (k == Key.F3) return () => { if (FindBar.Visibility == Visibility.Visible) FindStep(!sh); else OpenFind(); };
                if (k == Key.Escape && Panel.IsOpen) return () => Panel.IsOpen = false;
                if (k == Key.Escape && FindBar.Visibility == Visibility.Visible && !Address.IsKeyboardFocused) return CloseFind;
                return null;
            }
            switch (k)
            {
                case Key.T: return sh ? ReopenTab : new Action(() => OpenTab(Urls.NewTab, true));
                case Key.W: case Key.F4: return sh ? new Action(Close) : () => CloseTab(Current);
                case Key.L: return FocusAddress;
                case Key.F: return OpenFind;
                case Key.R: return () => Current?.Reload(sh);
                case Key.F5: return () => Current?.Reload(true);
                case Key.D: return ToggleBookmark;
                case Key.H: return () => OpenPage(Urls.History);
                case Key.J: return () => OpenPage(Urls.Downloads);
                case Key.O: return sh ? new Action(() => OpenPage(Urls.Bookmarks)) : null;
                case Key.N: return () => NewWindow(sh);
                case Key.B: return sh ? new Action(() => { Store.Settings.ShowBar = !Store.Settings.ShowBar; Store.SaveSettings(); foreach (var w in All) w.DrawBar(); }) : null;
                case Key.Tab: return () => Step(sh ? -1 : 1);
                case Key.PageDown: return () => Step(1);
                case Key.PageUp: return () => Step(-1);
                case Key.OemPlus: case Key.Add: return () => Zoom(1);
                case Key.OemMinus: case Key.Subtract: return () => Zoom(-1);
                case Key.D0: case Key.NumPad0: return () => Zoom(0);
            }
            if (k >= Key.D1 && k <= Key.D9) { int n = k - Key.D1; return () => Select(n == 8 ? Tabs.Last() : Tabs.ElementAtOrDefault(n)); }
            return null;
        }
        void Step(int d) => Select(Tabs[(Tabs.IndexOf(Current) + d + Tabs.Count) % Tabs.Count]);
        public void FocusAddress() { if (_full) SetFullScreen(false, false); Address.Focus(); Keyboard.Focus(Address); Address.SelectAll(); }

        // ---------- сеанс і закриття ----------

        public void SessionChanged() { if (!Private && !App.Quitting && !_restoring) { CaptureSession(); Store.SaveSession(); } }

        static bool _restoring;
        public static void CaptureSession()
        {
            var l = All.Where(w => !w.Private && w.Tabs.Count > 0).ToList();
            if (l.Count == 0) return;
            Store.Session = l.Select(w =>
            {
                var b = w.WindowState == WindowState.Normal && !w._full ? new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight) : w.RestoreBounds;
                if (b.IsEmpty || double.IsNaN(b.X)) b = new Rect(80, 60, 1240, 800);
                return new SavedWindow { Tabs = w.Tabs.Select(t => new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.Pinned }).ToList(), Active = Math.Max(0, w.Tabs.IndexOf(w.Current)), X = b.X, Y = b.Y, W = b.Width, H = b.Height, Max = w._full ? w._beforeMax : w.WindowState == WindowState.Maximized };
            }).ToList();
        }

        public void Restore(SavedWindow s)
        {
            _restoring = true;
            try
            {
                double vx = SystemParameters.VirtualScreenLeft, vy = SystemParameters.VirtualScreenTop, vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
                if (s.W >= MinWidth && s.H >= MinHeight && s.X + 100 < vx + vw && s.X + s.W > vx + 100 && s.Y + 60 < vy + vh && s.Y >= vy - 20)
                { WindowStartupLocation = WindowStartupLocation.Manual; Left = s.X; Top = s.Y; Width = s.W; Height = s.H; }
                foreach (var x in s.Tabs) { var t = new Tab(false) { Window = this }; t.Restore(x); Tabs.Add(t); Hook(t); }
                Strip.Sync(); Show();
                if (s.Max) WindowState = WindowState.Maximized;
                var a = Tabs[Math.Max(0, Math.Min(s.Active, Tabs.Count - 1))];
                Select(a);        // решта вкладок спить, доки їх не відкрити
            }
            finally { _restoring = false; }
        }

        void OnClosing(object s, System.ComponentModel.CancelEventArgs e)
        {
            bool last = All.Count == 1;
            if (last && !App.Quitting && !_merged && Downloads.Any && !Ask.Show(this, "Завантаження ще триває", "Якщо закрити браузер, файл не довантажиться.", "Закрити", "Зачекати")) { e.Cancel = true; return; }
            if (!App.Quitting && !Private && All.Count(w => !w.Private) == 1 && !_merged) { CaptureSession(); Store.SaveSession(); }
            else if (!Private && !App.Quitting && !_merged) foreach (var t in Tabs.Where(t => t.Url != Urls.NewTab)) _closed.Add(new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.Pinned });
            All.Remove(this); _recent.Remove(this);
            Store.BookmarksChanged -= BookmarksChanged; Downloads.Changed -= DownloadsChanged; Updater.Changed -= UpdaterChanged;
            StopFind();
            foreach (var t in Tabs.ToList()) t.Close();
            Tabs.Clear();
            if (Private && !All.Any(w => w.Private)) Downloads.Hidden.Clear();
            if (App.Quitting) return;
            if (All.Count == 0) App.Finish();
            else if (!Private && All.Any(w => !w.Private)) { CaptureSession(); Store.SaveSession(); }
        }
    }
}
