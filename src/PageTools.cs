using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace Lumen
{
    /// Запит сайту на доступ: камера, мікрофон, місце, сповіщення
    public class SiteAsk
    {
        public string Host, Text, Glyph; public CoreWebView2PermissionRequestedEventArgs E; public CoreWebView2Deferral Wait;
        /// null: закрили без відповіді, рушій нічого не запам'ятовує
        public void Answer(bool? yes)
        {
            try { E.State = yes == true ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; E.SavesInProfile = yes != null; E.Handled = true; Wait.Complete(); } catch (Exception) { }
        }
        public static (string name, string ask, string glyph)? About(CoreWebView2PermissionKind k)
        {
            switch (k)
            {
                case CoreWebView2PermissionKind.Camera: return ("Камера", "хоче користуватися камерою", "\uE722");
                case CoreWebView2PermissionKind.Microphone: return ("Мікрофон", "хоче користуватися мікрофоном", "\uE720");
                case CoreWebView2PermissionKind.Geolocation: return ("Ваше місце", "хоче знати, де ви зараз", "\uE81D");
                case CoreWebView2PermissionKind.Notifications: return ("Сповіщення", "хоче надсилати сповіщення", "\uEA8F");
                case CoreWebView2PermissionKind.ClipboardRead: return ("Скопійоване", "хоче читати те, що ви скопіювали", "\uE77F");
                case CoreWebView2PermissionKind.OtherSensors: return ("Датчики руху", "хоче бачити датчики руху", "\uE957");
                case CoreWebView2PermissionKind.WindowManagement: return ("Вікна", "хоче відкривати вікна на всіх екранах", "\uE78B");
                case CoreWebView2PermissionKind.LocalFonts: return ("Шрифти", "хоче бачити шрифти комп'ютера", "\uE8D2");
                default: return null;
            }
        }
        public static string Name(CoreWebView2PermissionKind k) => About(k)?.name ?? (k == CoreWebView2PermissionKind.MultipleAutomaticDownloads ? "Кілька файлів одразу" : k == CoreWebView2PermissionKind.Autoplay ? "Відео само вмикається" : k == CoreWebView2PermissionKind.FileReadWrite ? "Зміна файлів" : k == CoreWebView2PermissionKind.MidiSystemExclusiveMessages ? "Музичні пристрої" : "Інший дозвіл");
    }

    static class Files
    {
        /// Вільна назва в папці завантажень: «назва.png», «назва (2).png»
        public static string Fresh(string name, string ext)
        {
            var dir = Native.DownloadsFolder(); Directory.CreateDirectory(dir);
            name = Regex.Replace(string.Concat((name ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)), @"\s+", " ").Trim(' ', '.'); if (name.Length > 80) name = name.Substring(0, 80).Trim(); if (name == "") name = "Сторінка";
            var f = Path.Combine(dir, name + ext); for (int i = 2; File.Exists(f); i++) f = Path.Combine(dir, name + " (" + i + ")" + ext); return f;
        }
        public static void Reveal(string f) { try { if (File.Exists(f)) Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch (Exception) { } }
        public static string Resource(string name) { using (var r = new StreamReader(typeof(Files).Assembly.GetManifestResourceStream(name))) return r.ReadToEnd(); }
    }

    /// Дії зі сторінкою
    public partial class MainWindow
    {
        static MenuItem More(MenuItem i) { i.InputGestureText = "\u203A"; return i; }
        void Page_Click(object s, RoutedEventArgs e) => PageMenu(PageBtn);
        public void PageMenu(UIElement at)
        {
            var t = Current; if (t == null || t.Internal) return; var h = Urls.Host(t.Url); bool web = h != "";
            var l = new List<object>
            {
                Item(t.Reading ? "Вийти з режиму читання" : "Режим читання", "\uE736", () => _ = Reader(), "F9"),
                Item("Перекласти українською", "\uF2B7", Translate, null, web && h != "localhost"),
                Item("Відео поверх інших вікон", "\uE8A7", () => _ = Pip()),
                More(Item("Швидкість відео", "\uEC4A", () => ShowMenu(at, new[] { .5, .75, 1, 1.25, 1.5, 1.75, 2, 2.5 }.Select(x => (object)Item(x == 1 ? "Звичайна" : x.ToString("0.##", Uk) + "×", "\uEC4A", () => _ = Speed(x)))))),
                new Separator(),
                Item("Знімок видимої частини", "\uE722", () => _ = Capture(false), "Ctrl+Shift+S"),
                Item("Знімок усієї сторінки", "\uE9A6", () => _ = Capture(true)),
                Item("Зберегти як PDF", "\uEA90", () => _ = SavePdf()),
                Item("Зберегти сторінку", "\uE74E", SavePage, "Ctrl+S"),
                Item("Друк", "\uE749", () => t.Core?.ShowPrintUI(), "Ctrl+P"),
                new Separator(),
                Item("Копіювати посилання без стеження", "\uE71B", CopyClean, "Ctrl+Shift+C"),
                Item("QR-код для телефону", "\uED14", ShowQr, null, web),
                Item("Знайти на сторінці", "\uE721", OpenFind, "Ctrl+F"),
                new Separator(),
                More(Item(t.Every > 0 ? "Оновлюється кожні " + t.Every + " хв" : "Оновлювати самостійно", "\uE895", () => EveryMenu(t, at))),
                Item(!Store.Settings.DarkPages ? "Затемнювати світлі сайти" : Store.Settings.DarkSkip.Contains(h) ? "Знову затемнювати цей сайт" : "Не затемнювати цей сайт", "\uE708", () => ToggleDark(h), null, web),
            };
            ShowMenu(at, l, false);
        }
        internal static readonly CultureInfo Uk = new CultureInfo("uk-UA");
        void EveryMenu(Tab t, UIElement at) => ShowMenu(at, new[] { 0, 1, 2, 5, 15, 30, 60 }.Where(m => m > 0 || t.Every > 0).Select(m => (object)Item(m == 0 ? "Не оновлювати" : "Кожні " + m + " хв", m == 0 ? "\uE711" : "\uE895", () => { t.SetEvery(m); Toast(m == 0 ? "Сторінка більше не оновлюється сама" : "Сторінка оновлюватиметься кожні " + m + " хв"); })));

        // ---------- читання ----------

        static string _readerJs;
        string ReaderLook()
        {
            var s = Store.Settings; string[] c = s.ReaderTheme == "light" ? new[] { "#ffffff", "#1b2447", "#56648f", "#1f54d6", "#d5def5" } : s.ReaderTheme == "warm" ? new[] { "#f4ead6", "#3a2f22", "#75654e", "#8a4b12", "#dccdb0" } : new[] { "#0e1632", "#dfe7ff", "#a9b7e6", "#7fb2ff", "#2a3a77" };
            return "{'--size':'" + s.ReaderSize + "px','--bg':'" + c[0] + "','--fg':'" + c[1] + "','--soft':'" + c[2] + "','--link':'" + c[3] + "','--line':'" + c[4] + "'}";
        }
        public async Task<bool> Reader()
        {
            var t = Current; if (t?.Core == null || t.Internal) return false;
            if (_readerJs == null) _readerJs = "(()=>{let module;" + Files.Resource("readability") + "\nconst out=" + Files.Resource("reader").Trim() + "\n;return out})()";
            var r = ""; try { r = await t.Core.ExecuteScriptAsync(_readerJs.Replace("(SET)", "(" + ReaderLook() + ")")); } catch (Exception ex) { App.Log(ex); }
            t.Reading = r == "\"ok\""; if (r != "\"ok\"" && r != "\"off\"") Toast("На цій сторінці немає статті, яку можна показати окремо");
            if (t == Current) SyncBar(); return t.Reading;
        }
        async void ReaderSet(Action<Settings> change)
        {
            change(Store.Settings); Store.SaveSettings(); if (Current?.Core == null) return;
            try { await Current.Core.ExecuteScriptAsync("(()=>{const h=document.getElementById('lumen-reader'),s=" + ReaderLook() + ";if(h)for(const k in s)h.style.setProperty(k,s[k])})()"); } catch (Exception) { }
        }
        void ReadLess_Click(object s, RoutedEventArgs e) => ReaderSet(x => x.ReaderSize = Math.Max(14, x.ReaderSize - 2));
        internal void ReadMore_Click(object s, RoutedEventArgs e) => ReaderSet(x => x.ReaderSize = Math.Min(34, x.ReaderSize + 2));
        void ReadDark_Click(object s, RoutedEventArgs e) => ReaderSet(x => x.ReaderTheme = "dark");
        void ReadLight_Click(object s, RoutedEventArgs e) => ReaderSet(x => x.ReaderTheme = "light");
        internal void ReadWarm_Click(object s, RoutedEventArgs e) => ReaderSet(x => x.ReaderTheme = "warm");
        void ReadClose_Click(object s, RoutedEventArgs e) => _ = Reader();

        // ---------- відео ----------

        const string Videos = "const all=[];const walk=d=>{all.push(...d.querySelectorAll('video'));for(const f of d.querySelectorAll('iframe'))try{f.contentDocument&&walk(f.contentDocument)}catch(e){}};walk(document);";
        const string PipJs = "(async()=>{" + Videos + "if(document.pictureInPictureElement){await document.exitPictureInPicture();return 'pip-off'}const v=all.filter(x=>x.readyState>0).sort((a,b)=>(!b.paused-!a.paused)||b.clientWidth*b.clientHeight-a.clientWidth*a.clientHeight)[0];if(!v)return 'pip-none';v.removeAttribute('disablepictureinpicture');try{await v.requestPictureInPicture();return 'pip-ok'}catch(e){return 'pip-err '+e.message}})()";
        public async Task<string> Pip()
        {
            var t = Current; if (t?.Core == null || t.Internal) return "";
            var r = await t.Everywhere(PipJs, x => x.Contains("pip-ok") || x.Contains("pip-off"));
            var hit = r.FirstOrDefault(x => x.Contains("pip-ok") || x.Contains("pip-off")) ?? r.FirstOrDefault(x => x.Contains("pip-err")) ?? "";
            if (hit == "") Toast("На сторінці немає відео. Якщо воно ще не почалося, натисніть «Грати»"); else if (hit.Contains("pip-err")) Toast("Це відео не можна винести в окреме вікно");
            return hit;
        }
        public async Task<string> Speed(double x)
        {
            var t = Current; if (t?.Core == null || t.Internal) return "";
            var r = await t.Everywhere("(()=>{" + Videos + "for(const v of all)v.playbackRate=v.defaultPlaybackRate=" + x.ToString(CultureInfo.InvariantCulture) + ";return 'n'+all.length})()", null);
            bool any = r.Any(z => Regex.IsMatch(z, "\"n[1-9]")); Toast(any ? "Швидкість відео: " + x.ToString("0.##", Uk) : "На сторінці немає відео"); return string.Join("|", r);
        }

        // ---------- переклад, знімки, збереження ----------

        void Translate() { if (Current != null && Urls.IsWeb(Current.Url)) OpenTab("https://translate.google.com/translate?sl=auto&tl=uk&hl=uk&u=" + Uri.EscapeDataString(Current.Url), true, Current); }
        internal void TranslateText(string s) => OpenTab("https://translate.google.com/?sl=auto&tl=uk&op=translate&text=" + Uri.EscapeDataString(s.Length > 1500 ? s.Substring(0, 1500) : s), true, Current);

        string FileTitle() => Current.Shown;
        public async Task<string> Capture(bool whole)
        {
            var c = Current?.Core; if (c == null || Current.Internal) return null;
            try
            {
                var file = Files.Fresh("Знімок " + FileTitle(), ".png"); byte[] png;
                if (!whole) using (var m = new MemoryStream()) { await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, m); png = m.ToArray(); }
                else
                {
                    var size = Regex.Match(await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"), "\"cssContentSize\":\\{([^}]*)\\}").Groups[1].Value;
                    double N(string k) => double.Parse(Regex.Match(size, "\"" + k + "\":([\\d.]+)").Groups[1].Value, CultureInfo.InvariantCulture);
                    var r = await c.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", string.Format(CultureInfo.InvariantCulture, "{{\"format\":\"png\",\"captureBeyondViewport\":true,\"clip\":{{\"x\":0,\"y\":0,\"width\":{0},\"height\":{1},\"scale\":1}}}}", Math.Min(8000, N("width")), Math.Min(16000, N("height"))));
                    int a = r.IndexOf("\"data\":\"") + 8; png = Convert.FromBase64String(r.Substring(a, r.IndexOf('"', a) - a));
                }
                if (png.Length == 0) throw new IOException("порожній знімок");
                await Task.Run(() => File.WriteAllBytes(file, png));
                bool copied = false;
                if (!whole) try { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.StreamSource = new MemoryStream(png); i.EndInit(); i.Freeze(); Clipboard.SetImage(i); copied = true; } catch (Exception) { }
                Toast(copied ? "Знімок збережено й скопійовано" : "Знімок збережено в «Завантаження»", "Показати", () => Files.Reveal(file)); return file;
            }
            catch (Exception ex) { App.Log(ex); Toast("Не вдалося зробити знімок"); return null; }
        }
        public async Task<string> SavePdf()
        {
            var c = Current?.Core; if (c == null || Current.Internal) return null;
            var file = Files.Fresh(FileTitle(), ".pdf"); bool ok = false;
            try { ok = await c.PrintToPdfAsync(file); } catch (Exception ex) { App.Log(ex); }
            if (ok) Toast("PDF збережено в «Завантаження»", "Показати", () => Files.Reveal(file)); else Toast("Не вдалося зберегти PDF");
            return ok ? file : null;
        }
        async void SavePage() { var c = Current?.Core; if (c == null || Current.Internal) return; try { await c.ShowSaveAsUIAsync(); } catch (Exception ex) { App.Log(ex); Toast("Цю сторінку не можна зберегти"); } }

        void CopyClean() { if (Current != null && !Current.Internal) Copy(Links.Clean(Current.Url), "Посилання скопійовано"); }
        void ShowQr()
        {
            var link = Links.Clean(Current.Url); var m = Qr.Make(link); if (m == null || link.Length > 1200) { Toast("Посилання задовге для QR-коду"); return; }
            var p = new StackPanel(); p.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(18), HorizontalAlignment = HorizontalAlignment.Center, Child = new QrView(m) });
            p.Children.Add(Ui.Text("Наведіть камеру телефону", 15, true)); (p.Children[1] as FrameworkElement).Margin = new Thickness(0, 14, 0, 0); p.Children.Add(Ui.Note(Urls.Host(link) + " відкриється на телефоні. Код створено на цьому комп'ютері."));
            ShowPanel(PageBtn, p, 300);
        }
        class QrView : FrameworkElement
        {
            readonly bool[,] _m; public QrView(bool[,] m) { _m = m; int n = m.GetLength(0), k = Math.Max(3, 228 / n); Width = Height = n * k; SnapsToDevicePixels = true; }
            protected override void OnRender(DrawingContext d)
            {
                int n = _m.GetLength(0); double k = Width / n; var ink = new SolidColorBrush(Color.FromRgb(10, 16, 36));
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int a = x; while (x < n && _m[y, x]) x++; if (x > a) d.DrawRectangle(ink, null, new Rect(a * k, y * k, (x - a) * k, k + .2)); }
            }
        }

        void ToggleDark(string host)
        {
            var s = Store.Settings;
            if (!s.DarkPages) { s.DarkPages = true; s.DarkSkip.Remove(host); } else if (!s.DarkSkip.Remove(host)) s.DarkSkip.Add(host);
            Store.SaveSettings(); DarkAll();
        }
        public static void DarkAll() { foreach (var t in All.SelectMany(w => w.Tabs)) t.SyncDark(); }

        // ---------- смужка завантаження ----------

        Tab _lineTab; bool _line;
        void SyncLine(Tab t)
        {
            bool on = t.Loading && !t.Internal; if (on == _line && t == _lineTab) return;
            bool swap = t != _lineTab; _line = on; _lineTab = t; double w = Math.Max(40, AddressBox.ActualWidth - 28);
            if (on)
            {
                var a = new DoubleAnimation(24, w * .86, TimeSpan.FromSeconds(9)) { EasingFunction = new ExponentialEase { Exponent = 5, EasingMode = EasingMode.EaseOut } }; Timeline.SetDesiredFrameRate(a, 30);
                LoadLine.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120))); LoadLine.BeginAnimation(WidthProperty, a);
            }
            else if (swap) { LoadLine.BeginAnimation(WidthProperty, null); LoadLine.BeginAnimation(OpacityProperty, null); }
            else { LoadLine.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(140))); LoadLine.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(140) }); }
        }

        // ---------- дозволи ----------

        void SyncAsk(Tab t)
        {
            var a = t.Asks.FirstOrDefault(); AskBar.Visibility = a == null ? Visibility.Collapsed : Visibility.Visible; if (a == null) return;
            AskIcon.Text = a.Glyph; AskText.Text = a.Host + " " + a.Text;
        }
        void AskDone(bool? yes) { var a = Current?.Asks.FirstOrDefault(); if (a == null) return; Current.Asks.RemoveAt(0); a.Answer(yes); SyncAsk(Current); }
        void AskYes_Click(object s, RoutedEventArgs e) => AskDone(true);
        internal void AskNo_Click(object s, RoutedEventArgs e) => AskDone(false);
        void AskClose_Click(object s, RoutedEventArgs e) => AskDone(null);

        void Site_Click(object s, RoutedEventArgs e) { if (Current == null || Current.Internal) { FocusAddress(); return; } Toggle(SiteBtn, () => SiteCard(Current), 360); }

        CheckBox Sw(bool on, Action<bool> set) { var c = new CheckBox { IsChecked = on, Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center }; c.Click += (s, e) => set(c.IsChecked == true); return c; }
        static DockPanel Line(string glyph, string text, UIElement side)
        {
            var d = new DockPanel { Margin = new Thickness(0, 9, 0, 0), MinHeight = 28 }; if (side != null) { DockPanel.SetDock(side, Dock.Right); d.Children.Add(side); }
            var g = Ui.Glyph(glyph, 15); g.Width = 30; d.Children.Add(g); d.Children.Add(Ui.Text(text, 14)); return d;
        }
        static void Flip(List<string> l, string h, bool has) { l.Remove(h); if (has) l.Add(h); Store.SaveSettings(); }

        UIElement SiteCard(Tab t)
        {
            var p = new StackPanel(); var h = Urls.Host(t.Url); var st = Store.Settings;
            p.Children.Add(Ui.Text(h == "" ? "Файл із цього комп'ютера" : h, 16, true));
            bool safe = t.Url.StartsWith("https://"), web = Urls.IsWeb(t.Url);
            if (web) p.Children.Add(Ui.Note(safe ? "З'єднання захищене: те, що ви надсилаєте, бачить лише цей сайт." : "З'єднання без захисту. Не вводьте тут паролі й дані карток."));
            if (h == "") return p;
            var perms = new StackPanel(); p.Children.Add(perms); _ = SitePerms(t, perms);
            p.Children.Add(Line("\uE74F", "Завжди без звуку", Sw(st.QuietSites.Contains(h), v => { Flip(st.QuietSites, h, v); foreach (var x in All.SelectMany(w => w.Tabs)) x.SyncSound(); })));
            p.Children.Add(Line("\uE708", "Присипляти вкладку", Sw(!st.NoSleep.Contains(h), v => Flip(st.NoSleep, h, !v))));
            if (st.DarkPages) p.Children.Add(Line("\uE793", "Затемнювати сайт", Sw(!st.DarkSkip.Contains(h), v => { Flip(st.DarkSkip, h, !v); DarkAll(); })));
            var b = Ui.Button("Стерти дані сайту", "Soft", async () =>
            {
                Panel.IsOpen = false; if (!Ask.Show(this, "Стерти дані " + h + "?", "Файли cookie та інше, що сайт зберіг на цьому комп'ютері, зникне. Якщо ви там увійшли, доведеться ввійти знову.", "Стерти", "Скасувати")) return;
                await t.ForgetSite(); Toast("Дані сайту стерто");
            });
            b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 16, 0, 0); p.Children.Add(b); return p;
        }
        async Task SitePerms(Tab t, StackPanel to)
        {
            try
            {
                var c = t.Core; if (c == null) return; var u = new Uri(t.Url); var origin = u.GetLeftPart(UriPartial.Authority);
                foreach (var x in (await c.Profile.GetNonDefaultPermissionSettingsAsync()).Where(x => x.PermissionOrigin.TrimEnd('/') == origin))
                {
                    var k = x.PermissionKind; to.Children.Add(Line(SiteAsk.About(k)?.glyph ?? "\uE72E", SiteAsk.Name(k), Sw(x.PermissionState == CoreWebView2PermissionState.Allow, async v => { try { await c.Profile.SetPermissionStateAsync(k, origin, v ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny); Toast("Оновіть сторінку, щоб зміна подіяла", "Оновити", () => t.Reload()); } catch (Exception) { } })));
                }
            }
            catch (Exception ex) { App.Log(ex); }
        }

        /// Усі дозволи, які ви дали чи заборонили сайтам
        public void PermsPanel(UIElement at)
        {
            var p = new StackPanel(); p.Children.Add(Ui.Text("Дозволи сайтів", 16, true)); var l = new StackPanel(); p.Children.Add(new ScrollViewer { MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = l }); ShowPanel(at, p, 400);
            async Task Fill()
            {
                l.Children.Clear();
                try
                {
                    await Engine.WithCore(async c =>
                    {
                        var all = (await c.Profile.GetNonDefaultPermissionSettingsAsync()).ToList(); if (all.Count == 0) l.Children.Add(Ui.Note("Жоден сайт поки нічого не просив.", 8));
                        foreach (var x in all.OrderBy(x => x.PermissionOrigin))
                        {
                            var o = x; var del = Ui.Button("\uE711", "TinyButton", async () => { try { await Engine.WithCore(z => z.Profile.SetPermissionStateAsync(o.PermissionKind, o.PermissionOrigin, CoreWebView2PermissionState.Default)); } catch (Exception) { } await Fill(); }); del.ToolTip = "Забути відповідь";
                            var row = Line(SiteAsk.About(o.PermissionKind)?.glyph ?? "\uE72E", Urls.Host(o.PermissionOrigin), del); row.Children.Add(new Border()); (row.Children[2] as TextBlock).Text += "\n" + SiteAsk.Name(o.PermissionKind) + ": " + (o.PermissionState == CoreWebView2PermissionState.Allow ? "дозволено" : "заборонено"); l.Children.Add(row);
                        }
                    });
                }
                catch (Exception ex) { App.Log(ex); l.Children.Add(Ui.Note("Не вдалося прочитати список.", 8)); }
            }
            _ = Fill();
        }

        // ---------- праве меню на сторінці ----------

        internal void PageContext(Tab t, CoreWebView2Environment env, CoreWebView2ContextMenuRequestedEventArgs e)
        {
            try
            {
                var m = e.MenuItems; var a = e.ContextMenuTarget; int at = 0;
                void Add(string text, Action act)
                {
                    var i = env.CreateContextMenuItem(text, null, CoreWebView2ContextMenuItemKind.Command); i.CustomItemSelected += (s, x) => Dispatcher.BeginInvoke(act); m.Insert(at++, i);
                }
                void Gap() { if (at > 0 && at < m.Count) m.Insert(at++, env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator)); }
                foreach (var x in m.Where(x => x.Name == "openLinkInNewWindow" || x.Name == "webCapture" || x.Name == "share" || x.Name == "createQrCode").ToList()) m.Remove(x);
                if (a.HasLinkUri && Urls.IsWeb(a.LinkUri))
                {
                    var u = a.LinkUri; Add("Відкрити в новій вкладці", () => OpenTab(u, false, t));
                    if (!Private) Add("Відкрити в приватному вікні", () => { var w = LastActive(true) ?? NewWindow(true); if (w.Current?.Url == Urls.NewTab) w.Current.Navigate(u); else w.OpenTab(u, true); w.Activate(); });
                    if (!Private) foreach (var p in Profiles.All.Where(p => p.Id != Profiles.Now).Take(3)) Add("Відкрити у профілі «" + Short(Profiles.Shown(p)) + "»", () => Profiles.Open(p.Id, u));
                    Add("Копіювати посилання без стеження", () => Copy(Links.Clean(u), "Посилання скопійовано")); Gap();
                }
                else if (a.HasSelection && !string.IsNullOrWhiteSpace(a.SelectionText))
                {
                    var q = Regex.Replace(a.SelectionText, @"\s+", " ").Trim();
                    Add("Шукати «" + Short(q) + "» у " + Seek.Now.Name, () => OpenTab(Urls.LooksLikeAddress(q) ? Urls.Parse(q) : Urls.Search(q.Length > 300 ? q.Substring(0, 300) : q), true, t)); Add("Перекласти українською", () => TranslateText(q)); Gap();
                }
                if (a.HasSourceUri && Urls.IsWeb(a.SourceUri) && a.Kind == CoreWebView2ContextMenuTargetKind.Image) { var u = a.SourceUri; Add("Відкрити картинку в новій вкладці", () => OpenTab(u, true, t)); Add("Знайти таку картинку в Google", () => OpenTab("https://lens.google.com/uploadbyurl?url=" + Uri.EscapeDataString(u), true, t)); Gap(); }
            }
            catch (Exception ex) { App.Log(ex); }
        }
    }
}
