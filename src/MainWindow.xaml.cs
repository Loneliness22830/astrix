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
        public readonly List<TabGroup> Groups = new List<TabGroup>();
        public Tab Current { get; private set; }
        public IntPtr Handle { get; private set; }
        public double Scale => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

        readonly List<SavedTab> _closedPrivate = new List<SavedTab>();
        readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        ContextMenu _menu; Action _noticeAction;
        bool _full, _fullByPage; Native.RECT _before; bool _beforeMax;
        List<SavedTab> ClosedTabs => Private ? _closedPrivate : _closed;

        public MainWindow() : this(false) { }
        public MainWindow(bool isPrivate)
        {
            Private = isPrivate;
            InitializeComponent();
            Shelf.Owner = this; Root.Focusable = true; Root.FocusVisualStyle = null;
            ApplyTheme();
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (Private) { PrivateBadge.Visibility = Visibility.Visible; Title = "Lumen: приватне вікно"; }
            All.Add(this); _recent.Insert(0, this);
            SourceInitialized += (s, e) => { Handle = new WindowInteropHelper(this).Handle; Native.Dwm(Handle, 33, 2); PaintFrame(); };
            Activated += (s, e) => { _recent.Remove(this); _recent.Insert(0, this); Profiles.Touch(); };
            Deactivated += (s, e) => { SuggestPopup.IsOpen = false; if (!Ask.Open) Panel.IsOpen = false; PeekOut(); };
            LocationChanged += (s, e) => SuggestPopup.IsOpen = Panel.IsOpen = ToastPopup.IsOpen = PeekPopup.IsOpen = false;
            StateChanged += (s, e) => { Fit(); Memory(Current, WindowState == WindowState.Minimized); SessionChanged(); };
            SizeChanged += (s, e) => { SuggestPopup.IsOpen = Panel.IsOpen = ToastPopup.IsOpen = PeekPopup.IsOpen = false; Thin(); };
            PreviewKeyDown += Keys_Down; KeyDown += Keys_Down;
            Closing += OnClosing;
            Store.BookmarksChanged += SyncBar; Downloads.Changed += DownloadsChanged; Updater.Changed += UpdaterChanged;
            InitAddress(); InitTabs(); Place(); DownloadsChanged(); UpdaterChanged(); StartScale();
            Profiles.Changed += ProfileChanged; ShowProfile();
        }

        public static MainWindow LastActive(bool? isPrivate) => _recent.FirstOrDefault(w => isPrivate == null || w.Private == isPrivate);

        // ---------- вигляд ----------

        public void ApplyTheme()
        {
            var d = Theme.Make(Private);
            Resources.MergedDictionaries.Clear(); Resources.MergedDictionaries.Add(d);
            var a = (Color)d["AccentColor"];
            var g = new RadialGradientBrush();
            g.GradientStops.Add(new GradientStop(Color.FromArgb(Theme.Dark || Private ? (byte)62 : (byte)48, a.R, a.G, a.B), 0)); g.GradientStops.Add(new GradientStop(Color.FromArgb(0, a.R, a.G, a.B), 1));
            g.Freeze(); Glow.Background = g; foreach (var i in Shelf.Items) i.Look();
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
            Place();
            MaxBtn.Content = max ? "\uE923" : "\uE922"; MaxBtn.ToolTip = max ? "Зменшити" : "Розгорнути";
            foreach (var v in Views.Children.OfType<WebView2>()) Round(v);
        }
        static double SystemScale() { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0; }

        void Round(WebView2 v)
        {
            if (v.Handle == IntPtr.Zero || v.ActualWidth < 1) return;
            if (_full) { Native.SetWindowRgn(v.Handle, IntPtr.Zero, true); return; }
            int w = (int)Math.Round(v.ActualWidth * Scale), h = (int)Math.Round(v.ActualHeight * Scale), r = (int)(24 * Scale);
            Native.SetWindowRgn(v.Handle, Native.CreateRoundRectRgn(0, 0, w + 1, h + 1, r, r), true);
        }

        internal bool ShelfHas(Native.POINT p, double slack)
        {
            if (WindowState == WindowState.Minimized || !IsVisible || _full) return false;
            FrameworkElement zone = Mode == "top" ? TopRow : Mode == "bottom" ? BottomRow : Side;
            var a = zone.PointToScreen(new Point(0, 0)); var b = zone.PointToScreen(new Point(zone.ActualWidth, zone.ActualHeight));
            slack *= Scale;
            return p.X >= a.X - slack && p.X <= b.X + slack && p.Y >= a.Y - slack && p.Y <= b.Y + slack;
        }

        // ---------- полиця ----------

        /// Де стоять вкладки: left, right, top, bottom
        static string Mode => Store.Settings.Tabs == "right" || Store.Settings.Tabs == "top" || Store.Settings.Tabs == "bottom" ? Store.Settings.Tabs : "left";
        static bool Flat => Mode == "top" || Mode == "bottom";
        double SideWidth => Store.Settings.Compact ? 72 : Math.Max(220, Math.Min(420, Store.Settings.Side));
        string _built;

        static void Put(FrameworkElement e, Panel to, Dock? dock = null)
        {
            if (e.Parent is Panel p) p.Children.Remove(e); else if (e.Parent is ContentControl c) c.Content = null;
            if (dock != null) DockPanel.SetDock(e, dock.Value);
            to.Children.Add(e);
        }

        /// Збирає вікно під вибране розташування вкладок. Самі частини ті самі, міняються лише місця.
        void Build()
        {
            bool small = Store.Settings.Compact && !Flat; var key = Mode + small;
            if (_built == key) return;
            _built = key;
            foreach (var x in new FrameworkElement[] { MenuBtn, Wordmark, FoldBtn, LoadBtn, FootBtns, GearBtn, ProfileBtn, FootRow, NavBtns, AddressBox, Shelf, ShelfScroll, Tools }) if (x.Parent is Panel p) p.Children.Remove(x); else if (x.Parent is ContentControl c) c.Content = null;
            Shelf.Flat = Flat; Shelf.VerticalAlignment = Flat ? VerticalAlignment.Center : VerticalAlignment.Top;
            if (Flat)
            {
                Put(MenuBtn, Mode == "top" ? (Panel)TopRow : Tools, Dock.Left); Put(ProfileBtn, Tools, Dock.Left); Put(GearBtn, Tools, Dock.Left);
                Put(FootBtns, Tools, Dock.Right); Put(LoadBtn, Tools, Dock.Right);
                if (Mode == "top") { TopRow.Children.Remove(TopFill); TopRow.Children.Add(TopFill); Put(Shelf, TopFill); } else Put(Shelf, BottomRow);
            }
            else
            {
                Put(MenuBtn, NavRow, Dock.Left);
                if (!small) { Put(Wordmark, NavRow, Dock.Left); Put(FoldBtn, NavRow, Dock.Right); Put(LoadBtn, Foot); Put(FootBtns, FootRow, Dock.Right); Put(GearBtn, FootRow, Dock.Right); Put(ProfileBtn, FootRow); Put(FootRow, Foot); }
                else { Put(FoldBtn, Foot); Put(FootBtns, Foot); Put(GearBtn, Foot); Put(ProfileBtn, Foot); }
                ShelfScroll.Content = Shelf; Put(ShelfScroll, Side);
            }
            Put(NavBtns, Tools, Dock.Left); Put(AddressBox, Tools);
            if (Mode == "top") { Put(Tools, Root); Grid.SetRow(Tools, 1); Grid.SetColumnSpan(Tools, 3); Tools.Margin = new Thickness(8, 2, 8, 8); }
            else { Put(Tools, TopFill); Tools.Margin = new Thickness(Mode == "left" ? 0 : 8, 0, 2, 0); }
            ProfileName.Visibility = Flat || small ? Visibility.Collapsed : Visibility.Visible; MemTrack.Width = Flat ? 96 : 140;
            AddressBox.Margin = new Thickness(8, 0, Mode == "top" ? 8 : 40, 0); Thin();
            foreach (var b in new[] { GearBtn, FoldBtn, ProfileBtn }) b.HorizontalAlignment = small ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        }

        public void Place()
        {
            Build();
            bool flat = Flat, right = Mode == "right", c = Store.Settings.Compact && !flat; var on = _full ? Visibility.Collapsed : Visibility.Visible; var off = Visibility.Collapsed;
            LeftCol.Width = new GridLength(_full || flat || right ? 0 : SideWidth); RightCol.Width = new GridLength(!_full && right ? SideWidth : 0);
            Side.Visibility = SideGrip.Visibility = flat ? off : on; TopRow.Visibility = Bars.Visibility = on; BottomRow.Visibility = Mode == "bottom" ? on : off; Tools.Visibility = on;
            Grid.SetColumn(Side, right ? 2 : 0); Grid.SetRow(Side, right ? 1 : 0); Grid.SetRowSpan(Side, right ? 4 : 5);
            Grid.SetColumn(SideGrip, right ? 2 : 0); SideGrip.HorizontalAlignment = right ? HorizontalAlignment.Left : HorizontalAlignment.Right; SideGrip.Margin = new Thickness(right ? -3 : 0, 44, right ? 0 : -3, 10);
            Grid.SetColumn(TopRow, flat || right ? 0 : 1); Grid.SetColumnSpan(TopRow, flat ? 3 : right ? 3 : 1); TopRow.Height = Mode == "top" ? 44 : 52;
            Bars.Margin = new Thickness(flat || right ? 10 : 0, 0, right ? 2 : 10, 0);
            Stage.Margin = _full ? new Thickness(0) : new Thickness(flat || right ? 10 : 0, 0, right ? 2 : 10, Mode == "bottom" ? 8 : 10);
            Glow.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left; Glow.VerticalAlignment = Mode == "top" ? VerticalAlignment.Top : Mode == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center; Glow.Margin = flat ? new Thickness(120, -330, 0, -330) : right ? new Thickness(0, 0, -240, 0) : new Thickness(-240, 0, 0, 0);

            Shelf.Compact = c;
            Side.Margin = new Thickness(c ? 10 : right ? 8 : 12, right ? 0 : 8, c ? 10 : right ? 12 : 8, 10);
            FootBtns.Orientation = c ? Orientation.Vertical : Orientation.Horizontal; FootBtns.HorizontalAlignment = c ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            MenuBtn.HorizontalAlignment = HorizontalAlignment.Left; MenuBtn.Margin = new Thickness(c ? 7 : Mode == "top" ? 8 : 0, 0, flat ? 4 : 0, 0); NavRow.Margin = new Thickness(0, 0, 0, 12);
            FoldBtn.Content = c != right ? "\uE76C" : "\uE76B"; FoldBtn.ToolTip = c ? "Розгорнути полицю (Ctrl+B)" : "Згорнути полицю (Ctrl+B)";
            var chrome = WindowChrome.GetWindowChrome(this); double cap = _full ? 0 : TopRow.Height;
            if (chrome == null || chrome.CaptionHeight != cap || chrome.IsFrozen) WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = cap, ResizeBorderThickness = new Thickness(_full ? 0 : 6), GlassFrameThickness = new Thickness(1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            Shelf.Layout(false); foreach (var i in Shelf.Items) i.Look();
        }
        public static void MoveTabs(string where) { Store.Settings.Tabs = where; Store.SaveSettings(); foreach (var w in All) { w.Panel.IsOpen = false; w.Place(); } }
        public static void ToggleFold() { if (Flat) return; Store.Settings.Compact = !Store.Settings.Compact; Store.SaveSettings(); foreach (var w in All) w.Place(); }
        void Fold_Click(object s, RoutedEventArgs e) => ToggleFold();
        void Side_Drag(object s, DragDeltaEventArgs e)
        {
            double w = Mode == "right" ? RightCol.ActualWidth - e.HorizontalChange : LeftCol.ActualWidth + e.HorizontalChange;
            if (w < 150 != Store.Settings.Compact) ToggleFold();
            if (!Store.Settings.Compact) { Store.Settings.Side = Math.Max(220, Math.Min(420, w)); (Mode == "right" ? RightCol : LeftCol).Width = new GridLength(SideWidth); }
        }
        void Side_Done(object s, DragCompletedEventArgs e) { Store.SaveSettings(); foreach (var w in All) if (w != this) w.Place(); }

        void StartScale()
        {
            // Вагу вкладок міряємо рідко й лише коли на вікно дивляться
            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += async (s, e) => { t.Interval = TimeSpan.FromSeconds(8); if (IsActive && !_full && (Flat || !Store.Settings.Compact)) await Weigh(); };
            t.Start(); Closed += (s, e) => t.Stop();
        }
        public async Task Weigh()
        {
            long mb = await Engine.Weigh(); int asleep = All.Sum(w => w.Tabs.Count(t => t.Asleep));
            MemText.Text = "Пам'ять: " + mb + " МБ" + (asleep > 0 ? ", спить: " + asleep : "");
            MemBar.BeginAnimation(WidthProperty, new DoubleAnimation(Math.Min(140, mb / 2000.0 * 140), TimeSpan.FromMilliseconds(400)));
        }

        // ---------- вкладки ----------

        public Tab OpenTab(string url, bool select, Tab opener = null)
        {
            var t = new Tab(Private) { Window = this };
            int at = opener != null && Tabs.Contains(opener) ? Tabs.IndexOf(opener) + 1 : Tabs.Count;
            if (opener != null) while (at < Tabs.Count && Tabs[at].Opener == opener) at++;
            t.Opener = opener; if (opener != null && !opener.Pinned) t.Group = opener.Group;
            at = Math.Max(at, Tabs.Count(x => x.Pinned));
            Tabs.Insert(at, t); Hook(t); Arrange();
            Shelf.Sync();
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
            CloseFind(); HideNotice(); PeekOut();
            Current = t; t.SyncZoom(true);
            if (old != null) { old.LastUsed = DateTime.Now; Memory(old, true); }
            t.LastUsed = DateTime.Now; Memory(t, false);
            t.Wake(); if (t.View != null && !t.Loading) t.SnapSoon();
            if (t.Group?.Collapsed == true || old?.Group?.Collapsed == true) Shelf.Layout(true);
            foreach (var i in Shelf.Items) i.Look();
            Shelf.Of(t)?.BringIntoView();
            Refresh(t);
            FocusTab();
            SessionChanged();
        }

        static void Memory(Tab t, bool low)
        {
            try { if (t?.Core != null) t.Core.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; } catch (Exception) { }
        }

        public void FocusTab()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (TabDrag.Busy || !IsActive || Current == null || Palette.Now != null) return;
                if (Current.Url == Urls.NewTab && _pages.TryGetValue(Urls.NewTab, out var p) && p is NewTabPage n) n.FocusInput();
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
            SyncBar(); SyncZoom(t);
        }

        public void AddView(Tab t)
        {
            var v = t.View;
            v.SizeChanged += (s, e) => { if (Window.GetWindow(v) is MainWindow w) w.Round(v); };
            Views.Children.Add(v);
        }
        public void RemoveView(WebView2 v)
        {
            // Клавіші не мають губитися, поки фокус переходить від закритої сторінки до наступної
            if (v.IsKeyboardFocusWithin && IsActive) { Root.Focus(); FocusTab(); }
            Views.Children.Remove(v);
        }

        public void CloseTab(Tab t, bool remember = true, int batch = 0)
        {
            int i = Tabs.IndexOf(t);
            if (i < 0) return;
            if (remember && t.Url != Urls.NewTab) { ClosedTabs.Add(new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.Pinned, Name = t.Name, Group = t.Group?.Name, Color = t.Group?.Color ?? 0, At = i, Batch = batch }); if (ClosedTabs.Count > 100) ClosedTabs.RemoveAt(0); }
            if (Tabs.Count == 1) { Close(); return; }
            Take(t, i);
            t.Close();
            SessionChanged();
        }

        void Take(Tab t, int i)
        {
            Tabs.RemoveAt(i); t.Changed -= TabChanged; Arrange();
            if (Current == t)
            {
                Current = null;
                if (Tabs.Count > 0) Select(t.Opener != null && Tabs.Contains(t.Opener) ? t.Opener : Tabs[Math.Min(i, Tabs.Count - 1)]);
            }
            Shelf.Sync();
        }

        public void Pin(Tab t, bool on)
        {
            if (t.Pinned == on) return;
            Tabs.Remove(t); int pins = Tabs.Count(x => x.Pinned);
            t.Pinned = on; t.Group = null; Tabs.Insert(pins, t); Arrange();
            Shelf.Sync(); SessionChanged();
        }

        public void MoveTo(Tab t, int index, TabGroup g) { Tabs.Remove(t); t.Group = g; Tabs.Insert(index, t); Arrange(); Shelf.Sync(); }
        /// Поставити перед вкладкою before (або в кінець групи g)
        public void MoveTo(Tab t, Tab before, TabGroup g)
        {
            Tabs.Remove(t); t.Group = g;
            if (before != null && Tabs.Contains(before)) Tabs.Insert(Tabs.IndexOf(before), t); else Tabs.Add(t);
            Arrange(); Shelf.Sync();
        }

        /// Порядок на полиці: закріплені, без групи, потім групи
        void Arrange()
        {
            Groups.RemoveAll(g => Tabs.All(t => t.Group != g));
            foreach (var t in Tabs) if (t.Pinned || t.Group != null && !Groups.Contains(t.Group)) t.Group = null;
            var l = Tabs.OrderBy(t => t.Pinned ? -2 : t.Group == null ? -1 : Groups.IndexOf(t.Group)).ToList();
            Tabs.Clear(); Tabs.AddRange(l);
        }
        public void GroupsChanged() { Arrange(); Shelf.Sync(); SessionChanged(); }

        public TabGroup NewGroup(Tab t, string name)
        {
            var g = new TabGroup { Name = name, Color = Enumerable.Range(0, TabGroup.Paints.Length).OrderBy(c => Groups.Count(x => x.Color == c)).First() }; Groups.Add(g); t.Pinned = false; t.Group = g; GroupsChanged(); return g;
        }
        void AskGroup(Tab t) { var r = Ask.Fields(this, "Нова група", "Створити", ("Назва, наприклад «Навчання»", "")); if (r != null) NewGroup(t, r[0] == "" ? "Нова група" : r[0]); }
        public void GroupMenu(TabGroup g, UIElement at) => ShowMenu(at, new object[]
        {
            Dots(g),
            Item("Перейменувати", "\uE70F", () => { var r = Ask.Fields(this, "Назва групи", "Зберегти", ("Назва", g.Name)); if (r != null && r[0] != "") { g.Name = r[0]; GroupsChanged(); } }),
            Item(g.Collapsed ? "Розгорнути" : "Згорнути", g.Collapsed ? "\uE70D" : "\uE76C", () => { g.Collapsed = !g.Collapsed; GroupsChanged(); }),
            Item("Приспати вкладки групи", "\uE708", async () => { foreach (var t in Tabs.Where(t => t.Group == g && !t.Selected).ToList()) await t.Sleep(true); }),
            Item("Зберегти групу в закладки", "\uE734", () => { int n = Keep(Tabs.Where(t => t.Group == g).ToList(), g.Name.Replace('/', '\u2044')); Toast(n > 0 ? "Закладки збережено в папку «" + Short(g.Name) + "»" : "Ці сторінки вже є в закладках"); }),
            new Separator(),
            Item("Розформувати групу", "\uE8E6", () => { foreach (var t in Tabs.Where(t => t.Group == g)) t.Group = null; GroupsChanged(); }),
            Item("Закрити всі вкладки групи", "\uE711", () => { CloseMany(Tabs.Where(t => t.Group == g).ToList(), null); }),
        });

        /// Передати вкладку іншому вікну разом зі сторінкою, яка вже працює
        internal void SendTab(Tab t, MainWindow to, TabGroup g, Tab before)
        {
            int i = Tabs.IndexOf(t);
            if (i < 0 || to == this) return;
            var v = t.View;
            if (v != null) RemoveView(v);
            bool last = Tabs.Count == 1;
            if (last) { Tabs.Clear(); t.Changed -= TabChanged; Current = null; Shelf.Sync(); } else Take(t, i);
            t.Window = to; t.Opener = null; t.Group = t.Pinned ? null : g;
            if (before != null && to.Tabs.Contains(before)) to.Tabs.Insert(to.Tabs.IndexOf(before), t); else to.Tabs.Add(t);
            to.Arrange(); to.Hook(t);
            if (v != null) to.Views.Children.Add(v);
            to.Shelf.Sync(); to.Select(t);
            if (last) { _merged = true; Close(); }
            SessionChanged();
        }
        bool _merged;
