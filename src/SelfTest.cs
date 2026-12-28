#if SELFTEST
// Самоперевірка. У звичайну збірку цей файл не потрапляє.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace Lumen
{
    static partial class SelfTest
    {
        static readonly string Out = Environment.GetEnvironmentVariable("LUMEN_OUT") ?? ".";
        static readonly StringBuilder Log = new StringBuilder(); static int _bad, _shot;
        static void Say(string s) { Log.AppendLine(s); File.WriteAllText(Path.Combine(Out, "selftest.txt"), Log.ToString()); }
        static void Check(string name, bool ok, string more = "") { if (!ok) _bad++; Say((ok ? "OK   " : "FAIL ") + name + (more == "" ? "" : "  [" + more + "]")); }
        static async Task<bool> Until(Func<bool> f, double sec = 15) { var t = Stopwatch.StartNew(); while (t.Elapsed.TotalSeconds < sec) { try { if (f()) return true; } catch (Exception) { } await Task.Delay(50); } return false; }
        static void Shot(string name)
        {
            int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1);
            using (var b = new Bitmap(w, h)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(0, 0, 0, 0, b.Size); b.Save(Path.Combine(Out, (++_shot).ToString("00") + "-" + name + ".png"), ImageFormat.Png); }
        }
        static async Task Key(params byte[] k) { foreach (var x in k) { Native.keybd_event(x, 0, 0, UIntPtr.Zero); await Task.Delay(25); } foreach (var x in k.Reverse()) { Native.keybd_event(x, 0, 2, UIntPtr.Zero); await Task.Delay(25); } await Task.Delay(350); }
        static async Task Type(string s) { foreach (var c in s.ToUpper()) { byte v = c == '.' ? (byte)0xBE : (byte)c; Native.keybd_event(v, 0, 0, UIntPtr.Zero); Native.keybd_event(v, 0, 2, UIntPtr.Zero); await Task.Delay(40); } await Task.Delay(300); }
        const byte Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Tb = 0x09, Enter = 0x0D, Esc = 0x1B;
        static async Task Drag(System.Windows.Point a, params System.Windows.Point[] to)
        {
            Native.SetCursorPos((int)a.X, (int)a.Y); await Task.Delay(150);
            Native.mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(100);
            var p = a;
            foreach (var q in to) { for (int i = 1; i <= 20; i++) { Native.SetCursorPos((int)(p.X + (q.X - p.X) * i / 20), (int)(p.Y + (q.Y - p.Y) * i / 20)); await Task.Delay(16); } p = q; await Task.Delay(400); }
            Native.mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(500);
        }
        static System.Windows.Point Mid(Tab t) { var v = t.Window.Shelf.Of(t); return v.PointToScreen(new System.Windows.Point(Math.Min(60, v.ActualWidth / 2), 18)); }
        static async Task Click(UIElement e) { var p = e.PointToScreen(new System.Windows.Point(e.RenderSize.Width / 2, e.RenderSize.Height / 2)); Native.SetCursorPos((int)p.X, (int)p.Y); await Task.Delay(120); Native.mouse_event(2, 0, 0, 0, UIntPtr.Zero); Native.mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(500); }

        const string B = "http://localhost:8377/";
        static void Serve()
        {
            var l = new HttpListener(); l.Prefixes.Add(B); l.Prefixes.Add("http://127.0.0.1:8377/"); l.Start();
            Task.Run(async () =>
            {
                while (true)
                {
                    var c = await l.GetContextAsync();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var p = c.Request.Url.AbsolutePath; var r = c.Response;
                            if (p == "/seg.mp4") { var sb = File.ReadAllBytes(Environment.GetEnvironmentVariable("LUMEN_SEG")); r.ContentType = "video/mp4"; r.OutputStream.Write(sb, 0, sb.Length); r.Close(); return; }
                            if (p == "/hint") { var hb = Encoding.UTF8.GetBytes("[" + Links.Json(c.Request.QueryString["q"] ?? "") + ",[" + string.Join(",", new[] { "котики", "котики смішні", "котики малюнок" }.Select(Links.Json)) + "],[],{}]"); _hints++; r.ContentType = "text/javascript; charset=UTF-8"; r.OutputStream.Write(hb, 0, hb.Length); r.Close(); return; }
                            if (p == "/file.bin")
                            {
                                r.ContentType = "application/octet-stream"; r.AddHeader("Content-Disposition", "attachment; filename=lumen-test.bin"); r.ContentLength64 = 6000000;
                                var buf = new byte[200000]; for (int i = 0; i < 30; i++) { await r.OutputStream.WriteAsync(buf, 0, buf.Length); await Task.Delay(90); }
                                r.Close(); return;
                            }
                            string body = Extra(p) ?? (p == "/long" ? "<title>Довга</title><body style='height:9000px'>початок" + string.Concat(Enumerable.Repeat("<p>лампа світло лампа</p>", 20))
                                : p == "/form" ? "<title>Форма</title><textarea id=t></textarea>"
                                : p == "/ads" ? "<title>Реклама</title><script>window.ad='wait'</script><script src='https://static.criteo.net/js/ld/ld.js' onload=\"ad='loaded'\" onerror=\"ad='blocked'\"></script>"
                                : p == "/popup" ? "<title>Батько</title><a id=a target=_blank rel=opener href=/child>x</a><button id=b onclick=\"window.k=window.open('/child','','width=400,height=300')\">відкрити</button>"
                                : p == "/film" ? "<title>Фільм</title><video id=v muted style='width:100%'></video><script>window.st='...';(async()=>{const m=new MediaSource();v.src=URL.createObjectURL(m);await new Promise(r=>m.onsourceopen=r);const b=m.addSourceBuffer('video/mp4; codecs=\"avc1.64001f\"');const d=await(await fetch('/seg.mp4')).arrayBuffer();const go=()=>new Promise((r,j)=>{b.onupdateend=r;b.onerror=j;b.appendBuffer(d)});let n=0;try{for(;n<260;n++){b.timestampOffset=n*2;await go();if(n==2)v.play()}st='додано '+n}catch(e){st='межа після '+n+' ('+e.name+')'}})()</script>"
                                : p == "/frames" ? "<title>Із програвачем</title><h1>кіно</h1><iframe src='http://127.0.0.1:8377/a'></iframe><iframe src='http://127.0.0.1:8377/b'></iframe>"
                                : p == "/google" ? "<title>Google</title><a href='https://accounts.google.com/SignOutOptions?hl=uk' aria-label='Обліковий запис Google: Тест Тестенко  \n(test@example.com)'><img src='https://lh3.googleusercontent.com/nope=s32-c'></a>"
                                : p == "/googleout" ? "<title>Google</title><a href='https://accounts.google.com/ServiceLogin?hl=uk'>Увійти</a>"
                                : p == "/auto" ? "<title>Сама</title><script>setTimeout(()=>window.open('/child'),300)</script>"
                                : p == "/child" ? "<title>Дитина</title><script>document.title=window.opener?'Дитина з батьком':'Дитина сама'</script>"
                                : "<title>Сторінка " + p.Trim('/') + "</title><h1>" + p + "</h1><script>window.mark=0</script>");
                            var b = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8>" + body); r.ContentType = "text/html; charset=utf-8"; r.OutputStream.Write(b, 0, b.Length); r.Close();
                        }
                        catch (Exception) { }
                    });
                }
            });
        }
        static async Task<string> Js(Tab t, string s) { var x = t.Core.ExecuteScriptAsync(s); return await Task.WhenAny(x, Task.Delay(8000)) == x ? x.Result : "timeout"; }
        static async Task Load(Tab t, string u) { t.Navigate(u); await Until(() => t.Core != null && !t.Loading && t.Core.Source.StartsWith(u.TrimEnd('/')), 30); await Task.Delay(200); }

        public static async void Run()
        {
            try { await All(); } catch (Exception ex) { Check("без збоїв", false, ex.ToString()); }
            Say("ПІДСУМОК: помилок " + _bad);
            App.Quit();
        }

        static async Task All()
        {
            var stage = Environment.GetEnvironmentVariable("LUMEN_STAGE") ?? "1";
            var w = MainWindow.All[0];
            await Until(() => w.IsLoaded && w.IsActive, 5); w.Activate(); Native.SetForegroundWindow(w.Handle);
            Say("Вікно показано через " + App.Clock.ElapsedMilliseconds + " мс після запуску");
            await Task.Delay(1500);
            if (stage == "2")
            {
                Check("після перезапуску ті самі вікна", MainWindow.All.Count == 1, MainWindow.All.Count.ToString());
                Check("після перезапуску ті самі вкладки", string.Join("|", w.Tabs.Select(t => t.Url)) == File.ReadAllText(Path.Combine(Out, "expect.txt")), string.Join("|", w.Tabs.Select(t => t.Url)));
                Check("закріплена лишилася закріпленою", w.Tabs[0].Pinned); Check("група на місці", w.Groups.Count == 1 && w.Tabs.Last().Group?.Name == "Група");
                Check("неактивні вкладки не завантажено", w.Tabs.Count(t => t.View != null) <= 1);
                Check("історія на місці", Store.History.Count > 3, Store.History.Count.ToString());
                Check("закладка на місці", Store.Bookmarks.Count == 1);
                Check("приватна сторінка не потрапила в історію", !Store.History.Any(h => h.Url.Contains("secret")) && !File.ReadAllText(Path.Combine(Store.Dir, "session.json")).Contains("secret"));
                Shot("restored"); return;
            }
            Serve();
            if (stage == "new") { await Fresh(w); return; }
            if (stage == "film")
            {
                var f = w.Current; await Load(f, B + "film"); await Until(() => false, 25); Say("     Відео: " + await Js(f, "st") + ", програє " + await Js(f, "v.currentTime")); Say("     Пам'ять із відео: " + await Engine.MemoryMb() + " МБ: " + await Engine.Detail()); return;
            }
            Shot("newtab");
            Check("нова вкладка не запускає рушій", w.Current.View == null);
            var page = (NewTabPage)w.PageHost.Child; Check("курсор стоїть у полі пошуку", page.Box.Input.IsKeyboardFocused);

            // адреси
            foreach (var (t, u) in new[] { ("youtube.com", "https://youtube.com"), ("що таке кіт", Urls.Search("що таке кіт")), ("localhost:80/a", "http://localhost:80/a"), ("рада.укр/х", "https://рада.укр/х"), ("3.14", Urls.Search("3.14")), ("node.js", "https://node.js"), ("192.168.0.1", "http://192.168.0.1"), ("a@b.com", Urls.Search("a@b.com")), ("javascript:alert(1)", Urls.Search("javascript:alert(1)")) })
                Check("адреса «" + t + "»", Urls.Parse(t) == u, Urls.Parse(t));

            // набір з клавіатури й підказки
            await Type("you"); Check("дописує youtube.com", page.Box.Input.Text == "youtube.com", page.Box.Input.Text); Check("підказки відкрито", page.Box.List.Items.Count > 1); Shot("suggest");
            await Key(Esc); Check("Esc очищує", page.Box.Input.Text == "");

            var a = w.Current;
            await Load(a, B + "a"); Check("сторінка відкрилась", a.Title == "Сторінка a", a.Title);
            await Load(a, B + "b");
            a.Back(); await Until(() => a.Title == "Сторінка a"); Check("назад", a.Title == "Сторінка a", a.Title);
            a.Back(); await Task.Delay(300); Check("назад до нової вкладки", a.Internal);
            a.Forward(); await Task.Delay(500); Check("вперед із нової вкладки", a.Title == "Сторінка a", a.Title);
            a.Forward(); await Until(() => a.Title == "Сторінка b"); Check("вперед", a.Title == "Сторінка b");

            // клавіші, коли фокус усередині сторінки
            a.View.Focus(); await Task.Delay(400);
            await Key(Ctrl, (byte)'T'); Check("Ctrl+T зі сторінки", w.Tabs.Count == 2, w.Tabs.Count.ToString());
            await Key(Ctrl, (byte)'W'); Check("Ctrl+W", w.Tabs.Count == 1);
            await Key(Ctrl, (byte)'T'); await Load(w.Current, B + "c"); await Key(Ctrl, (byte)'W');
            await Key(Ctrl, Shift, (byte)'T'); await Until(() => w.Current.Url == B + "c"); Check("Ctrl+Shift+T повертає закриту", w.Tabs.Count == 2 && w.Current.Url == B + "c", w.Current.Url);
            await Until(() => !w.Current.Loading); w.Current.View?.Focus(); await Task.Delay(300);
            var was = w.Current; await Key(Ctrl, Tb); Check("Ctrl+Tab", w.Current != was);
            w.Current.View?.Focus(); await Task.Delay(200); await Key(Ctrl, (byte)'L'); Check("Ctrl+L ставить курсор у посилання", w.Address.IsKeyboardFocused && w.Address.Text == w.Current.Url && w.Address.SelectedText == w.Current.Url, w.Address.Text);
            await Type("you"); Check("в адресному рядку є підказки", w.SuggestOpen && w.Address.Text == "youtube.com", w.Address.Text); Shot("address"); await Key(Esc); Check("Esc повертає посилання", !w.SuggestOpen && w.Address.Text == w.Current.Url, w.Address.Text); await Key(Esc); await Task.Delay(300); Check("ще один Esc виходить із поля", !w.Address.IsKeyboardFocused);
            var here = w.Current; int n1 = w.Tabs.Count; await Click(w.AddressBox); Check("клац відкриває посилання для зміни", w.Address.IsKeyboardFocused && w.Address.SelectedText == here.Url); w.Address.Text = "localhost:8377/a?q=1"; await Key(Enter); await Until(() => here.Url.EndsWith("/a?q=1") && !here.Loading, 8); Check("Enter відкриває в цій самій вкладці", w.Tabs.Count == n1 && here.Url == B + "a?q=1", here.Url); await Task.Delay(300);
            int tc = w.Tabs.Count; await Key(Ctrl, 0x20); await Until(() => Palette.Now != null, 3); await Task.Delay(900); Shot("palette"); Check("Ctrl+Пробіл зі сторінки", Palette.Now != null);
            await Type("hist"); await Key(Esc); await Task.Delay(300); await Key(Ctrl, 0x20); await Task.Delay(500); Palette.Now.Box.Input.Text = "темн"; await Task.Delay(300); Check("знаходить дію за назвою", Palette.Now.Box.List.Items.OfType<OmniItem>().Any(x => x.Title.Contains("тема")) || Theme.Dark); await Key(Esc); await Task.Delay(300);
            w.OpenPalette(); await Task.Delay(500); Palette.Now.Box.Input.Text = "localhost:8377/a"; await Task.Delay(200); await Key(Enter); await Until(() => w.Tabs.Count == tc + 1 && w.Current.Title == "Сторінка a", 8); Check("Enter відкриває сайт у новій вкладці", w.Tabs.Count == tc + 1 && w.Current.Url == B + "a", w.Tabs.Count + " " + w.Current.Url); w.CloseTab(w.Current);
            await Until(() => w.Current.View != null && !w.Current.Loading);
            await Task.Delay(150); await Key(Ctrl, (byte)'D'); Check("Ctrl+D додає закладку", Store.Bookmarks.Count == 1, Store.Bookmarks.Count + " " + w.Current.Url + " " + System.Windows.Input.Keyboard.FocusedElement);
            w.Current.View.Focus(); await Task.Delay(200);
            await Key(0x7A); Check("F11 на весь екран", w.IsFull); await Task.Delay(400); Shot("full"); await Key(0x7A); Check("F11 назад", !w.IsFull);
            await Js(w.Current, "window.mark=5"); w.Current.View.Focus(); await Task.Delay(200); await Key(0x74); await Task.Delay(900); Check("F5 оновлює", await Js(w.Current, "window.mark") == "0");
            w.Zoom(1); await Task.Delay(300); Check("масштаб", Math.Abs(w.Current.View.ZoomFactor - 1.1) < .01 && w.ZoomBtn.IsVisible); w.Zoom(0);

            // пошук на сторінці
            await Load(w.Current, B + "long"); w.Current.View.Focus(); await Task.Delay(300);
            await Key(Ctrl, (byte)'F'); Check("Ctrl+F відкриває пошук", w.FindBar.IsVisible && w.FindText.IsKeyboardFocused);
            w.FindText.Text = "лампа"; await Until(() => w.FindCount.Text.Contains("40"), 6); Check("пошук рахує збіги", w.FindCount.Text.Contains("40"), w.FindCount.Text); Shot("find");
            await Key(Esc); Check("Esc закриває пошук", !w.FindBar.IsVisible);

            // сон
            var lng = w.Current; await Js(lng, "scrollTo(0,3000)"); await Task.Delay(200);
            var other = w.OpenTab(Urls.NewTab, true); await Task.Delay(300);
            Check("вкладка засинає", await lng.Sleep() && lng.View == null && lng.Asleep);
            w.Select(lng); await Until(() => !lng.Loading && lng.Core != null); await Task.Delay(900);
            Check("прокинулась на тому ж місці", (await Js(lng, "scrollY")).StartsWith("3000"), await Js(lng, "scrollY"));
            Check("після сну «назад» працює", lng.CanBack); lng.Back(); await Until(() => lng.Title.StartsWith("Сторінка")); Check("«назад» після сну веде куди треба", lng.Title == "Сторінка b" || lng.Title == "Сторінка c", lng.Title);
            await Load(lng, B + "form"); await Js(lng, "t.value='чернетка'"); w.Select(other); Check("недописаний текст не дає заснути", !await lng.Sleep()); 

            // реклама
            await Load(other, B + "ads"); await Task.Delay(1200); Check("трекер заблоковано", await Js(other, "ad") == "\"blocked\"" , await Js(other, "ad"));
            Check("uBlock Origin Lite працює", Guard.Full, Guard.Problem ?? ""); if (Guard.Full) { Say("     списки: " + await Guard.Ask("{what:'getEnabledRulesets'}")); Say("     режим: " + await Guard.Ask("{what:'getDefaultFilteringMode'}")); }
            await AdBlock.Toggle(other.Url); await Load(other, B + "a"); await Load(other, B + "ads"); await Until(() => false, 2); Check("вимикач для сайту діє", await Js(other, "ad") == "\"loaded\"", await Js(other, "ad")); await AdBlock.Toggle(other.Url); await Load(other, B + "a"); await Load(other, B + "ads"); await Task.Delay(1200); Check("і вмикається знову", await Js(other, "ad") == "\"blocked\"", await Js(other, "ad"));
            await Guard.Switch(false); await Load(other, B + "a"); await Load(other, B + "ads"); await Task.Delay(2000); Check("загальний вимикач діє", await Js(other, "ad") == "\"loaded\"", await Js(other, "ad")); await Guard.Switch(true);
            await Load(other, "https://www.speedtest.net/"); await Task.Delay(5000); Shot("speedtest"); w.ShieldBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(600); Shot("shield"); w.Panel.IsOpen = false;

            // нові вікна зі сторінок
            int n0 = w.Tabs.Count; await Load(other, B + "auto"); await Task.Delay(1200); Check("спливне вікно без кліку зупинено", w.Tabs.Count == n0 && w.Notice.IsVisible); 
            await Load(other, B + "popup"); await Task.Delay(300);
            var pb = other.View.PointToScreen(new System.Windows.Point(60 , 20)); Native.SetCursorPos((int)pb.X, (int)pb.Y); await Task.Delay(100); Native.mouse_event(2, 0, 0, 0, UIntPtr.Zero); Native.mouse_event(4, 0, 0, 0, UIntPtr.Zero);
            await Until(() => w.Tabs.Count == n0 + 1 && w.Current.Title.StartsWith("Дитина"), 6); Check("вікно за кліком відкрилось і бачить батька", w.Current.Title == "Дитина з батьком", w.Current.Title);
            Shot("popup"); if (w.Current != other) w.CloseTab(w.Current);
            Check("після закриття повертає до батьківської", w.Current == other);

            // завантаження
            await Load(other, B + "a"); w.Activate(); other.Navigate(B + "file.bin"); await Until(() => Downloads.Normal.Count > 0 && Downloads.Normal[0].Percent > 25, 10);
            Shot("download"); var d = Downloads.Normal.FirstOrDefault(); Check("завантаження показує прогрес", d != null && d.Percent > 5 && d.Percent < 100, d?.Info);
            d?.TogglePause(); await Task.Delay(500); Check("пауза", d?.State == "pause", d?.State); d?.TogglePause();
            await Until(() => d.Done, 15); Check("файл завантажено", d != null && d.Done && File.Exists(d.Path) && new FileInfo(d.Path).Length == 6000000, d?.State + " " + d?.Path);
            Check("вкладка лишилась на сторінці", other.Url == B + "a", other.Url); w.Panel.IsOpen = false;

            // закріплення і перетягування
            w.Pin(other, true); await Task.Delay(300); Check("закріплено й стоїть першою", w.Tabs[0] == other && other.Pinned);
            var x1 = w.OpenTab(B + "x1", true); var x2 = w.OpenTab(B + "x2", true); var x3 = w.OpenTab(B + "x3", true); await Until(() => !x3.Loading && !x2.Loading && !x1.Loading); await Task.Delay(500);
            var from = Mid(x3); var over = Mid(x1); await Drag(from, new System.Windows.Point(over.X, over.Y - 6)); Check("перетягнуто всередині полиці", w.Tabs.IndexOf(x3) == w.Tabs.IndexOf(x1) - 1, string.Join(",", w.Tabs.Select(t => t.Title)));
            var g1 = w.NewGroup(x1, "Навчання"); await Task.Delay(300); from = Mid(x2); over = Mid(x1); await Drag(from, new System.Windows.Point(over.X, over.Y + 8)); Check("вкладку перетягнуто в групу", x2.Group == g1, x2.Group?.Name ?? "без групи");
            await w.Weigh(); await Task.Delay(400); Check("видно пам'ять вкладки", x3.Mb > 0, x3.Mb.ToString("0.0")); Shot("shelf");
            g1.Collapsed = true; w.GroupsChanged(); await Task.Delay(400); Shot("group-shut"); g1.Collapsed = false; w.GroupsChanged(); await Task.Delay(300);
            await Js(x3, "window.mark=77"); w.Select(x3); await Task.Delay(300); from = Mid(x3);
            await Drag(from, new System.Windows.Point(from.X + 420, from.Y + 60)); Check("вкладку відірвано в окреме вікно", MainWindow.All.Count == 2 && x3.Window != w, MainWindow.All.Count.ToString());
            await Task.Delay(500); Check("сторінка при цьому не перезавантажилась", await Js(x3, "window.mark") == "77", await Js(x3, "window.mark")); Shot("torn");
            var back = Mid(x3); var into = Mid(x1); await Drag(back, new System.Windows.Point(back.X + 30, back.Y), new System.Windows.Point(into.X, into.Y + 5));
            Check("вкладку повернуто назад", MainWindow.All.Count == 1 && x3.Window == w && w.Tabs.Contains(x3), MainWindow.All.Count + " " + w.Tabs.Count);
            Check("і вона жива", await Js(x3, "window.mark") == "77"); await Task.Delay(400); Shot("merged");
            MainWindow.ToggleFold(); await Task.Delay(600); Shot("compact"); MainWindow.ToggleFold(); await Task.Delay(300);
            foreach (var side in new[] { "right", "top", "bottom" })
            {
                MainWindow.MoveTabs(side); await Task.Delay(900); Shot("tabs-" + side);
                Check(side + ": сторінка жива", await Js(x3, "window.mark") == "77" && x3.View.IsVisible == x3.Selected);
                bool flat = side != "right"; var ta = w.Tabs.First(t => !t.Pinned); w.Select(ta); await Task.Delay(300); var pa = Mid(ta); var pb2 = Mid(w.Tabs.Where(t => !t.Pinned && t.Group == null).Last());
                await Drag(pa, flat ? new System.Windows.Point(pb2.X + 30, pa.Y) : new System.Windows.Point(pa.X, pb2.Y + 6)); Check(side + ": перетягування", w.Tabs.Where(t => !t.Pinned).First() != ta && MainWindow.All.Count == 1, string.Join(",", w.Tabs.Select(t => t.Title)));
                pa = Mid(ta); await Drag(pa, new System.Windows.Point(pa.X - 60, side == "bottom" ? pa.Y - 260 : pa.Y + 260), side == "right" ? new System.Windows.Point(pa.X - 500, pa.Y + 60) : new System.Windows.Point(pa.X - 40, side == "bottom" ? pa.Y - 240 : pa.Y + 240)); Check(side + ": відірвано", MainWindow.All.Count == 2 && ta.Window != w, MainWindow.All.Count.ToString()); if (side == "top") Shot("torn-top");
                if (ta.Window != w) { w.MoveBack(ta); await Task.Delay(500); } Check(side + ": повернуто", MainWindow.All.Count == 1 && w.Tabs.Contains(ta));
                w.SetFullScreen(true, false); await Task.Delay(400); w.SetFullScreen(false, false); await Task.Delay(400);
            }
            Shot("after-full"); MainWindow.MoveTabs("left"); await Task.Delay(500); w.Select(x3); await Task.Delay(300); Check("знову зліва, сторінка жива", await Js(x3, "window.mark") == "77");

            // сторінки
            w.OpenPage(Urls.History); await Task.Delay(500); Shot("history"); w.OpenPage(Urls.Bookmarks); await Task.Delay(400); Shot("bookmarks"); w.OpenPage(Urls.Downloads); await Task.Delay(400); Shot("downloads"); w.OpenPage(Urls.Settings); await Task.Delay(500); Shot("settings");
            await w.MainMenu(); await Task.Delay(500); Shot("menu"); await Key(Esc);
            Store.Settings.Theme = "light"; App.ApplyTheme(); await Task.Delay(400); Shot("light-settings"); var nt = w.OpenTab(Urls.NewTab, true); await Task.Delay(500); Shot("light-newtab"); Store.Settings.Theme = "dark"; App.ApplyTheme(); w.CloseTab(nt);
            foreach (var u in new[] { Urls.History, Urls.Bookmarks, Urls.Downloads, Urls.Settings }) { var t = w.Tabs.FirstOrDefault(z => z.Url == u); if (t != null) w.CloseTab(t); }

            // навантаження
            foreach (var t in w.Tabs.Where(z => z != x3).ToList()) w.CloseTab(t, false);
            var fr = w.OpenTab(B + "frames", true); await Until(() => fr.Title == "Із програвачем" && !fr.Loading); await Task.Delay(1500);
            int parts = (await Engine.Processes()).Count(z => z.ProcessInfo.Kind == Microsoft.Web.WebView2.Core.CoreWebView2ProcessKind.Renderer && Engine.Owners(z, new List<Tab> { fr }).Count > 0);
            await w.Weigh(); double cpu0 = Native.Cpu(Process.GetCurrentProcess().Id); await Task.Delay(6000); double idle = (Native.Cpu(Process.GetCurrentProcess().Id) - cpu0) / 6000 / Environment.ProcessorCount * 100;
            Check("вікно в спокої не вантажить процесор", idle < 1.5, idle.ToString("0.00") + "%");
            w.OpenPage(Urls.Load); await Task.Delay(5000); var lp = (LoadPage)w.PageHost.Child; Check("одна вкладка, один рядок", lp.Rows.Count(z => z == "Із програвачем") == 1, "процесів у вкладки: " + parts + "; " + string.Join(" | ", lp.Rows)); Shot("load-one");
            cpu0 = Native.Cpu(Process.GetCurrentProcess().Id); await Task.Delay(6000); Say("     процесор вікна на сторінці навантаження: " + ((Native.Cpu(Process.GetCurrentProcess().Id) - cpu0) / 6000 / Environment.ProcessorCount * 100).ToString("0.00") + "%");
            w.CloseTab(w.Current, false); w.CloseTab(fr, false);

            // профілі
            var gl = w.OpenTab("https://accounts.google.com/ServiceLogin?continue=https%3A%2F%2Fwww.google.com%2F", true); await Until(() => !gl.Loading && gl.Core != null, 20); await Task.Delay(3000); Shot("google-login"); Say("     вхід у Google: " + gl.Title + " " + Urls.Host(gl.Url)); w.CloseTab(gl, false);
            var gt = w.OpenTab(B + "google", true); await Until(() => gt.Title == "Google" && !gt.Loading); await Profiles.Notice(gt.Core); Check("чужій сторінці про акаунт не віримо", Profiles.Me.Google == null, Profiles.Me.Google ?? "");
            await Profiles.Notice(gt.Core, true); await Task.Delay(300); Check("ім'я з акаунта Google", Profiles.Me.Google == "test@example.com" && Profiles.Shown(Profiles.Me) == "Тест Тестенко", Profiles.Me.Google + " / " + Profiles.Me.GoogleName);
            w.Profile_Click(null, null); await Task.Delay(500); Shot("profile"); w.Panel.IsOpen = false;
            await Load(gt, B + "googleout"); await Profiles.Notice(gt.Core, true); Check("вихід з акаунта помічено", Profiles.Me.Google == null); w.CloseTab(gt, false);
            var pid = Profiles.Add("Робота"); Profiles.Open(pid); bool up = false; for (int q = 0; q < 20 && !up; q++) { await Task.Delay(500); up = await Task.Run(() => Profiles.Send(pid, B + "work", 300)); } Check("другий профіль запустився", up);
            var pdir = Path.Combine(Store.Dir, "Profiles", pid); await Until(() => File.Exists(Path.Combine(pdir, "history.json")) && File.ReadAllText(Path.Combine(pdir, "history.json")).Contains("work"), 20); Shot("profile-window");
            Check("у другого профілю своя історія", File.ReadAllText(Path.Combine(pdir, "history.json")).Contains("work") && !Store.History.Any(h => h.Url.Contains("work")) && Directory.Exists(Path.Combine(pdir, "Profile")));
            bool gone = await Profiles.Delete(pid); Check("профіль видалено разом із даними", gone && !Directory.Exists(pdir) && Profiles.All.Count == 1, gone + " " + Profiles.All.Count); Check("основний профіль цілий", Store.History.Count > 3 && File.Exists(Path.Combine(Store.Dir, "history.json")));
            w.Activate(); Native.SetForegroundWindow(w.Handle); await Task.Delay(500);

            // приватне вікно
            var p = MainWindow.NewWindow(true); await Task.Delay(700); Shot("private"); await Load(p.Current, B + "secret"); await Task.Delay(1500);
            Check("приватна сторінка відкрилась", p.Current.Title == "Сторінка secret"); Check("рушій справді приватний", p.Current.Core.Profile.IsInPrivateModeEnabled);
            await Js(p.Current, "document.cookie='private1=1'"); Check("cookie не спільні зі звичайним вікном", !(await Js(x3, "document.cookie")).Contains("private1"), (await Js(x3, "document.cookie")).Contains("private1") ? "перетік" : "чисто");
            p.Close(); await Task.Delay(400); Check("історія без приватних сторінок", !Store.History.Any(h => h.Url.Contains("secret")));

            // друга копія програми передає посилання першій
            int c0 = w.Tabs.Count; Process.Start(new ProcessStartInfo(typeof(App).Assembly.Location, B + "link") { UseShellExecute = false }); await Until(() => w.Tabs.Count == c0 + 1, 12); Check("посилання з іншої програми відкривається тут", w.Tabs.Count == c0 + 1 && w.Current.Url == B + "link", w.Current.Url);

            // справжні сайти
            if (Environment.GetEnvironmentVariable("LUMEN_SITES") != null)
            {
                foreach (var t in w.Tabs.ToList()) if (w.Tabs.Count > 1) w.CloseTab(t, false);
                var one = w.Current; if (one.Pinned) w.Pin(one, false);
                var sites = new[] { "https://uk.wikipedia.org/wiki/%D0%A1%D0%B2%D1%96%D1%82%D0%BB%D0%BE", "https://www.youtube.com/watch?v=aqz-KE-bpKQ", "https://web.telegram.org/k/", "https://www.tiktok.com/explore" };
                var tabs = new List<Tab>(); bool first = true;
                foreach (var u in sites) { var sw = Stopwatch.StartNew(); var t = first ? one : w.OpenTab(Urls.NewTab, true); first = false; tabs.Add(t); await Load(t, u); Say("     " + Urls.Host(u) + ": завантажено за " + sw.ElapsedMilliseconds + " мс, назва «" + t.Title + "»"); await Task.Delay(6000); Shot("site-" + Urls.Host(u)); }
                w.Select(one); await Task.Delay(40000); Say("     Пам'ять, 4 сайти відкрито: " + await Engine.MemoryMb() + " МБ: " + await Engine.Detail());
                w.OpenPage(Urls.Load); await Task.Delay(5000); Shot("load"); w.CloseTab(w.Current, false); w.Select(one);
                foreach (var t in tabs) await t.Freeze(); await Task.Delay(15000); Say("     Пам'ять, 3 із 4 завмерли: " + await Engine.MemoryMb() + " МБ: " + await Engine.Detail());
                foreach (var t in tabs) if (!t.Selected) Say("     сон " + Urls.Host(t.Url) + ": " + await t.Sleep(true));
                foreach (var sec in new[] { 5, 25, 45 }) { await Task.Delay(sec * 1000); Say("     Пам'ять, 3 із 4 сплять, ще +" + sec + " с: " + await Engine.MemoryMb() + " МБ: " + await Engine.Detail()); } Shot("asleep");
                foreach (var t in tabs.Skip(1)) w.CloseTab(t, false);
                w.Select(one); one.Navigate(B + "a"); await Task.Delay(1500);
                var y1 = w.OpenTab(B + "y1", true); w.OpenTab(B + "y2", true); await Task.Delay(1500); w.Pin(y1, true); w.NewGroup(w.Tabs.Last(), "Група"); 
            }
            await Task.Delay(1500);
            File.WriteAllText(Path.Combine(Out, "expect.txt"), string.Join("|", w.Tabs.Select(t => t.Url)));
        }
    }
}
#endif
