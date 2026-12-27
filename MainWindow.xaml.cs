using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using System.Net;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Astrix;

public record Entry(string Url, string Title, bool Pinned = false, bool Active = false);

public class Tab : INotifyPropertyChanged
{
    string _title = "Нова вкладка"; bool _pinned; ImageSource? _icon; WebView2? _view;
    void Changed() => PropertyChanged?.Invoke(this, new(null));
    public string Title { get => _title; set { _title = value; Changed(); } }
    public bool Pinned { get => _pinned; set { _pinned = value; Changed(); } }
    public ImageSource? Icon { get => _icon; set { _icon = value; Changed(); } }
    public WebView2? View { get => _view; set { _view = value; Changed(); } }
    public string Label => (Pinned ? "📌 " : "") + Title;
    public double Dim => View == null ? 0.55 : 1;
    public string Url { get; set; } = "";
    public DateTime LastUsed { get; set; } = DateTime.Now;
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    const string Home = "astrix:newtab";
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Astrix");
    static readonly List<Entry> _marks = Load("bookmarks.json"), _history = Load("history.json"), _unblocked = Load("unblocked.json");
    readonly bool _private;
    static readonly string[] Ads = { "doubleclick.net", "googlesyndication.com", "google-analytics.com", "googletagmanager.com", "googletagservices.com", "adservice.google.com", "amazon-adsystem.com", "adnxs.com", "taboola.com", "outbrain.com", "criteo.com", "criteo.net", "scorecardresearch.com", "hotjar.com", "mc.yandex.ru", "an.yandex.ru", "rubiconproject.com", "pubmatic.com", "openx.net", "connect.facebook.net" };
    bool _restoring = true; Tab? _drag;
    readonly ObservableCollection<Tab> _tabs = new();
    readonly Stack<string> _closed = new();
    static Task<CoreWebView2Environment>? _env;
    bool _full; WindowState _before;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    Tab? Current => Tabs.SelectedItem as Tab;

    public MainWindow() : this(false) { }

