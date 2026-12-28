#if SELFTEST
// Перевірки нового у версіях 0.6 і далі. У звичайну збірку не потрапляє.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lumen
{
    static partial class SelfTest
    {
        static int _hints, _ticks;
        static string Extra(string p)
        {
            switch (p)
            {
                case "/article": return "<title>Стаття</title><nav>меню меню</nav><div class=ad>РЕКЛАМА</div><article><h1>Про маяки</h1><p class=byline>Олена Світла</p>" + string.Concat(Enumerable.Range(1, 9).Select(i => "<p>Абзац " + i + ". Маяк світить кораблям уночі, щоб вони бачили берег і не наскочили на скелі, а доглядач щовечора піднімається сходами та запалює лампу.</p>")) + "</article><footer>підвал</footer>";
                case "/chat": return "<title>(7) Чат</title>чат";
                case "/geo": return "<title>Місце</title><script>window.g='wait';navigator.geolocation.getCurrentPosition(()=>g='yes',()=>g='no')</script>";
                case "/bell": return "<title>Дзвінок</title><script>window.g='wait';Notification.requestPermission().then(x=>g=x)</script>";
                case "/white": return "<title>Біла</title><body style='background:#fff;margin:0'><p>текст</p>";
                case "/tall": return "<title>Висока</title><body style='margin:0'><div style='height:3000px;background:linear-gradient(#f00,#00f)'></div>";
                case "/links": return "<title>Посилання</title><body style='margin:0'><a href='/a?utm_source=x&k=1' style='display:block;width:400px;height:60px;background:#dde'>посилання</a><p style='font-size:40px;margin:0' id=t>виділене</p>";
                case "/embed": return "<title>Вбудоване</title><h1>кіно</h1><iframe id=f allow='picture-in-picture' src='http://127.0.0.1:8377/film' width=600 height=400></iframe>";
                case "/tick": _ticks++; return "<title>Табло " + _ticks + "</title>" + _ticks;
                default: return null;
            }
        }
        static void Mouse(uint down, uint up, uint data = 0) { Native.mouse_event(down, 0, 0, data, UIntPtr.Zero); Native.mouse_event(up, 0, 0, data, UIntPtr.Zero); }
        static async Task To(UIElement e, double dx = .5, double dy = .5) { var p = e.PointToScreen(new System.Windows.Point(e.RenderSize.Width * dx, e.RenderSize.Height * dy)); Native.SetCursorPos((int)p.X, (int)p.Y); await Task.Delay(150); }
        static async Task PageAt(Tab t, int x, int y) { var p = t.View.PointToScreen(new System.Windows.Point(x, y)); Native.SetCursorPos((int)p.X, (int)p.Y); await Task.Delay(200); }
        static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var x in All<T>(c)) yield return x; } }
        static ContextMenu Menu(MainWindow w) => w.LastMenu;
        static string Texts(MainWindow w) => string.Join(" | ", Menu(w).Items.OfType<MenuItem>().Select(i => i.Header as string ?? "*"));
        static async Task Tap(MainWindow w, string start) { var i = Menu(w).Items.OfType<MenuItem>().FirstOrDefault(x => (x.Header as string)?.StartsWith(start) == true); if (i == null) { Check("пункт меню «" + start + "»", false, Texts(w)); return; } Menu(w).IsOpen = false; i.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Task.Delay(350); }

        static async Task Fresh(MainWindow w)
        {
            var s = Store.Settings; Seek.Test = B + "hint?q=";

            // калькулятор
            foreach (var (q, a) in new[] { ("12*3", "36"), ("(5+7)/2", "6"), ("200+10%", "220"), ("2^10", "1\u00A0024"), ("0,1+0,2", "0,3"), ("7:2", "3,5"), ("100-25%", "75"), ("5-(-3)", "8"), ("050-123-45-67", null), ("2026-12-28", null), ("3.14", null), ("кіт", null), ("12:30", null), ("192.168.0.1", null), ("5/0", null), ("+380 50 123", null) })
            { bool ok = Calc.Try(q, out var r); Check("рахує «" + q + "»", a == null ? !ok : ok && r == a, r ?? "не рахує"); }
            // чисті посилання
            foreach (var (u, a) in new[] { ("https://a.com/x?utm_source=1&id=5&fbclid=z", "https://a.com/x?id=5"), ("https://youtu.be/abc?si=qwe", "https://youtu.be/abc"), ("https://www.youtube.com/watch?v=1&pp=2&t=30s", "https://www.youtube.com/watch?v=1&t=30s"), ("https://a.com/?gclid=1#top", "https://a.com/#top"), ("https://a.com/?s=5", "https://a.com/?s=5") })
                Check("чисте посилання " + Urls.Pretty(a), Links.Clean(u) == a, Links.Clean(u));
            Check("пошук на YouTube з рядка", Seek.Site("yt котики", out var sure)?.Url == "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString("котики") && sure); Check("звичайне слово не заважає", Seek.Site("котики yt", out _) == null);

            // підказки пошуковика
            w.FocusAddress(); await Task.Delay(300); w.Address.Text = "кот"; w.Address.CaretIndex = 3; await Until(() => _hints > 0 && w.SuggestTitles.Contains("котики малюнок"), 5); Check("підказки пошуковика", w.SuggestTitles.Contains("котики малюнок"), string.Join(", ", w.SuggestTitles)); Shot("new-hints");
            int h0 = _hints; w.Address.Text = "bank.example.com/x"; await Task.Delay(700); Check("адреси сайтів у підказки не йдуть", _hints == h0); w.Address.Text = "12*3"; await Task.Delay(500); Check("відповідь у списку", w.SuggestTitles.Contains("36"), string.Join(", ", w.SuggestTitles));
            s.Suggest = false; h0 = _hints; w.Address.Text = "котик"; await Task.Delay(600); Check("вимкнені підказки нічого не надсилають", _hints == h0); s.Suggest = true; await Key(Esc); await Key(Esc);
            s.Engine = "duck"; Check("інший пошуковик", Urls.Parse("кіт") == "https://duckduckgo.com/?q=" + Uri.EscapeDataString("кіт")); s.Engine = "google";

            // вкладки: однакові, нижче, повернення разом, назва, кольори
            var a1 = w.Current; await Load(a1, B + "a"); var c1 = w.OpenTab(B + "b", false); var c2 = w.OpenTab(B + "a", false); var c3 = w.OpenTab(B + "chat", false); var c4 = w.OpenTab(B + "tick", false); await Until(() => !c1.Loading && !c2.Loading && c3.Title.Contains("Чат") && !c4.Loading); await Task.Delay(300);
            w.CloseTwins(); await Task.Delay(400); Check("однакові закрито", w.Tabs.Count == 4 && w.Tabs.Contains(a1) && !w.Tabs.Contains(c2), w.Tabs.Count.ToString()); Check("повідомлення з кнопкою «Повернути»", w.ToastShown.StartsWith("Закрито: 1 вкладка"), w.ToastShown); Shot("new-toast");
            var g = w.NewGroup(c1, "Робота"); g.Color = 3; w.MoveTo(c3, (Tab)null, g); await Task.Delay(300); w.CloseMany(new List<Tab> { c1, c3 }, null); await Task.Delay(300); Check("групу закрито", w.Groups.Count == 0 && w.Tabs.Count == 2);
            await Key(Ctrl, Shift, (byte)'T'); await Task.Delay(500); Check("група повернулась цілою", w.Groups.Count == 1 && w.Groups[0].Name == "Робота" && w.Groups[0].Color == 3 && w.Tabs.Count(t => t.Group != null) == 2, w.Groups.Count + " " + w.Tabs.Count);
            var chat = w.Tabs.First(t => t.Url.EndsWith("/chat")); w.Select(chat); await Until(() => !chat.Loading && chat.View != null); Check("лічильник повідомлень", chat.Unread == 7, chat.Title); w.Rename(chat, "Мама"); w.Pin(chat, true); await Task.Delay(400); Shot("new-badge"); Check("своя назва", chat.Shown == "Мама" && w.Title.StartsWith("Мама")); MainWindow.CaptureSession(); Check("назва й колір зберігаються", Store.Session[0].Tabs.Any(t => t.Name == "Мама") && Store.Session[0].Colors.Contains(3));

            // наведення
            w.Select(a1); await Task.Delay(3200); w.Select(c4); await Until(() => !c4.Loading); await Task.Delay(300); var va = w.Shelf.Of(a1); await To(va); Native.mouse_event(1, 1, 0, 0, UIntPtr.Zero); await Until(() => w.PeekPopup.IsOpen, 3); await Task.Delay(250); Check("знімок при наведенні", w.PeekPopup.IsOpen && w.PeekImage.Source != null, "є знімок: " + (a1.Thumb != null)); Shot("new-peek");
            await To(w.AddressBox); await Task.Delay(300); Check("знімок ховається", !w.PeekPopup.IsOpen);

            // кілька вкладок через Ctrl
            await To(va); Native.keybd_event(Ctrl, 0, 0, UIntPtr.Zero); await Task.Delay(60); Mouse(2, 4); await Task.Delay(120); Native.keybd_event(Ctrl, 0, 2, UIntPtr.Zero); await Task.Delay(300); Check("Ctrl+клац вибирає ще одну", w.Tabs.Count(t => t.Marked) == 2 && w.Current == c4, w.Tabs.Count(t => t.Marked).ToString());
            Mouse(8, 16); await Until(() => Menu(w)?.IsOpen == true, 3); await Task.Delay(300); Check("меню для кількох", Texts(w).Contains("2 вкладки"), Texts(w)); Shot("new-many"); await Key(Esc); await Key(Esc); Check("Esc знімає вибір", w.Tabs.All(t => !t.Marked));
            await To(va); Mouse(8, 16); await Until(() => Menu(w)?.IsOpen == true, 3); await Task.Delay(300); Shot("new-tabmenu"); await Tap(w, "Інші вкладки"); Check("друге меню відкрилось", Texts(w).Contains("Закрити однакові"), Texts(w)); Shot("new-tabmenu2"); await Key(Esc);
            var gh = All<GroupHead>(w.Shelf).First(x => x.Group != null); await To(gh, .3); Mouse(8, 16); await Until(() => Menu(w)?.IsOpen == true, 3); await Task.Delay(300); Shot("new-groupmenu"); await Key(Esc);
            w.ClosedMenu(w.MenuBtn); await Task.Delay(400); Check("список закритих", Menu(w).Items.Count >= 1, Texts(w)); await Key(Esc);

            // вкладка зі скопійованого, подвійний клац, перетягнуте
            Clipboard.SetText(B + "copied"); int n = w.Tabs.Count; w.OpenCopied(); await Until(() => w.Tabs.Count == n + 1, 3); Check("скопійоване посилання відкрилось", w.Current.Url == B + "copied", w.Current.Url); await Until(() => !w.Current.Loading); w.CloseTab(w.Current, false);
            n = w.Tabs.Count; await To(w.ShelfScroll, .5, .93); Mouse(2, 4); await Task.Delay(60); Mouse(2, 4); await Task.Delay(500); Check("подвійний клац відкриває вкладку", w.Tabs.Count == n + 1, w.Tabs.Count + " було " + n); if (w.Tabs.Count > n) w.CloseTab(w.Current, false);
            Check("перетягнуті посилання читаються", Links.From(new DataObject(DataFormats.UnicodeText, "https://a.com\r\nhttps://b.com/x")).Count == 2 && Links.From(new DataObject(DataFormats.UnicodeText, "просто текст")).Count == 0);

            // порядок Ctrl+Tab
            w.Select(a1); await Task.Delay(200); w.Select(c4); await Task.Delay(400); s.Recent = true; w.Current.View?.Focus(); await Task.Delay(200); await Key(Ctrl, Tb); Check("Ctrl+Tab веде на попередню", w.Current == a1, w.Current.Title); await Task.Delay(200); w.Current.View?.Focus(); await Task.Delay(200); await Key(Ctrl, Tb); Check("ще раз повертає назад", w.Current == c4, w.Current.Title); s.Recent = false;
            w.Current.View?.Focus(); await Task.Delay(200); await Key(Ctrl, Shift, (byte)'A'); await Until(() => Palette.Now != null, 3); await Task.Delay(400); Check("Ctrl+Shift+A показує вкладки", Palette.Now != null && Palette.Now.Box.List.Items.Count == w.Tabs.Count, Palette.Now?.Box.List.Items.Count + " " + w.Tabs.Count); Shot("new-tabsearch"); if (Palette.Now != null) { Palette.Now.Box.Input.Text = "мама"; await Task.Delay(200); await Key(Enter); await Task.Delay(400); Check("знайшла за своєю назвою", w.Current == chat, w.Current.Shown); }

            // звук сайту, масштаб, затемнення
            s.QuietSites.Add("localhost"); foreach (var t in w.Tabs) t.SyncSound(); Check("сайт завжди без звуку", w.Current.Core.IsMuted && w.Current.Quiet); w.Current.ToggleMute(); Check("і вмикається кнопкою", !w.Current.Core.IsMuted && s.QuietSites.Count == 0);
            w.Select(c4); await Task.Delay(300); w.Zoom(1); w.Zoom(1); await Load(c4, "http://127.0.0.1:8377/a"); await Task.Delay(400); double z1 = c4.View.ZoomFactor; await Load(c4, B + "white"); await Task.Delay(400); Check("масштаб свій у кожного сайту", Math.Abs(z1 - 1) < .01 && Math.Abs(c4.View.ZoomFactor - 1.25) < .01, z1 + " і " + c4.View.ZoomFactor); w.Zoom(0); Check("звичайний масштаб забувається", s.Zooms.Count == 0);
            System.Drawing.Color Pixel() { var p = c4.View.PointToScreen(new System.Windows.Point(300, 300)); using (var b = new Bitmap(1, 1)) { using (var q = Graphics.FromImage(b)) q.CopyFromScreen((int)p.X, (int)p.Y, 0, 0, b.Size); return b.GetPixel(0, 0); } }
            await Task.Delay(400); var light = Pixel(); s.DarkPages = true; MainWindow.DarkAll(); await Task.Delay(900); var dark = Pixel(); s.DarkSkip.Add("localhost"); MainWindow.DarkAll(); await Task.Delay(900); var skip = Pixel(); Check("світлий сайт темнішає", light.R > 240 && dark.R < 60 && skip.R > 240, light + " " + dark + " " + skip); s.DarkPages = false; s.DarkSkip.Clear(); MainWindow.DarkAll();

            // дозволи
            var ge = w.OpenTab(B + "geo", true); await Until(() => w.AskBar.IsVisible, 8); await Task.Delay(300); Check("питає про місце", w.AskBar.IsVisible && w.AskText.Text.Contains("де ви"), w.AskText.Text); Shot("new-ask"); w.AskNo_Click(null, null); await Until(() => false, .8); Check("заборону передано сайту", await Js(ge, "g") == "\"no\"", await Js(ge, "g")); Check("смужка зникла", !w.AskBar.IsVisible);
            await Load(ge, B + "a"); await Load(ge, B + "geo"); await Task.Delay(700); Check("удруге не питає", !w.AskBar.IsVisible && await Js(ge, "g") == "\"no\"");
            await Click(w.SiteBtn); await Task.Delay(700); Check("панель сайту з дозволом", w.Panel.IsOpen && All<TextBlock>(w.PanelBody).Any(t => t.Text == "Ваше місце")); Shot("new-site"); w.Panel.IsOpen = false;
            s.NoNotify = true; await Load(ge, B + "bell"); await Task.Delay(600); Check("сповіщення заборонено всім", !w.AskBar.IsVisible && (await Js(ge, "g")).Contains("de"), await Js(ge, "g")); s.NoNotify = false;
            await Js(ge, "document.cookie='x=1;max-age=9999';localStorage.k=5"); await ge.ForgetSite(); await Until(() => !ge.Loading); await Task.Delay(500); Check("дані сайту стерто", await Js(ge, "document.cookie+(localStorage.k||'')") == "\"\"", await Js(ge, "document.cookie+(localStorage.k||'')"));

            // читання
            await Load(ge, B + "article"); w.Current.View.Focus(); await Task.Delay(200); await Key(0x78); await Until(() => ge.Reading, 5); await Task.Delay(400); var rt = await Js(ge, "document.getElementById('lumen-reader')?.shadowRoot.textContent||''"); Check("режим читання", ge.Reading && w.ReadBar.IsVisible && rt.Contains("Абзац 9") && !rt.Contains("РЕКЛАМА") && !rt.Contains("меню меню"), rt.Length.ToString()); Shot("new-reader");
            w.ReadMore_Click(null, null); w.ReadWarm_Click(null, null); await Task.Delay(400); Check("розмір і папір", (await Js(ge, "document.getElementById('lumen-reader').style.getPropertyValue('--size')+document.getElementById('lumen-reader').style.getPropertyValue('--bg')")) == "\"21px#f4ead6\""); Shot("new-reader-warm"); await w.Reader(); Check("звичайний вигляд повернувся", !ge.Reading && !w.ReadBar.IsVisible && await Js(ge, "document.getElementById('lumen-reader')==null") == "true"); s.ReaderTheme = "dark"; s.ReaderSize = 19;
            await Load(ge, B + "a"); Check("без статті режим не вмикається", !await w.Reader());

            // знімки, PDF, QR, меню сторінки
            await Load(ge, B + "tall"); await Task.Delay(400); var f1 = await w.Capture(false); var f2 = await w.Capture(true); string Dim(string f) { if (f == null || !File.Exists(f)) return "немає"; using (var i = System.Drawing.Image.FromFile(f)) return i.Width + "×" + i.Height; }
            Check("знімок видимої частини", f1 != null && File.Exists(f1) && Clipboard.ContainsImage(), Dim(f1)); Check("знімок усієї сторінки", Dim(f2).EndsWith("×3000"), Dim(f2)); var pdf = await w.SavePdf(); Check("PDF", pdf != null && new FileInfo(pdf).Length > 500 && Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 4) == "%PDF", pdf); foreach (var f in new[] { f1, f2, pdf }) if (f != null) File.Delete(f);
            w.PageMenu(w.PageBtn); await Task.Delay(500); Shot("new-pagemenu"); await Tap(w, "QR-код"); await Task.Delay(500); Check("QR-код показано", w.Panel.IsOpen); Shot("new-qr"); w.Panel.IsOpen = false;

            // праве меню сторінки, бічні кнопки миші
            await Load(ge, B + "links"); n = w.Tabs.Count; await PageAt(ge, 100, 30); Mouse(8, 16); await Task.Delay(1200); Shot("new-context"); await Key(0x28); await Key(Enter); await Until(() => w.Tabs.Count == n + 1, 4); Check("посилання з правого меню відкрилось поруч", w.Tabs.Count == n + 1 && w.Current == ge, w.Tabs.Count + " було " + n); foreach (var t in w.Tabs.Where(t => t.Opener == ge).ToList()) w.CloseTab(t, false);
            await Js(ge, "getSelection().selectAllChildren(t)"); await PageAt(ge, 60, 85); Mouse(8, 16); await Task.Delay(1200); Shot("new-context-text"); await Key(Esc);
            await Load(ge, B + "b"); await PageAt(ge, 200, 200); Mouse(0x80, 0x100, 1); await Until(() => ge.Url == B + "links", 3); Check("бічна кнопка миші веде назад", ge.Url == B + "links", ge.Url); Mouse(0x80, 0x100, 2); await Until(() => ge.Url == B + "b", 3); Check("і вперед", ge.Url == B + "b", ge.Url);

            // відео
            await Load(ge, B + "film"); await Until(() => false, 5); await w.Speed(1.5); Check("швидкість відео", await Js(ge, "v.playbackRate") == "1.5", await Js(ge, "v.playbackRate")); var pip = await w.Pip(); await Task.Delay(1200); Shot("new-pip"); Check("відео поверх вікон", pip.Contains("pip-ok") && await Js(ge, "document.pictureInPictureElement==v") == "true", pip); await w.Pip();
            await Load(ge, B + "embed"); await Until(() => false, 6); var sp = await w.Speed(2); Check("швидкість у вбудованому програвачі", sp.Contains("n1"), sp); pip = await w.Pip(); await Task.Delay(800); Check("вбудоване відео поверх вікон", pip.Contains("pip-ok"), pip); await w.Pip();

            // зв'язок зник і повернувся
            await Task.Delay(300); ge.Navigate("http://localhost:8399/back"); await Until(() => !ge.Loading && ge.Core != null, 15); await Task.Delay(400); var l2 = new HttpListener(); l2.Prefixes.Add("http://localhost:8399/"); l2.Start(); _ = Task.Run(async () => { while (true) { var x = await l2.GetContextAsync(); var b = Encoding.UTF8.GetBytes("<meta charset=utf-8><title>Повернулась</title>"); x.Response.ContentType = "text/html"; x.Response.OutputStream.Write(b, 0, b.Length); x.Response.Close(); } });
            await Until(() => ge.Title == "Повернулась", 16); Check("сторінка сама відкрилась, коли зв'язок повернувся", ge.Title == "Повернулась", ge.Title);

            // збереження сторінки
            await Load(ge, B + "a"); ge.View.Focus(); await Task.Delay(300); await Key(Ctrl, (byte)'S'); await Task.Delay(2500); Shot("new-save"); await Key(Esc); await Task.Delay(500);

            // оновлення за часом
            var tk = w.OpenTab(B + "tick", false); await Until(() => tk.Title.StartsWith("Табло") && !tk.Loading); int k0 = _ticks; tk.SetEvery(1); await Until(() => _ticks > k0, 66); Check("сторінка оновлюється сама", _ticks > k0, k0 + " " + _ticks); Check("і не засинає", !await tk.Sleep()); tk.SetEvery(0);

            // назви для екранного диктора
            var mute = All<Button>(w.Root).Where(b => b.IsVisible && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(b)) && !(b.Content is string x && x.Any(char.IsLetter) && x[0] < 0xE000) && !All<TextBlock>(b).Any(t => t.Text.Any(ch => char.IsLetter(ch) && ch < 0xE000))).Select(b => b.Name + ":" + b.Content).ToList(); Check("у кожної кнопки є назва", mute.Count == 0, string.Join(", ", mute));
            w.OpenPage(Urls.Settings); await Task.Delay(600); Shot("new-settings"); var sv = All<ScrollViewer>(w.PageHost).First(); sv.ScrollToVerticalOffset(700); await Task.Delay(400); Shot("new-settings2"); await w.MainMenu(); await Task.Delay(500); Shot("new-menu"); await Key(Esc);
            foreach (var side in new[] { "top", "bottom", "right" }) { MainWindow.MoveTabs(side); await Task.Delay(700); w.Select(c4); await Task.Delay(300); await To(w.Shelf.Of(a1)); Native.mouse_event(1, 1, 0, 0, UIntPtr.Zero); await Task.Delay(1000); Shot("new-peek-" + side); await To(w.AddressBox); await Task.Delay(200); } MainWindow.MoveTabs("left");
            s.Theme = "light"; App.ApplyTheme(); await Task.Delay(500); w.PageMenu(w.PageBtn); await Task.Delay(500); Shot("new-light"); await Key(Esc); s.Theme = "dark"; App.ApplyTheme();
        }
    }
}
#endif
