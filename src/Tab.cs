using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lumen
{
    /// Одна вкладка. Рушій (View) з'являється лише коли відкрито справжній сайт,
    /// і зникає, коли вкладка засинає.
    public partial class Tab
    {
        public MainWindow Window;
        public Tab Opener;
        public TabGroup Group;
        public double Mb;                      // пам'ять цієї вкладки
        public ImageSource Thumb;               // маленький знімок сторінки для Ctrl+Пробіл
        public readonly bool Private;
        public string Url = Urls.NewTab, Title = "Початок";
        public bool Pinned, Loading, Audio, Muted, Asleep;
        public ImageSource Icon;
        public WebView2 View;
        public DateTime LastUsed = DateTime.Now;
        public int Blocked, ActiveDownloads;
        public event Action<Tab> Changed;

        string _start;                          // службова сторінка, з якої почалася вкладка
        List<string> _savedBack = new List<string>();
        double _scroll = -1;
        bool _orphan, _ok, _committed, _shown;
        int _nav;
        Task<CoreWebView2> _init;
        DispatcherTimer _visit;

        public Tab(bool isPrivate) { Private = isPrivate; }

        public CoreWebView2 Core { get { try { return View?.CoreWebView2; } catch (Exception) { return null; } } }
        public bool Internal => Urls.IsInternal(Url);
        public bool Selected => Window != null && Window.Current == this;
        public bool CanBack => !Internal && (Core?.CanGoBack == true || _savedBack.Count > 0 || _start != null);
        public bool CanForward => Internal ? View != null && _committed : Core?.CanGoForward == true;
        void Raise() => Changed?.Invoke(this);

        public static string PageTitle(string url)
        {
            switch (url)
            {
                case Urls.History: return "Історія";
                case Urls.Bookmarks: return "Закладки";
                case Urls.Downloads: return "Завантаження";
                case Urls.Settings: return "Налаштування";
                case Urls.Load: return "Навантаження";
                default: return "Початок";
            }
        }

        public void Begin(string page) { Url = page; Title = PageTitle(page); Raise(); }

        public void Restore(SavedTab s)
        {
            Url = s.Url; Pinned = s.Pinned;
            Title = Internal ? PageTitle(Url) : string.IsNullOrEmpty(s.Title) ? Urls.Pretty(Url) : s.Title;
            Asleep = !Internal;
            Icon = Icons.Get(Url); Name = s.Name; if (s.Every > 0) SetEvery(s.Every);
        }

        public async void Navigate(string url)
        {
            int nav = ++_nav;
            if (Urls.IsInternal(url)) { ShowInternal(url); return; }
            if (Internal) { if (Url == Urls.NewTab) _start = Url; else _start = _start ?? Url; }
            Asleep = false; Loading = true; Url = url;
            if (Core == null || !_committed) { Title = Urls.Pretty(url); Icon = Icons.Get(url); }
            Raise(); Window?.Refresh(this);
            var core = await EnsureCore();
            if (core == null || nav != _nav) return;
            try { core.Navigate(url); }
            catch (ArgumentException) { core.Navigate(Urls.Search(url)); }
        }

        void ShowInternal(string url)
        {
            Url = url; Title = PageTitle(url); Icon = null; Loading = false; Asleep = false;
            Raise(); Window?.Refresh(this);
            if (View != null) Hush();
        }

        // Сайт під службовою сторінкою не має грати чи працювати далі
        async void Hush() { try { await Task.Delay(300); if (Internal && Core != null) await Core.TrySuspendAsync(); } catch (Exception) { } }

        public void Wake() { if (Asleep && !Internal) { var s = _scroll; Navigate(Url); _scroll = s; } }

        public void Back()
        {
            if (Internal) return;
            if (Core?.CanGoBack == true) Core.GoBack();
            else if (_savedBack.Count > 0) { var u = _savedBack[_savedBack.Count - 1]; _savedBack.RemoveAt(_savedBack.Count - 1); Navigate(u); }
            else if (_start != null) ShowInternal(_start);
        }

        public void Forward()
        {
            if (Internal)
            {
                if (!CanForward || Core == null) return;
                try { if (Core.IsSuspended) Core.Resume(); } catch (Exception) { }
                Url = Core.Source; Title = Core.DocumentTitle; Icon = Icons.Get(Url);
                Raise(); Window?.Refresh(this);
            }
            else if (Core?.CanGoForward == true) Core.GoForward();
        }

        public void Reload(bool hard = false)
        {
            if (Internal) { Window?.Refresh(this); return; }
            if (Core == null) { Asleep = true; Wake(); return; }
            if (hard) _ = Core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}"); else Core.Reload();
        }
        public void Stop() { Core?.Stop(); Loading = false; Raise(); }

        /// Готує рушій наперед, поки людина ще набирає адресу
        public void PrewarmIf(bool here) { if (here || Url == Urls.NewTab) Prewarm(); }
        public void Weigh(double mb) { if (Mb == mb || Mb > 0 && mb > 0 && Math.Abs(Mb - mb) < 2) return; Mb = mb; Raise(); }

        /// Знімок видимої сторінки. Живе лише в пам'яті програми, на диск не пишеться.
        public async void Snap(Action done = null)
        {
            var c = Core;
            if (c == null || !Selected || Internal || Loading) return;
            try
            {
                using (var m = new MemoryStream())
                {
                    await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, m);
                    if (m.Length == 0) return;
                    m.Position = 0;
                    var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 340; i.StreamSource = m; i.EndInit(); i.Freeze();
                    Thumb = i; done?.Invoke();
                }
            }
            catch (Exception) { }
        }

        public void Prewarm() { if (View == null) _ = EnsureCore(); }

        public Task<CoreWebView2> EnsureCore() => _init ?? (_init = Init());

        async Task<CoreWebView2> Init()
        {
            var view = new WebView2 { Visibility = Visibility.Hidden };
            var c = Theme.Get(Window, "Bg");
            view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
            View = view;
            view.GotFocus += (s, e) => Window?.ViewFocused();
            view.ZoomFactorChanged += (s, e) => { if (Native.Down(0x11) && !Loading && Selected) KeepZoom(); Window?.SyncZoom(this); };
            Window.AddView(this);
            if (Selected && !Internal) Window.Refresh(this);
            try
            {
                var env = await Engine.Env();
                if (View != view) return null;
                var o = env.CreateCoreWebView2ControllerOptions();
                o.IsInPrivateModeEnabled = Private;
                await view.EnsureCoreWebView2Async(env, o);
                if (View != view) return null;
                if (!Private) await Guard.Ready(view.CoreWebView2, env);
                if (View != view) return null;
                Wire(view.CoreWebView2, env);
                return view.CoreWebView2;
            }
            catch (Exception ex)
            {
                if (View == view)
                {
                    Release(); Asleep = !Internal; Loading = false; Raise();
                    Engine.Reset();
                    Window?.EngineFailed(ex);
                }
                return null;
            }
        }

        void Wire(CoreWebView2 core, CoreWebView2Environment env)
        {
            var st = core.Settings;
            st.IsPasswordAutosaveEnabled = !Private;      // паролі зберігає сам рушій, зашифровано
            st.IsGeneralAutofillEnabled = !Private;
            st.AreHostObjectsAllowed = false;
            st.IsWebMessageEnabled = false;
            core.Profile.PreferredColorScheme = Theme.Dark || Private ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            core.IsMuted = Quiet; _zoomHost = null; _dark = false; SyncDark();
            core.PermissionRequested += (s, e) => Permit(e);
            core.ContextMenuRequested += (s, e) => Window?.PageContext(this, env, e);
            if (Private || !Guard.Full) AdBlock.Attach(core, env, this);

            core.NavigationStarting += (s, e) => { Loading = true; Reading = false; DropAsks(); _again?.Stop(); Blocked = 0; _shown = false; Native.GetAsyncKeyState(4); Raise(); };
            core.ContentLoading += (s, e) => { if (!_shown) { _shown = true; if (View != null) View.DefaultBackgroundColor = System.Drawing.Color.White; } };
            core.SourceChanged += (s, e) =>
            {
                if (core.Source == "about:blank" && !_committed) return;
                _committed = true;
                if (Internal) return;
                Url = core.Source; SyncZoom(); SyncDark(); if (core.IsMuted != Quiet) core.IsMuted = Quiet; Raise(); Visited(); Window?.SessionChanged();
            };
            core.NavigationCompleted += (s, e) =>
            {
                Loading = false; _ok = e.IsSuccess; Loaded(e.IsSuccess, e.WebErrorStatus);
                Raise(); Visited(); SnapSoon();
                if (!Private && e.IsSuccess) _ = Profiles.Notice(core);
                if (_scroll > 0 && e.IsSuccess)
                {
                    var y = ((int)_scroll).ToString(); _scroll = -1;
                    _ = core.ExecuteScriptAsync("(()=>{let n=0,t=setInterval(()=>{scrollTo(0," + y + ");if(Math.abs(scrollY-" + y + ")<4||++n>20)clearInterval(t)},100)})()");
                }
            };
            core.DocumentTitleChanged += (s, e) => { if (Internal) return; Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? Urls.Pretty(Url) : core.DocumentTitle; Raise(); Visited(); Window?.SessionChanged(); };
            core.HistoryChanged += (s, e) => Raise();
            core.IsDocumentPlayingAudioChanged += (s, e) => { Audio = core.IsDocumentPlayingAudio; Raise(); };
            core.FaviconChanged += async (s, e) =>
            {
                try
                {
                    var page = core.Source;
                    if (string.IsNullOrEmpty(core.FaviconUri)) return;
                    using (var f = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                    using (var m = new MemoryStream())
                    {
                        await f.CopyToAsync(m);
                        if (m.Length == 0) return;
                        var img = Icons.Put(page, m.ToArray(), !Private);
                        if (!Internal && img != null && Urls.Host(page) == Urls.Host(Url)) { Icon = img; Raise(); }
                    }
                }
                catch (Exception) { }
            };
            core.NewWindowRequested += async (s, e) =>
            {
                e.Handled = true;
                var uri = e.Uri;
                if (!e.IsUserInitiated) { Window?.PopupBlocked(uri); return; }
                if (AdBlock.OnFor(Url) && AdBlock.Listed(Urls.Host(uri))) return;      // рекламна вкладка за кліком
                bool back = Native.Down(0x11) && !Native.Down(0x10) || (Native.GetAsyncKeyState(4) & 0x8001) != 0;
                var def = e.GetDeferral();
                try
                {
                    var t = Window.OpenTab(null, !back, this);
                    t.Url = string.IsNullOrEmpty(uri) ? "about:blank" : uri; t.Title = Urls.Pretty(uri); t.Loading = true; t.Raise(); t.Window.Refresh(t);
                    var c = await t.EnsureCore();
                    if (c != null) e.NewWindow = c;     // зберігає зв'язок зі сторінкою: потрібно для входу через Google тощо
                }
                finally { def.Complete(); }
            };
            core.WindowCloseRequested += (s, e) => Window?.CloseTab(this);
            core.ContainsFullScreenElementChanged += (s, e) => { if (Selected) Window.SetFullScreen(core.ContainsFullScreenElement, true); };
            core.DownloadStarting += (s, e) =>
            {
                Downloads.Start(this, e);
                Loading = false;
                if (_committed && !Internal) { Url = core.Source; Title = core.DocumentTitle; Icon = Icons.Get(Url); }
                Raise(); Window?.DownloadStarted();
                // Вкладка, яка відкрилася лише заради файлу, більше не потрібна
                if (!_committed && Window != null && Window.Tabs.Count > 1) { var w = Window; w.Dispatcher.BeginInvoke(new Action(() => w.CloseTab(this, false))); }
                else if (!_committed && !Internal) ShowInternal(_start ?? Urls.NewTab);
            };
            core.ProcessFailed += (s, e) =>
            {
                var kind = e.ProcessFailedKind;
                if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited) { App.EngineDied(); return; }
                if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    View?.Dispatcher.BeginInvoke(new Action(() => { Loading = false; Release(); Asleep = !Internal; Raise(); if (Selected) Window.TabCrashed(this); }));
            };
        }

        public async void SnapSoon() { int n = _nav; await Task.Delay(2500); if (n == _nav) Snap(); }

        // Записуємо відвідування з паузою: так ловимо й переходи всередині YouTube чи TikTok
        void Visited()
        {
            if (Private || Internal || !Urls.IsWeb(Url)) return;
            if (_visit == null)
            {
                _visit = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
                _visit.Tick += (s, e) => { _visit.Stop(); if (_ok && !Internal && View != null && Urls.IsWeb(Url)) Store.AddVisit(Url, Title); };
            }
            _visit.Stop(); _visit.Start();
        }

        const string Dirty = "[...document.querySelectorAll('input,textarea')].some(e=>!['hidden','search','checkbox','radio','button','submit','range','color'].includes(e.type)&&e.value&&e.value!=e.defaultValue)||[...document.querySelectorAll('[contenteditable=\"\"],[contenteditable=true]')].some(e=>e.innerText.trim())";

        [System.Runtime.Serialization.DataContract] class NavHistory
        {
            [System.Runtime.Serialization.DataMember] public int currentIndex { get; set; }
            [System.Runtime.Serialization.DataMember] public List<NavEntry> entries { get; set; }
        }
        [System.Runtime.Serialization.DataContract] class NavEntry { [System.Runtime.Serialization.DataMember] public string url { get; set; } }

        static async Task<string> Limit(Task<string> t) => await Task.WhenAny(t, Task.Delay(3000)) == t ? t.Result : null;

        /// Приспати: зберегти місце на сторінці й історію «назад», звільнити пам'ять.
        public async Task<bool> Sleep(bool force = false)
        {
            var core = Core; var view = View;
            if (core == null || Internal || Selected || ActiveDownloads > 0) return false;
            if (!force && (Loading || Audio || Every > 0 || Asks.Count > 0)) return false;
            try
            {
                if (core.IsSuspended) core.Resume();
                if (!force && await Limit(core.ExecuteScriptAsync(Dirty)) != "false") return false;   // є недописаний текст
                var y = await Limit(core.ExecuteScriptAsync("scrollY"));
                var h = await Limit(core.CallDevToolsProtocolMethodAsync("Page.getNavigationHistory", "{}"));
                if (View != view || Selected || Internal || ActiveDownloads > 0 || !force && Audio) return false;
                double.TryParse(y, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out _scroll);
                if (h != null)
                    using (var m = new MemoryStream(Encoding.UTF8.GetBytes(h)))
                    {
                        var n = (NavHistory)new DataContractJsonSerializer(typeof(NavHistory)).ReadObject(m);
                        _savedBack.AddRange(n.entries.Take(n.currentIndex).Select(x => x.url).Where(Urls.IsWeb));
                        if (_savedBack.Count > 50) _savedBack.RemoveRange(0, _savedBack.Count - 50);
                    }
            }
            catch (Exception) { if (View != view || Selected) return false; }
            var keep = _scroll;
            Release();
            _scroll = keep; Asleep = true; Loading = false; Audio = false; Mb = 0;
            Raise();
            return true;
        }

        /// Перший крок до сну: сторінка завмирає, але лишається в пам'яті й оживає миттєво
        public async Task Freeze()
        {
            var c = Core;
            if (c == null || Selected || Loading || Audio || Every > 0 || ActiveDownloads > 0) return;
            try { if (!c.IsSuspended) await c.TrySuspendAsync(); } catch (Exception) { }
        }

        void Release()
        {
            _visit?.Stop(); _again?.Stop(); DropAsks(); Reading = false; _zoomHost = null; _dark = false;
            var v = View; View = null; _init = null; _committed = false; _ok = false; _nav++;
            if (v == null) return;
            Window?.RemoveView(v);
            try { v.Dispose(); } catch (Exception) { }
        }

        /// Закрити назавжди. Якщо ще йде завантаження файлу, рушій доживе до його кінця.
        public void Close()
        {
            _every?.Stop();
            if (ActiveDownloads > 0 && View != null) { _orphan = true; try { View.CoreWebView2.IsMuted = true; } catch (Exception) { } Window?.RemoveView(View); Window = null; return; }
            Release(); Window = null;
        }
        public void ReleaseIfOrphan() { if (_orphan && ActiveDownloads <= 0) Application.Current.Dispatcher.BeginInvoke(new Action(Release)); }
        public void EngineDied() { if (View == null) return; Release(); Asleep = !Internal; Loading = false; Audio = false; Raise(); }
    }

    static class Icons
    {
        static readonly Dictionary<string, ImageSource> _all = new Dictionary<string, ImageSource>();
        static readonly string Dir = Path.Combine(Store.Dir, "Icons");

        public static ImageSource Get(string url)
        {
            var h = Urls.Host(url);
            if (h == "") return null;
            if (_all.TryGetValue(h, out var i)) return i;
            try { var f = Path.Combine(Dir, h + ".png"); if (File.Exists(f)) i = Decode(File.ReadAllBytes(f)); } catch (Exception) { }
            return _all[h] = i;
        }

        public static ImageSource Put(string url, byte[] png, bool save)
        {
            var h = Urls.Host(url);
            if (h == "") return null;
            var img = Decode(png);
            if (!save) return img;
            _all[h] = img;
            try { Directory.CreateDirectory(Dir); File.WriteAllBytes(Path.Combine(Dir, h + ".png"), png); } catch (Exception) { }
            return img;
        }

        static ImageSource Decode(byte[] b)
        {
            var i = new BitmapImage();
            i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 64; i.StreamSource = new MemoryStream(b); i.EndInit(); i.Freeze();
            return i;
        }

        public static void Clear() { _all.Clear(); try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch (Exception) { } }
    }
}