    MainWindow(bool isPrivate)
    {
        _private = isPrivate;
        InitializeComponent();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) =>
        {
            foreach (var t in _tabs.Where(t => t != Current && !t.Pinned && DateTime.Now - t.LastUsed > TimeSpan.FromMinutes(10)))
                if (t.View?.CoreWebView2?.IsDocumentPlayingAudio == false) Unload(t);
        };
        timer.Start();
        Closed += (_, _) => { timer.Stop(); foreach (var t in _tabs) Unload(t); };
        Tabs.MouseRightButtonUp += (_, e) => { if (e.OriginalSource is FrameworkElement { DataContext: Tab t }) TabMenu(t); };
        Tabs.ItemsSource = _tabs;
        SourceInitialized += (_, _) => { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, 4); };
        PreviewKeyDown += Keys;
        SourceInitialized += (_, _) => { int color = 0x0033120A; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 35, ref color, 4); };
        Tabs.PreviewMouseLeftButtonDown += (_, e) => _drag = e.OriginalSource is FrameworkElement { DataContext: Tab t } ? t : null;
        Tabs.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && _drag != null && e.OriginalSource is FrameworkElement { DataContext: Tab over } && over != _drag && _tabs.Contains(_drag))
                _tabs.Move(_tabs.IndexOf(_drag), _tabs.IndexOf(over));
        };
        Deactivated += (_, _) => Popup.IsOpen = false;
        LocationChanged += (_, _) => Popup.IsOpen = false;
        Closing += (_, _) => SaveSession();
        DrawBar();
        Loaded += async (_, _) =>
        {
            if (_private) { await Open(Home); return; }
            var last = Load("session.json");
            foreach (var x in last) _tabs.Add(new Tab { Url = x.Url, Title = x.Title is "" or "active" ? x.Url : x.Title, Pinned = x.Pinned });
            if (_tabs.Count == 0) await Open(Home);
            else Tabs.SelectedIndex = Math.Max(0, last.FindIndex(x => x.Active));
            _restoring = false;
        };
    }

    Task<CoreWebView2Environment> Env() => _env ??= CoreWebView2Environment.CreateAsync(null,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Astrix", "Profile"),
        new CoreWebView2EnvironmentOptions { Language = "uk" });

    Task Open(string url)
    {
        var tab = new Tab { Url = url };
        _tabs.Add(tab);
        Tabs.SelectedItem = tab;
        return Task.CompletedTask;
    }

    async Task Wake(Tab tab)
    {
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(10, 18, 51) };
        tab.View = view;
        Pages.Children.Add(view);
        try
        {
            var env = await Env();
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = _private;
            await view.EnsureCoreWebView2Async(env, options);
            if (tab.View != view) return;
            var core = view.CoreWebView2;
            foreach (var domain in Ads)
            {
                core.AddWebResourceRequestedFilter($"*://{domain}/*", CoreWebView2WebResourceContext.All);
                core.AddWebResourceRequestedFilter($"*://*.{domain}/*", CoreWebView2WebResourceContext.All);
            }
            core.WebResourceRequested += (_, e) => { if (Blocking(tab.Url)) e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", ""); };
            core.Settings.IsPasswordAutosaveEnabled = !_private;
            core.DocumentTitleChanged += (_, _) => { tab.Title = core.DocumentTitle; Sync(); };
            core.SourceChanged += (_, _) => { tab.Url = core.Source == "about:blank" ? Home : core.Source; Sync(); SaveSession(); };
            core.NavigationCompleted += (_, e) =>
            {
                if (_private || !e.IsSuccess || !core.Source.StartsWith("http")) return;
                _history.RemoveAll(x => x.Url == core.Source);
                _history.Insert(0, new(core.Source, core.DocumentTitle));
                if (_history.Count > 2000) _history.RemoveAt(2000);
                Save("history.json", _history);
            };
            core.FaviconChanged += async (_, _) =>
            {
                try
                {
                    if (string.IsNullOrEmpty(core.FaviconUri)) { tab.Icon = null; return; }
                    using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                    var image = new BitmapImage();
                    image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit();
                    tab.Icon = image;
                }
                catch (Exception) { tab.Icon = null; }
            };
            core.HistoryChanged += (_, _) => Sync();
            core.NewWindowRequested += async (_, e) => { e.Handled = true; await Open(e.Uri); };
            core.WindowCloseRequested += (_, _) => Close(tab);
            core.ContainsFullScreenElementChanged += (_, _) => FullScreen(core.ContainsFullScreenElement);
            Go(core, tab.Url);
            if (tab.Url == Home && Current == tab) Address.Focus();
        }
        catch (Exception ex)
        {
            if (tab.View == view && _tabs.Contains(tab)) MessageBox.Show("Не вдалося запустити WebView2.\n" + ex.Message, "Astrix");
        }
    }

    void Close(Tab tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0) return;
        _closed.Push(tab.Url);
        bool selected = Current == tab;
        _tabs.RemoveAt(i);
        Unload(tab);
        if (_tabs.Count == 0) base.Close();
        else if (selected) Tabs.SelectedIndex = Math.Min(i, _tabs.Count - 1);
        if (_tabs.Count > 0) SaveSession();
    }

    void Sync()
    {
        var view = Current?.View;
        BackBtn.IsEnabled = view?.CoreWebView2?.CanGoBack == true;
        FwdBtn.IsEnabled = view?.CoreWebView2?.CanGoForward == true;
        var url = Current?.Url ?? "";
        if (!Address.IsKeyboardFocused) Address.Text = url == Home ? "" : url;
        Star.Content = _marks.Any(x => x.Url == url) ? "★" : "☆";
        Title = Current == null ? "Astrix" : Current.Title + (_private ? " — Приватне вікно" : " — Astrix");
    }

    void TabChanged(object s, SelectionChangedEventArgs e)
    {
        foreach (var old in e.RemovedItems.OfType<Tab>()) old.LastUsed = DateTime.Now;
        foreach (var t in _tabs)
        {
            if (t.View == null) continue;
            t.View.Visibility = t == Current ? Visibility.Visible : Visibility.Collapsed;
            if (t.View.CoreWebView2 is { } core) core.MemoryUsageTargetLevel = t == Current ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
        }
        Keyboard.ClearFocus();
        if (Current is { View: null } asleep) _ = Wake(asleep);
        Sync();
    }

    void Unload(Tab tab)
    {
        if (tab.View is not { } view) return;
        tab.View = null;
        Pages.Children.Remove(view);
        view.Dispose();
    }

    static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
    static bool Blocking(string url) => !_unblocked.Any(x => x.Url == Host(url));

    void TabMenu(Tab tab)
    {
        var menu = new ContextMenu();
        void Add(string text, Action action) { var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add(tab.Pinned ? "Відкріпити" : "Закріпити", () =>
        {
            tab.Pinned = !tab.Pinned;
            _tabs.Move(_tabs.IndexOf(tab), Math.Max(0, _tabs.Count(t => t.Pinned) - (tab.Pinned ? 1 : 0)));
            SaveSession();
        });
        if (tab != Current) Add("Приспати", () => Unload(tab));
        Add("Закрити", () => Close(tab));
        menu.IsOpen = true;
    }

    void ImportChrome()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\User Data\Default\Bookmarks");
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            int before = _marks.Count;
            void Walk(JsonElement node)
            {
                if (node.ValueKind != JsonValueKind.Object) return;
                if (node.TryGetProperty("url", out var url) && url.GetString() is { } address && address.StartsWith("http") && !_marks.Any(x => x.Url == address))
                    _marks.Add(new(address, node.GetProperty("name").GetString() ?? address));
                if (node.TryGetProperty("children", out var children)) foreach (var child in children.EnumerateArray()) Walk(child);
            }
            foreach (var root in json.RootElement.GetProperty("roots").EnumerateObject()) Walk(root.Value);
            Save("bookmarks.json", _marks); DrawBar(); Sync();
            MessageBox.Show($"Додано закладок: {_marks.Count - before}", "Astrix");
        }
        catch (Exception ex) { MessageBox.Show("Не вдалося прочитати закладки Chrome.\n" + ex.Message, "Astrix"); }
    }

    async Task ShowMemory()
    {
        var env = await Env();
        long total = Process.GetCurrentProcess().PrivateMemorySize64;
        foreach (var info in env.GetProcessInfos())
        {
            try { using var p = Process.GetProcessById(info.ProcessId); total += p.PrivateMemorySize64; }
            catch (ArgumentException) { }
        }
        MessageBox.Show($"Astrix зараз займає близько {total / 1048576} МБ.\nВкладок: {_tabs.Count}, з них спить: {_tabs.Count(t => t.View == null)}.", "Astrix");
    }

    static string ToUrl(string text)
    {
        if (text.Contains("://")) return text;
        bool site = !text.Contains(' ') && (text.Contains('.') || text.StartsWith("localhost"));
        return site ? "https://" + text : "https://www.google.com/search?q=" + Uri.EscapeDataString(text);
    }

    static List<Entry> Load(string name)
    {
        var path = Path.Combine(Data, name);
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception) { try { File.Copy(path, path + ".bad", true); } catch (Exception) { } return new(); }
    }

    static void Save(string name, List<Entry> list)
    {
        try
        {
            Directory.CreateDirectory(Data);
            var path = Path.Combine(Data, name);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(list));
            File.Move(path + ".tmp", path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void SaveSession()
    {
        if (!_restoring) Save("session.json", _tabs.Select(t => new Entry(t.Url, t.Title, t.Pinned, t == Current)).ToList());
    }

    void Go(CoreWebView2 core, string url)
    {
        if (url == Home) core.NavigateToString(NewTabPage());
        else
        {
            try { core.Navigate(url); }
            catch (ArgumentException) { core.Navigate("https://www.google.com/search?q=" + Uri.EscapeDataString(url)); }
        }
    }

    static string Page(string title, string body) => "<!doctype html><html lang=uk><meta charset=utf-8><title>" + title + "</title><style>" +
        "body{margin:0;min-height:100vh;font:15px Segoe UI,sans-serif;color:#e8edff;background:radial-gradient(900px 500px at 50% -5%,#2a4bb8 0,transparent 70%),radial-gradient(600px 400px at 90% 100%,#3b2a8c 0,transparent 70%),#0a1233;background-attachment:fixed;display:flex;flex-direction:column;align-items:center}" +
        "a{color:inherit;text-decoration:none}h1{font-size:76px;font-weight:200;margin:13vh 0 0}p{color:#aab6e0}" +
        "input{width:min(620px,80vw);padding:16px 24px;border-radius:30px;border:1px solid #4c7dff66;background:#17224fcc;color:#fff;font-size:17px;outline:0;box-shadow:0 0 40px #4c7dff44;transition:.2s}input:focus{border-color:#4c7dff;box-shadow:0 0 60px #4c7dff88}" +
        ".g{display:flex;flex-wrap:wrap;justify-content:center;gap:14px;max-width:760px;margin:36px}.g a{width:104px;padding:16px 6px;text-align:center;border-radius:18px;background:#17224fb0;transition:.2s;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.g a:hover{transform:translateY(-4px);box-shadow:0 8px 30px #4c7dff55}" +
        ".g b{display:block;margin:0 auto 10px;width:44px;height:44px;line-height:44px;border-radius:14px;background:#4c7dff;font-size:20px}" +
        ".h{width:min(800px,90vw)}.h a{display:block;padding:10px 14px;border-radius:10px}.h a:hover{background:#17224f}.h small{display:block;color:#7fa2ff;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}</style>" + body;

    static string H(string text) => WebUtility.HtmlEncode(text);

    string NewTabPage()
    {
        var sites = _marks.Count > 0 ? _marks.Take(12) : new Entry[]
        {
            new("https://www.youtube.com", "YouTube"), new("https://web.telegram.org", "Telegram"), new("https://www.tiktok.com", "TikTok"),
            new("https://mail.google.com", "Gmail"), new("https://github.com", "GitHub")
        }.AsEnumerable();
        var tiles = string.Concat(sites.Select(x => $"<a href=\"{H(x.Url)}\" title=\"{H(x.Title)}\"><b>{H(x.Title.Length > 0 ? x.Title[..1] : "•")}</b>{H(x.Title)}</a>"));
        return Page("Нова вкладка", "<h1 id=t></h1><p id=d></p><form action=https://www.google.com/search><input name=q placeholder='Що шукаємо?' autocomplete=off></form><div class=g>" + tiles +
            "</div><script>function f(){let n=new Date;t.textContent=n.toLocaleTimeString('uk',{hour:'2-digit',minute:'2-digit'});d.textContent=n.toLocaleDateString('uk',{weekday:'long',day:'numeric',month:'long'})}f();setInterval(f,1000)</script>");
    }

    void ShowHistory()
    {
        var rows = string.Concat(_history.Take(300).Select(x => $"<a href=\"{H(x.Url)}\">{H(x.Title)}<small>{H(x.Url)}</small></a>"));
        if (Current?.View?.CoreWebView2 is { } core) core.NavigateToString(Page("Історія", "<h2>Історія</h2><div class=h>" + (rows.Length > 0 ? rows : "<p>Тут з’являться відвідані сайти.</p>") + "</div>"));
    }

    void DrawBar()
    {
        Bar.Children.Clear();
        foreach (var mark in _marks.Take(15))
        {
            var button = new Button { Content = new TextBlock { Text = mark.Title, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 10, 0) }, FontSize = 13, Height = 28, ToolTip = mark.Url };
            button.Click += (_, _) => { if (Current?.View?.CoreWebView2 is { } core) Go(core, mark.Url); };
            Bar.Children.Add(button);
        }
    }

    void ToggleMark()
    {
        if (Current is not { } tab || !tab.Url.StartsWith("http")) return;
        if (_marks.RemoveAll(x => x.Url == tab.Url) == 0) _marks.Add(new(tab.Url, tab.Title));
        Save("bookmarks.json", _marks);
        DrawBar(); Sync();
    }

    void MenuClick(object s, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuBtn };
        void Add(string text, Action action) { var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add("Історія (Ctrl+H)", ShowHistory);
        Add("Завантаження (Ctrl+J)", () => Current?.View?.CoreWebView2?.OpenDefaultDownloadDialog());
        Add("Нове приватне вікно (Ctrl+Shift+N)", () => new MainWindow(true).Show());
        var site = Host(Current?.Url ?? "");
        if (site != "") Add(Blocking(Current!.Url) ? "Вимкнути блокування реклами тут" : "Увімкнути блокування реклами тут", () =>
        {
            if (_unblocked.RemoveAll(x => x.Url == site) == 0) _unblocked.Add(new(site, site));
            Save("unblocked.json", _unblocked);
            Current?.View?.CoreWebView2?.Reload();
        });
        Add("Усі закладки", () =>
        {
            var rows = string.Concat(_marks.Select(x => $"<a href=\"{H(x.Url)}\">{H(x.Title)}<small>{H(x.Url)}</small></a>"));
            Current?.View?.CoreWebView2?.NavigateToString(Page("Закладки", "<h2>Закладки</h2><div class=h>" + rows + "</div>"));
        });
        Add("Перенести закладки з Chrome", ImportChrome);
        Add("Скільки пам’яті займає", () => _ = ShowMemory());
        Add("Очистити історію", () =>
        {
            if (MessageBox.Show("Видалити всю історію адресного рядка?", "Astrix", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            _history.Clear(); Save("history.json", _history);
        });
        menu.IsOpen = true;
    }

    void AddressChanged(object s, TextChangedEventArgs e)
    {
        Hint.Visibility = Address.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var text = Address.Text.Trim();
        var found = !Address.IsKeyboardFocused || text.Length == 0 ? new List<Entry>() : _marks.Concat(_history)
            .Where(x => x.Url.Contains(text, StringComparison.OrdinalIgnoreCase) || x.Title.Contains(text, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(x => x.Url).Take(6).ToList();
        Suggest.ItemsSource = found;
        Popup.IsOpen = found.Count > 0;
    }

    void AddressLost(object s, KeyboardFocusChangedEventArgs e) => Popup.IsOpen = false;

    void Navigate(string url)
    {
        Popup.IsOpen = false;
        if (Current?.View?.CoreWebView2 is not { } core) return;
        Current.View?.Focus();
        Go(core, url);
    }

    void SuggestClick(object s, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as FrameworkContentElement;
        var entry = element?.DataContext as Entry ?? (e.OriginalSource as FrameworkElement)?.DataContext as Entry;
        if (entry == null) return;
        e.Handled = true;
        Navigate(entry.Url);
    }

    void AddressKey(object s, KeyEventArgs e)
    {
        int count = Suggest.Items.Count;
        if (Popup.IsOpen && (e.Key == Key.Down || e.Key == Key.Up))
        {
            e.Handled = true;
            int i = Suggest.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            Suggest.SelectedIndex = i < -1 ? count - 1 : i >= count ? -1 : i;
        }
        else if (e.Key == Key.Escape) Popup.IsOpen = false;
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var text = Address.Text.Trim();
            if (Popup.IsOpen && Suggest.SelectedItem is Entry pick) Navigate(pick.Url);
            else if (text.Length > 0) Navigate(ToUrl(text));
        }
    }

    void StarClick(object s, RoutedEventArgs e) => ToggleMark();

    void FullScreen(bool on)
    {
        if (on == _full) return;
        _full = on;
        Chrome.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on) { _before = WindowState; WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; WindowState = WindowState.Maximized; }
        else { WindowStyle = WindowStyle.SingleBorderWindow; WindowState = _before; }
    }

    async void Keys(object s, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift);
        if (mods.HasFlag(ModifierKeys.Alt)) return;
        if (e.Key == Key.F11) { e.Handled = true; FullScreen(!_full); }
        else if (e.Key == Key.F5) { e.Handled = true; Current?.View?.CoreWebView2?.Reload(); }
        else if (!ctrl) return;
        else if (e.Key == Key.T) { e.Handled = true; if (!shift) await Open(Home); else if (_closed.Count > 0) await Open(_closed.Pop()); }
        else if (e.Key == Key.W) { e.Handled = true; if (Current is { } t) Close(t); }
        else if (e.Key == Key.N && shift) { e.Handled = true; new MainWindow(true).Show(); }
        else if (e.Key == Key.D) { e.Handled = true; ToggleMark(); }
        else if (e.Key == Key.H) { e.Handled = true; ShowHistory(); }
        else if (e.Key == Key.J) { e.Handled = true; Current?.View?.CoreWebView2?.OpenDefaultDownloadDialog(); }
        else if (e.Key == Key.L) { e.Handled = true; if (_full) FullScreen(false); Address.Focus(); Address.SelectAll(); }
        else if (e.Key == Key.Tab) { e.Handled = true; Tabs.SelectedIndex = (Tabs.SelectedIndex + (shift ? _tabs.Count - 1 : 1)) % _tabs.Count; }
    }

    async void NewClick(object s, RoutedEventArgs e) => await Open(Home);
    void CloseClick(object s, RoutedEventArgs e) { if (((FrameworkElement)s).DataContext is Tab t) Close(t); }
    void BackClick(object s, RoutedEventArgs e) => Current?.View?.CoreWebView2?.GoBack();
    void FwdClick(object s, RoutedEventArgs e) => Current?.View?.CoreWebView2?.GoForward();
    void ReloadClick(object s, RoutedEventArgs e) => Current?.View?.CoreWebView2?.Reload();
}
