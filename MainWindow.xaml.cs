using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Astrix;

public class Tab : INotifyPropertyChanged
{
    string _title = "Нова вкладка";
    public string Title { get => _title; set { _title = value; PropertyChanged?.Invoke(this, new(nameof(Title))); } }
    public WebView2 View { get; } = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(10, 18, 51) };
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    const string Home = "https://www.google.com/?hl=uk";
    readonly ObservableCollection<Tab> _tabs = new();
    readonly Stack<string> _closed = new();
    Task<CoreWebView2Environment>? _env;
    bool _full; WindowState _before;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    Tab? Current => Tabs.SelectedItem as Tab;

    public MainWindow()
    {
        InitializeComponent();
        Tabs.ItemsSource = _tabs;
        SourceInitialized += (_, _) => { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, 4); };
        PreviewKeyDown += Keys;
        Loaded += async (_, _) => await Open(Home);
    }

    Task<CoreWebView2Environment> Env() => _env ??= CoreWebView2Environment.CreateAsync(null,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Astrix", "Profile"),
        new CoreWebView2EnvironmentOptions { Language = "uk" });

    async Task Open(string url)
    {
        var tab = new Tab();
        Pages.Children.Add(tab.View);
        _tabs.Add(tab);
        Tabs.SelectedItem = tab;
        try
        {
            await tab.View.EnsureCoreWebView2Async(await Env());
            var core = tab.View.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled = true;
            core.DocumentTitleChanged += (_, _) => { tab.Title = core.DocumentTitle; Sync(); };
            core.SourceChanged += (_, _) => Sync();
            core.HistoryChanged += (_, _) => Sync();
            core.NewWindowRequested += async (_, e) => { e.Handled = true; await Open(e.Uri); };
            core.WindowCloseRequested += (_, _) => Close(tab);
            core.ContainsFullScreenElementChanged += (_, _) => FullScreen(core.ContainsFullScreenElement);
            core.Navigate(url);
            if (url == Home && Current == tab) { Address.Focus(); }
        }
        catch (Exception ex)
        {
            if (_tabs.Contains(tab)) MessageBox.Show("Не вдалося запустити WebView2.\n" + ex.Message, "Astrix");
        }
    }

    void Close(Tab tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0) return;
        var url = tab.View.Source?.ToString();
        if (url != null) _closed.Push(url);
        bool selected = Current == tab;
        _tabs.RemoveAt(i);
        Pages.Children.Remove(tab.View);
        tab.View.Dispose();
        if (_tabs.Count == 0) base.Close();
        else if (selected) Tabs.SelectedIndex = Math.Min(i, _tabs.Count - 1);
    }

    void Sync()
    {
        var view = Current?.View;
        BackBtn.IsEnabled = view?.CoreWebView2?.CanGoBack == true;
        FwdBtn.IsEnabled = view?.CoreWebView2?.CanGoForward == true;
        if (!Address.IsKeyboardFocused) Address.Text = view?.Source?.ToString() ?? "";
        Title = Current == null ? "Astrix" : Current.Title + " — Astrix";
    }

    void TabChanged(object s, SelectionChangedEventArgs e)
    {
        foreach (var t in _tabs) t.View.Visibility = t == Current ? Visibility.Visible : Visibility.Collapsed;
        Keyboard.ClearFocus();
        Sync();
    }

    static string ToUrl(string text)
    {
        if (text.Contains("://")) return text;
        bool site = !text.Contains(' ') && (text.Contains('.') || text.StartsWith("localhost"));
        return site ? "https://" + text : "https://www.google.com/search?q=" + Uri.EscapeDataString(text);
    }

    void AddressKey(object s, KeyEventArgs e)
    {
        var text = Address.Text.Trim();
        if (e.Key != Key.Enter || text.Length == 0 || Current?.View.CoreWebView2 is not { } core) return;
        try { core.Navigate(ToUrl(text)); }
        catch (ArgumentException) { core.Navigate("https://www.google.com/search?q=" + Uri.EscapeDataString(text)); }
        Current.View.Focus();
    }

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
        else if (e.Key == Key.F5) { e.Handled = true; Current?.View.CoreWebView2?.Reload(); }
        else if (!ctrl) return;
        else if (e.Key == Key.T) { e.Handled = true; if (!shift) await Open(Home); else if (_closed.Count > 0) await Open(_closed.Pop()); }
        else if (e.Key == Key.W) { e.Handled = true; if (Current is { } t) Close(t); }
        else if (e.Key == Key.L) { e.Handled = true; if (_full) FullScreen(false); Address.Focus(); Address.SelectAll(); }
        else if (e.Key == Key.Tab) { e.Handled = true; Tabs.SelectedIndex = (Tabs.SelectedIndex + (shift ? _tabs.Count - 1 : 1)) % _tabs.Count; }
    }

    async void NewClick(object s, RoutedEventArgs e) => await Open(Home);
    void CloseClick(object s, RoutedEventArgs e) { if (((FrameworkElement)s).DataContext is Tab t) Close(t); }
    void BackClick(object s, RoutedEventArgs e) => Current?.View.CoreWebView2?.GoBack();
    void FwdClick(object s, RoutedEventArgs e) => Current?.View.CoreWebView2?.GoForward();
    void ReloadClick(object s, RoutedEventArgs e) => Current?.View.CoreWebView2?.Reload();
}