#if SELFTEST
        public ContextMenu LastMenu => _menu; public List<string> SuggestTitles => _bar.List.Items.OfType<OmniItem>().Select(i => i.Title).ToList();
        public void MoveBack(Tab t) => t.Window.SendTab(t, this, null, null);
#endif

        public void Detach(Tab t)
        {
            if (Tabs.Count < 2) return;
            var n = new MainWindow(Private) { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left + 50, Top = Top + 50, Width = RestoreBounds.Width, Height = RestoreBounds.Height };
            n.Show(); SendTab(t, n, null, null); n.Activate();
        }

        // ---------- верхня панель ----------

        void SyncBar()
        {
            var t = Current;
            if (t == null) return;
            Title = t.Shown + (Private ? " (приватне)" : Profiles.Now != Profiles.Main ? " (" + Profiles.Shown(Profiles.Me) + ")" : "") + " – Lumen";
            BackBtn.IsEnabled = t.CanBack; FwdBtn.IsEnabled = t.CanForward; ReloadBtn.IsEnabled = !t.Internal;
            ReloadBtn.Content = t.Loading ? "\uE711" : "\uE72C"; ReloadBtn.ToolTip = t.Loading ? "Зупинити (Esc)" : "Оновити (F5)";
            bool http = t.Url.StartsWith("http://"), local = Urls.Host(t.Url) == "localhost";
            ShowAddress(t, http && !local);
            LockIcon.Text = t.Internal ? "\uE721" : http ? "\uE7BA" : t.Url.StartsWith("https://") ? "\uE72E" : "\uE7C3";
            LockIcon.SetResourceReference(TextBlock.ForegroundProperty, http ? "Danger" : "Muted");
            SiteBtn.ToolTip = t.Internal ? "Знайти або відкрити" : http ? "З'єднання без захисту: не вводьте тут паролі й картки" : "Про сайт: захист, дозволи, звук, дані";
            bool web = Urls.IsWeb(t.Url); PageBtn.Visibility = t.Internal ? Visibility.Collapsed : Visibility.Visible; SyncLine(t); SyncAsk(t); ReadBar.Visibility = t.Reading ? Visibility.Visible : Visibility.Collapsed;
            StarBtn.Visibility = ShieldBtn.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
            bool star = Store.Bookmarks.Any(b => b.Url == t.Url);
            StarBtn.Content = star ? "\uE735" : "\uE734"; StarBtn.SetResourceReference(ForegroundProperty, star ? "Accent" : "Muted");
            StarBtn.ToolTip = star ? "Прибрати із закладок (Ctrl+D)" : "Додати в закладки (Ctrl+D)";
            bool on = AdBlock.OnFor(t.Url);
            ShieldIcon.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "Muted"); ShieldIcon.Opacity = on ? 1 : .6;
            ShieldCount.Text = on && t.Blocked > 0 ? t.Blocked.ToString() : ""; ShieldBtn.ToolTip = on ? "Реклама й трекери блокуються" : "Блокування на цьому сайті вимкнено";
        }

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
            Current.KeepZoom(); SyncZoom(Current);
        }

        public void ToggleBookmark()
        {
            var t = Current;
            if (t == null || !Urls.IsWeb(t.Url)) return;
            if (Store.Bookmarks.RemoveAll(b => b.Url == t.Url) == 0) Store.Bookmarks.Add(new Site { Url = t.Url, Title = t.Title });
            Store.SaveBookmarks();
        }

        // ---------- пошук з усього ----------

        readonly OmniBox _bar = new OmniBox();
        public TextBox Address => _bar.Input;
        public bool SuggestOpen => SuggestPopup.IsOpen;

        void InitAddress()
        {
            _bar.Children.Remove(_bar.List); _bar.List.Margin = new Thickness(0); SuggestHost.Child = _bar.List;
            var i = _bar.Input; i.SetResourceReference(StyleProperty, "Bare"); i.Height = 34; i.FontSize = 14; i.FontWeight = FontWeights.Normal; i.Opacity = 0; AddressSlot.Children.Add(_bar);
            _bar.Source = q => q.Trim() == "" ? new List<OmniItem>() : OmniBox.Find(this, q);
            _bar.More = q => Seek.Hints(q, Private); _bar.Input.ContextMenu = AddressMenu();
            _bar.Typed += () => { SuggestPopup.IsOpen = _bar.List.Items.Count > 0; Current?.Prewarm(); };
            _bar.Cancelled += () => { if (SuggestPopup.IsOpen) { SuggestPopup.IsOpen = false; Refill(); } else Leave(); };
            _bar.Picked += (x, alt) =>
            {
                SuggestPopup.IsOpen = false;
                if (x.Run != null) { Leave(); Dispatcher.BeginInvoke(x.Run); }
                else if (alt) OpenTab(x.Url, true);
                else { Current?.Navigate(x.Url); Leave(); }
            };
            i.GotKeyboardFocus += (s, e) => { if (!(e.OldFocus is ContextMenu || e.OldFocus is MenuItem)) Refill(); i.Opacity = 1; AddressView.Visibility = Visibility.Hidden; AddressBox.SetResourceReference(Border.BorderBrushProperty, "Accent"); };
            i.LostKeyboardFocus += (s, e) =>
            {
                if (e.NewFocus is ContextMenu || e.NewFocus is MenuItem) return;      // меню «Копіювати, Вставити»
                SuggestPopup.IsOpen = false; i.Opacity = 0; AddressView.Visibility = Visibility.Visible; AddressBox.BorderBrush = Brushes.Transparent;
            };
            // Перший клац виділяє все посилання, наступні ставлять курсор
            i.PreviewMouseLeftButtonDown += (s, e) => { if (!i.IsKeyboardFocused) { i.Focus(); e.Handled = true; } };
            AddressBox.MouseLeftButtonDown += (s, e) => { if (!i.IsKeyboardFocused && !PageBtns.IsMouseOver) i.Focus(); };
        }
        void Thin() => LoadBtn.Visibility = Flat && ActualWidth > 0 && ActualWidth < 940 ? Visibility.Collapsed : Visibility.Visible;
        void Refill() { _bar.List.ItemsSource = null; _bar.Set(Current == null || Current.Internal ? "" : Current.Url, true); }
        void Leave() { Root.Focusable = true; Keyboard.ClearFocus(); Root.Focus(); FocusTab(); }

        /// Повне посилання; назву сайту видно яскравіше, щоб одразу помітити підробку
        void ShowAddress(Tab t, bool unsafeSite)
        {
            AddressView.Inlines.Clear();
            void Run(string x, string color) { var r = new System.Windows.Documents.Run(x); r.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, color); AddressView.Inlines.Add(r); }
            if (t.Internal) { Run("Введіть адресу або шукайте в " + Seek.Now.Name, "Muted"); return; }
            if (unsafeSite) Run("Незахищено   ", "Danger");
            var full = Urls.Pretty(t.Url); int cut = full.IndexOfAny(new[] { '/', '?', '#' }, full.StartsWith("http://") ? 7 : 0);
            if (!Urls.IsWeb(t.Url) || cut < 0) { Run(full, "Text"); return; }
            Run(full.Substring(0, cut), "Text"); Run(full.Substring(cut), "Muted");
        }

        public void FocusAddress() { if (_full) SetFullScreen(false, false); Activate(); if (Address.IsKeyboardFocused) Address.SelectAll(); else { Address.Focus(); Keyboard.Focus(Address); } }
        public void OpenPalette() { if (_full) SetFullScreen(false, false); Palette.Toggle(this); }

        void Gear_Click(object s, RoutedEventArgs e) => OpenPage(Urls.Settings);
        public void Profile_Click(object s, RoutedEventArgs e) => Toggle(ProfileBtn, () => Profiles.Card(this, () => Panel.IsOpen = false), 340);
        void ProfileChanged() => Dispatcher.BeginInvoke(new Action(ShowProfile));
        void ShowProfile()
        {
            var me = Profiles.Me; Avatar.Content = Profiles.Avatar(me, 30); ProfileName.Text = Profiles.Shown(me); ProfileBtn.ToolTip = "Профіль: " + Profiles.Shown(me) + (me.Google != null ? "\n" + me.Google : ""); SyncBar();
        }

        internal List<OmniItem> Actions()
        {
            OmniItem A(string glyph, string title, string key, Action run) => new OmniItem { Glyph = glyph, Title = title, Key = key, Run = run };
            bool page = Current != null && !Current.Internal, web = page && Urls.IsWeb(Current.Url);
            var l = new List<OmniItem>
            {
                A("\uE710", "Нова вкладка", "Ctrl+T", () => OpenTab(Urls.NewTab, true)),
                A("\uE708", "Приспати всі інші вкладки", "", SleepOthers),
                A("\uE734", "Закладки", "Ctrl+Shift+O", () => OpenPage(Urls.Bookmarks)),
                A("\uE81C", "Історія", "Ctrl+H", () => OpenPage(Urls.History)),
                A("\uE896", "Завантаження", "Ctrl+J", () => OpenPage(Urls.Downloads)),
                A("\uED1A", "Приватне вікно", "Ctrl+Shift+N", () => NewWindow(true)),
                A("\uE78B", "Нове вікно", "Ctrl+N", () => NewWindow(false)),
                A("\uE9D9", "Навантаження: пам'ять і процесор", "Shift+Esc", () => OpenPage(Urls.Load)),
                A("\uE713", "Налаштування", "", () => OpenPage(Urls.Settings)),
                A("\uE8FD", "Знайти серед вкладок", "Ctrl+Shift+A", () => Palette.Toggle(this, true)), A("\uE8C8", "Закрити однакові вкладки", "", CloseTwins), A("\uE74F", "Вимкнути звук в інших вкладках", "", () => { foreach (var x in All.SelectMany(w => w.Tabs)) if (x != Current && !x.Quiet && !x.Internal) x.ToggleMute(); }),
                A("\uE77B", "Профілі та акаунт Google", "", () => Profile_Click(null, null)),
                A("\uE790", Theme.Dark ? "Світла тема" : "Темна тема", "", () => { Store.Settings.Theme = Theme.Dark ? "light" : "dark"; Store.SaveSettings(); App.ApplyTheme(); }),
                A("\uE8AB", "Вкладки зліва", "", () => MoveTabs("left")), A("\uE8AB", "Вкладки справа", "", () => MoveTabs("right")), A("\uE8AB", "Вкладки зверху", "", () => MoveTabs("top")), A("\uE8AB", "Вкладки знизу", "", () => MoveTabs("bottom")),
                A("\uE740", "На весь екран", "F11", () => SetFullScreen(!_full, false)),
            };
            l.Add(A("\uEA18", Store.Settings.AdBlock ? "Вимкнути блокування реклами всюди" : "Увімкнути блокування реклами", "", async () => { await Guard.Switch(!Store.Settings.AdBlock); foreach (var w in All) w.SyncBar(); Current?.Reload(); }));
            if (!Flat) l.Add(A("\uE76B", Store.Settings.Compact ? "Розгорнути полицю" : "Згорнути полицю", "Ctrl+B", ToggleFold));
            if (ClosedTabs.Count > 0) l.Add(A("\uE7A7", "Повернути закриту вкладку", "Ctrl+Shift+T", ReopenTab));
            if (page) { l.Add(A("\uE721", "Знайти на сторінці", "Ctrl+F", OpenFind)); l.Add(A("\uE749", "Друк сторінки", "Ctrl+P", () => Current.Core?.ShowPrintUI()));
                l.Add(A("\uE736", "Режим читання", "F9", () => _ = Reader())); l.Add(A("\uE8A7", "Відео поверх інших вікон", "", () => _ = Pip())); l.Add(A("\uE722", "Знімок видимої частини сторінки", "Ctrl+Shift+S", () => _ = Capture(false))); l.Add(A("\uE9A6", "Знімок усієї сторінки", "", () => _ = Capture(true))); l.Add(A("\uEA90", "Зберегти як PDF", "", () => _ = SavePdf()));
                l.Add(A("\uE71B", "Копіювати посилання без стеження", "Ctrl+Shift+C", CopyClean)); if (web) { l.Add(A("\uF2B7", "Перекласти сторінку українською", "", Translate)); l.Add(A("\uED14", "QR-код сторінки для телефону", "", ShowQr)); l.Add(A("\uE72E", "Про сайт: захист, дозволи, дані", "", () => Site_Click(null, null))); }
                l.Add(A("\uE718", Current.Pinned ? "Відкріпити вкладку" : "Закріпити вкладку", "", () => Pin(Current, !Current.Pinned))); l.Add(A("\uE8F4", "Нова група з цією вкладкою", "", () => AskGroup(Current))); }
            if (web) l.Add(A("\uE735", Store.Bookmarks.Any(b => b.Url == Current.Url) ? "Прибрати із закладок" : "Додати в закладки", "Ctrl+D", ToggleBookmark));
            return l;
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
        public void ViewFocused() { PeekOut(); SuggestPopup.IsOpen = false; Panel.IsOpen = false; if (_menu != null) _menu.IsOpen = false; }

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
            if (t.Marked && Chosen.Count > 1) { ManyMenu(at); return; }
            Unmark(); var host = Urls.Host(t.Url); var st = Store.Settings;
            List<object> GroupItems()
            {
                var g = new List<object> { Item("Нова група", "\uE710", () => AskGroup(t)) };
                foreach (var x in Groups.Where(x => x != t.Group).Take(10)) g.Add(Item(Short(x.Name), "\uE8F4", () => { if (t.Pinned) Pin(t, false); MoveTo(t, (Tab)null, x); SessionChanged(); }));
                if (t.Group != null) g.Add(Item("Прибрати з групи", "\uE8E6", () => { MoveTo(t, (Tab)null, null); SessionChanged(); }));
                return g;
            }
            List<object> MoveItems()
            {
                var m = new List<object> { Item("В окреме вікно", "\uE8A7", () => Detach(t), null, Tabs.Count > 1) };
                foreach (var w in All.Where(w => w != this && w.Private == Private).Take(5)) m.Add(Item("До вікна «" + Short(w.Current?.Shown ?? "Lumen") + "»", "\uE8AB", () => { SendTab(t, w, null, null); w.Activate(); }));
                if (!Private && Urls.IsWeb(t.Url)) foreach (var p in Profiles.All.Where(p => p.Id != Profiles.Now).Take(6)) m.Add(Item("Відкрити у профілі «" + Short(Profiles.Shown(p)) + "»", "\uE77B", () => Profiles.Open(p.Id, t.Url)));
                return m;
            }
            var l = new List<object>
            {
                Item("Нова вкладка поруч", "\uE710", () => OpenTab(Urls.NewTab, true, t)),
                Item("Дублювати", "\uE8C8", () => OpenTab(t.Url, true, t)),
                Item(t.Pinned ? "Відкріпити" : "Закріпити", t.Pinned ? "\uE77A" : "\uE718", () => Pin(t, !t.Pinned)),
                Item("Назвати вкладку", "\uE70F", () => { var r = Ask.Fields(this, "Назва вкладки", "Зберегти", ("Порожньо: назва сайту", t.Shown)); if (r != null) Rename(t, r[0]); }),
                Item(t.Quiet ? "Увімкнути звук" : "Вимкнути звук", t.Quiet ? "\uE767" : "\uE74F", t.ToggleMute, null, !t.Internal),
                new Separator(),
                More(Item("До групи", "\uE8F4", () => ShowMenu(at, GroupItems()))),
                More(Item("Перенести", "\uE8A7", () => ShowMenu(at, MoveItems()))),
            };
            if (host != "") l.Add(More(Item("Для " + Short(host), "\uE774", () =>
            {
                bool never = st.NoSleep.Contains(host), quiet = st.QuietSites.Contains(host);
                ShowMenu(at, new object[]
                {
                    Item("Приспати зараз", "\uE708", () => _ = t.Sleep(true), null, !t.Selected && t.View != null),
                    Item(never ? "Дозволити засинати" : "Ніколи не присипляти", "\uE7BA", () => Flip(st.NoSleep, host, !never)),
                    Item(quiet ? "Сайт може вмикати звук" : "Завжди без звуку", quiet ? "\uE767" : "\uE74F", () => { Flip(st.QuietSites, host, !quiet); foreach (var x in All.SelectMany(w => w.Tabs)) x.SyncSound(); }),
                    More(Item(t.Every > 0 ? "Оновлюється кожні " + t.Every + " хв" : "Оновлювати самостійно", "\uE895", () => EveryMenu(t, at))),
                });
            })));
            l.Add(new Separator());
            l.Add(More(Item("Інші вкладки", "\uE8FD", () => ShowMenu(at, new object[]
            {
                Item("Закрити інші", "\uE8BB", () => CloseMany(Tabs.Where(x => x != t && !x.Pinned).ToList(), "Інших вкладок немає")),
                Item(Flat ? "Закрити праворуч" : "Закрити нижче", "\uE8BB", () => CloseMany(Below(t), Flat ? "Праворуч вкладок немає" : "Нижче вкладок немає")),
                Item("Закрити однакові", "\uE8C8", CloseTwins),
                Item("Вимкнути звук в інших", "\uE74F", () => { foreach (var x in All.SelectMany(w => w.Tabs)) if (x != t && !x.Quiet && !x.Internal) x.ToggleMute(); }),
                Item("Приспати інші", "\uE708", SleepOthers),
            }))));
            l.Add(More(Item("Недавно закриті", "\uE7A7", () => ClosedMenu(at), null, ClosedTabs.Count > 0)));
            l.Add(Item("Закрити", "\uE711", () => CloseTab(t), "Ctrl+W"));
            ShowMenu(at, l);
        }
        public void Rename(Tab t, string name) { t.Name = name == "" || name == t.Title ? null : name; Shelf.Sync(); Shelf.Of(t)?.Renew(); SyncBar(); SessionChanged(); }

        ContextMenu AddressMenu()
        {
            var m = new ContextMenu(); var i = _bar.Input;
            void Add(string text, string glyph, string keys, Action act) { var x = new MenuItem { Header = text, Tag = glyph, InputGestureText = keys ?? "" }; x.Click += (s, e) => act(); m.Items.Add(x); }
            Add("Вирізати", "\uE8C6", "Ctrl+X", () => i.Cut()); Add("Копіювати", "\uE8C8", "Ctrl+C", () => i.Copy()); Add("Вставити", "\uE77F", "Ctrl+V", () => i.Paste());
            Add("Вставити й перейти", "\uE72A", null, () => { string x = ""; try { x = Clipboard.GetText().Trim(); } catch (Exception) { } if (x != "") { SuggestPopup.IsOpen = false; Current?.Navigate(Urls.Parse(System.Text.RegularExpressions.Regex.Replace(x, @"\s+", " "))); Leave(); } });
            m.Items.Add(new Separator()); Add("Копіювати без стеження", "\uE71B", "Ctrl+Shift+C", CopyClean); Add("Виділити все", "\uE8B3", "Ctrl+A", () => i.SelectAll());
            m.Opened += (s, e) => { m.Resources.MergedDictionaries.Clear(); m.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]); bool page = Current != null && !Current.Internal; ((MenuItem)m.Items[0]).IsEnabled = ((MenuItem)m.Items[1]).IsEnabled = i.SelectionLength > 0; ((MenuItem)m.Items[5]).IsEnabled = page; };
            return m;
        }
        static string Short(string s) => s.Length > 26 ? s.Substring(0, 25) + "…" : s;

        public async Task MainMenu()
        {
            long mb = await Engine.MemoryMb();
            int asleep = All.Sum(w => w.Tabs.Count(t => t.Asleep));
            ShowMenu(MenuBtn, new object[]
            {
                Item("Знайти або відкрити", "\uE721", OpenPalette, "Ctrl+Пробіл"),
                Item("Нова вкладка", "\uE710", () => OpenTab(Urls.NewTab, true), "Ctrl+T"),
                Item("Нове вікно", "\uE78B", () => NewWindow(false), "Ctrl+N"),
                Item("Нове приватне вікно", "\uED1A", () => NewWindow(true), "Ctrl+Shift+N"),
                new Separator(),
                Item("Закладки", "\uE734", () => OpenPage(Urls.Bookmarks), "Ctrl+Shift+O"),
                Item("Історія", "\uE81C", () => OpenPage(Urls.History), "Ctrl+H"),
                More(Item("Недавно закриті", "\uE7A7", () => ClosedMenu(MenuBtn), null, ClosedTabs.Count > 0)),
                Item("Завантаження", "\uE896", () => OpenPage(Urls.Downloads), "Ctrl+J"),
                new Separator(),
                More(Item("Дії зі сторінкою", "\uE712", () => PageMenu(PageBtn), null, !Current.Internal)),
                Item("На весь екран", "\uE740", () => SetFullScreen(!_full, false), "F11"),
                new Separator(),
                Item("Приспати всі інші вкладки", "\uE708", SleepOthers, null, All.Any(w => w.Tabs.Any(t => !t.Selected && t.View != null))),
                Item("Навантаження: " + mb + " МБ" + (asleep > 0 ? ", спить: " + asleep : ""), "\uE9D9", () => OpenPage(Urls.Load), "Shift+Esc"),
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
            Panel.PlacementTarget = target;
            bool side = Side.IsAncestorOf(target); Panel.Placement = side && target != MenuBtn ? PlacementMode.Top : PlacementMode.Bottom; Panel.HorizontalOffset = target == SiteBtn ? -18 : target == ProfileBtn && Mode != "right" ? -14 : target == MenuBtn || side && Mode == "left" ? -30 : -width + 40; Panel.IsOpen = true;
            PanelBody.Focus(); Keyboard.Focus(PanelBody);
        }
        void Toggle(UIElement target, Func<UIElement> make, double width = 380) { if (Panel.IsOpen && Panel.PlacementTarget == target) Panel.IsOpen = false; else ShowPanel(target, make(), width); }

        void Shield_Click(object s, RoutedEventArgs e) => Toggle(ShieldBtn, () =>
        {
            var t = Current; bool on = AdBlock.OnFor(t.Url);
            var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, IsEnabled = Store.Settings.AdBlock };
            sw.Click += async (a, b) => { var j = AdBlock.Toggle(t.Url); Panel.IsOpen = false; SyncBar(); await j; t.Reload(); };
            var row = new DockPanel(); DockPanel.SetDock(sw, Dock.Right); row.Children.Add(sw);
            row.Children.Add(Ui.Text("Блокувати рекламу й трекери", 15, true));
            var p = new StackPanel(); p.Children.Add(row);
            p.Children.Add(Ui.Note(Urls.Host(t.Url)));
            var all = Ui.Button(Store.Settings.AdBlock ? "Вимкнути на всіх сайтах" : "Увімкнути на всіх сайтах", "Soft", async () => { bool to = !Store.Settings.AdBlock; Panel.IsOpen = false; await Guard.Switch(to); SyncBar(); t.Reload(); }); all.HorizontalAlignment = HorizontalAlignment.Left; all.Margin = new Thickness(0, 14, 0, 0);
            p.Children.Add(Ui.Note(!Store.Settings.AdBlock ? "Блокування вимкнено для всіх сайтів у налаштуваннях." : on ? (Private || !Guard.Full ? "Заблоковано на цій сторінці: " + t.Blocked + ". " : "Працює uBlock Origin Lite. ") + "Якщо сайт працює дивно або просить вимкнути блокувальник, вимкніть перемикач." : "На цьому сайті нічого не блокується.", 8)); p.Children.Add(all);
            return p;
        });

        public void DownloadStarted() { Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!Panel.IsOpen && IsActive) Down_Click(null, null); })); }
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
        void Load_Click(object s, RoutedEventArgs e) => OpenPage(Urls.Load);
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
                Place();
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
                if (k == Key.F9) return () => _ = Reader();
                if (k == Key.F11) return () => SetFullScreen(!_full, false);
                if (k == Key.F6) return FocusAddress;
                if (k == Key.Escape && sh) return () => OpenPage(Urls.Load);
                if (k == Key.F3) return () => { if (FindBar.Visibility == Visibility.Visible) FindStep(!sh); else OpenFind(); };
                if (k == Key.Escape && Panel.IsOpen) return () => Panel.IsOpen = false;
                if (k == Key.Escape && Tabs.Any(t => t.Marked)) return Unmark;
                if (k == Key.Escape && FindBar.Visibility == Visibility.Visible) return CloseFind;
                return null;
            }
            bool inPage = Current?.View?.IsKeyboardFocusWithin == true;      // Ctrl+S і Ctrl+P на сторінці: спершу сам сайт, потім рушій
            switch (k)
            {
                case Key.T: return sh ? ReopenTab : new Action(() => OpenTab(Urls.NewTab, true));
                case Key.W: case Key.F4: return sh ? new Action(Close) : () => CloseTab(Current);
                case Key.L: return FocusAddress;
                case Key.F: return OpenFind;
                case Key.R: return () => Current?.Reload(sh);
                case Key.F5: return () => Current?.Reload(true);
                case Key.D: return ToggleBookmark;
                case Key.S: return sh ? new Action(() => _ = Capture(false)) : inPage ? null : SavePage;
                case Key.C: return sh ? new Action(CopyClean) : null;
                case Key.A: return sh ? new Action(() => { if (_full) SetFullScreen(false, false); Palette.Toggle(this, true); }) : null;
                case Key.P: return inPage ? null : () => Current?.Core?.ShowPrintUI();
                case Key.H: return () => OpenPage(Urls.History);
                case Key.J: return () => OpenPage(Urls.Downloads);
                case Key.O: return sh ? new Action(() => OpenPage(Urls.Bookmarks)) : null;
                case Key.N: return () => NewWindow(sh);
                case Key.B: return sh ? new Action(() => OpenPage(Urls.Bookmarks)) : ToggleFold;
                case Key.Space: case Key.K: return OpenPalette;
                case Key.Tab: return () => { if (Store.Settings.Recent) StepRecent(sh ? -1 : 1); else Step(sh ? -1 : 1); };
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
                return new SavedWindow { Tabs = w.Tabs.Select(t => new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.Pinned, Group = t.Group?.Name, Name = t.Name, Every = t.Every }).ToList(), Groups = w.Groups.Select(g => g.Name).ToList(), Colors = w.Groups.Select(g => g.Color).ToList(), Shut = w.Groups.Where(g => g.Collapsed).Select(g => g.Name).ToList(), Active = Math.Max(0, w.Tabs.IndexOf(w.Current)), X = b.X, Y = b.Y, W = b.Width, H = b.Height, Max = w._full ? w._beforeMax : w.WindowState == WindowState.Maximized };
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
                for (int i = 0; i < (s.Groups?.Count ?? 0); i++) if (Groups.All(g => g.Name != s.Groups[i])) Groups.Add(new TabGroup { Name = s.Groups[i], Collapsed = s.Shut?.Contains(s.Groups[i]) == true, Color = s.Colors?.Count > i ? s.Colors[i] : i });
                foreach (var x in s.Tabs) { var t = new Tab(false) { Window = this }; t.Restore(x); t.Group = Groups.FirstOrDefault(g => g.Name == x.Group); Tabs.Add(t); Hook(t); }
                var chosen = Tabs[Math.Max(0, Math.Min(s.Active, Tabs.Count - 1))]; Arrange(); Shelf.Sync(); Show();
                if (s.Max) WindowState = WindowState.Maximized;
                Select(chosen);        // решта вкладок спить, доки їх не відкрити
            }
            finally { _restoring = false; }
        }

        void OnClosing(object s, System.ComponentModel.CancelEventArgs e)
        {
            bool last = All.Count == 1;
            if (last && !App.Quitting && !_merged && Downloads.Any && !Ask.Show(this, "Завантаження ще триває", "Якщо закрити браузер, файл не довантажиться.", "Закрити", "Зачекати")) { e.Cancel = true; return; }
            if (!App.Quitting && !Private && All.Count(w => !w.Private) == 1 && !_merged) { CaptureSession(); Store.SaveSession(); }
            else if (!Private && !App.Quitting && !_merged) { int b = ++_batch; foreach (var t in Tabs.Where(t => t.Url != Urls.NewTab)) _closed.Add(new SavedTab { Url = t.Url, Title = t.Title, Name = t.Name, Group = t.Group?.Name, Color = t.Group?.Color ?? 0, At = 999, Batch = b }); }
            All.Remove(this); _recent.Remove(this);
            Store.BookmarksChanged -= SyncBar; Downloads.Changed -= DownloadsChanged; Updater.Changed -= UpdaterChanged; Profiles.Changed -= ProfileChanged;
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
