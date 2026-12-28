using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Web.WebView2.Core;
using IoPath = System.IO.Path;

namespace Lumen
{
    public class ProfileInfo { public string Id { get; set; } public string Name { get; set; } public int Color { get; set; } public string Google { get; set; } public string GoogleName { get; set; } }
    public class ProfileBook { public List<ProfileInfo> List { get; set; } = new List<ProfileInfo>(); public string Last { get; set; } }

    /// Профілі: у кожного своя папка з вкладками, закладками, історією, паролями та входами на сайти.
    /// Кожен профіль працює окремим процесом, тож дані різних профілів не можуть змішатися.
    static class Profiles
    {
        public const string Main = "main";
        static readonly string Root =
#if SELFTEST
            Environment.GetEnvironmentVariable("LUMEN_DATA") ??
#endif
            IoPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lumen");
        static readonly string Book = IoPath.Combine(Root, "profiles.json");
        public static readonly string[] Paints = { "#2F6BFF", "#1F8A5B", "#8A55E6", "#C2591B", "#C4325E", "#148096" };

        public static readonly string Now = Choose();
        public static string Dir => DirOf(Now);
        public static ImageSource Face;
        public static event Action Changed;

        static bool Good(string id) => id != null && Regex.IsMatch(id, "^[a-z0-9]{1,16}$");
        static string DirOf(string id) => id == Main ? Root : IoPath.Combine(Root, "Profiles", id);

        static string Choose()
        {
            var b = Read();
            var want = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(a => a.StartsWith("--profile="))?.Substring(10) ?? b.Last;
            return Good(want) && b.List.Any(p => p.Id == want) ? want : Main;
        }

        static ProfileBook Read()
        {
            ProfileBook b = null;
            for (int i = 0; i < 4 && b == null; i++)
                try { if (!File.Exists(Book)) break; using (var f = File.OpenRead(Book)) b = (ProfileBook)new DataContractJsonSerializer(typeof(ProfileBook)).ReadObject(f); } catch (Exception) { Thread.Sleep(40); }
            b = b ?? new ProfileBook(); b.List = (b.List ?? new List<ProfileInfo>()).Where(p => Good(p.Id)).ToList();
            if (b.List.All(p => p.Id != Main)) b.List.Insert(0, new ProfileInfo { Id = Main, Name = "Мій профіль" });
            return b;
        }

        // Список спільний для всіх профілів, тому кожну зміну робимо під замком
        static void Edit(Action<ProfileBook> change)
        {
            using (var m = new Mutex(false, @"Local\Lumen.Profiles." + (uint)Root.ToLowerInvariant().GetHashCode()))
            {
                bool got = false;
                try
                {
                    try { got = m.WaitOne(3000); } catch (AbandonedMutexException) { got = true; }
                    var b = Read(); change(b); Directory.CreateDirectory(Root);
                    using (var s = new MemoryStream()) { new DataContractJsonSerializer(typeof(ProfileBook)).WriteObject(s, b); File.WriteAllBytes(Book + ".tmp", s.ToArray()); }
                    if (File.Exists(Book)) File.Replace(Book + ".tmp", Book, null); else File.Move(Book + ".tmp", Book);
                }
                catch (Exception ex) { App.Log(ex); }
                finally { if (got) m.ReleaseMutex(); }
            }
            Changed?.Invoke();
        }

        public static List<ProfileInfo> All => Read().List;
        public static ProfileInfo Me => All.First(p => p.Id == Now);
        public static string Shown(ProfileInfo p) => p.Name == "Мій профіль" && !string.IsNullOrEmpty(p.GoogleName) ? p.GoogleName : p.Name;

        /// Запам'ятати, яким профілем користувались останнім: у ньому відкриються посилання з інших програм
        public static void Touch() => Task.Run(() => { var b = Read(); if (b.List.Count > 1 && b.Last != Now) Edit(x => x.Last = Now); });

        public static string Add(string name)
        {
            var id = Guid.NewGuid().ToString("N").Substring(0, 8); var dir = DirOf(id); Directory.CreateDirectory(dir);
            // Вигляд беремо з теперішнього профілю, а дані починаються з чистого аркуша
            var o = Store.Settings; var s = new Settings { Theme = o.Theme, Tabs = o.Tabs, Compact = o.Compact, Side = o.Side, SleepMinutes = o.SleepMinutes, Suggest = o.Suggest, Engine = o.Engine, Peek = o.Peek, Recent = o.Recent, NoNotify = o.NoNotify, AdBlock = o.AdBlock, AutoUpdate = o.AutoUpdate, Version = App.Version };
            using (var f = File.Create(IoPath.Combine(dir, "settings.json"))) new DataContractJsonSerializer(typeof(Settings)).WriteObject(f, s);
            Edit(b => b.List.Add(new ProfileInfo { Id = id, Name = name, Color = Enumerable.Range(0, Paints.Length).OrderBy(c => b.List.Count(p => p.Color == c)).First() }));
            return id;
        }
        public static void Rename(string id, string name) => Edit(b => { var p = b.List.FirstOrDefault(x => x.Id == id); if (p != null) p.Name = name; });
        public static void Open(string id, string url = null) { if (id != Now && Good(id)) Process.Start(new ProcessStartInfo(typeof(App).Assembly.Location, "--profile=" + id + (Urls.IsWeb(url) ? " \"" + new Uri(url).AbsoluteUri.Replace("\"", "%22") + "\"" : "")) { UseShellExecute = false }); }

        public static async Task<bool> Delete(string id)
        {
            if (id == Main || id == Now || !Good(id)) return false;
            await Task.Run(() => Send(id, "--quit", 500));
            for (int i = 0; i < 40; i++)
            {
                await Task.Delay(250);
                try { if (Directory.Exists(DirOf(id))) Directory.Delete(DirOf(id), true); break; } catch (Exception) { }
            }
            if (Directory.Exists(DirOf(id))) return false;
            Edit(b => { b.List.RemoveAll(p => p.Id == id); if (b.Last == id) b.Last = Now; });
            return true;
        }

        // ---------- зв'язок між запущеними профілями ----------

        public static string Pipe(string dir) => "Lumen." + WindowsIdentity.GetCurrent().User.Value + "." + (uint)dir.ToLowerInvariant().GetHashCode();
        public static bool Send(string id, string text, int wait)
        {
            try
            {
                using (var c = new NamedPipeClientStream(".", Pipe(DirOf(id)), PipeDirection.Out)) { c.Connect(wait); using (var w = new StreamWriter(c)) w.Write(text); }
                return true;
            }
            catch (Exception) { return false; }
        }
        public static void QuitOthers() { foreach (var p in All.Where(p => p.Id != Now)) Send(p.Id, "--quit", 200); }

        // ---------- акаунт Google ----------

        const string Look = "(()=>{const a=document.querySelector('a[href*=\"accounts.google.com/SignOutOptions\"],a[aria-label*=\"@\"][href*=\"accounts.google.com\"]');if(!a)return document.querySelector('a[href*=\"accounts.google.com/ServiceLogin\"]')?'out':'';const i=a.querySelector('img');return (a.getAttribute('aria-label')||'').replace(/\\s+/g,' ')+'\\n'+(i?i.src:'')})()";

        /// На сторінці Google зверху видно, хто ввійшов. Беремо звідти ім'я й фото, щоб показати їх на кнопці профілю.
        /// Усе лишається в папці профілю на цьому комп'ютері.
        public static async Task Notice(CoreWebView2 core, bool test = false)
        {
            try
            {
                var u = new Uri(core.Source);
                if (!test && (u.Scheme != "https" || u.Host != "google.com" && !u.Host.EndsWith(".google.com"))) return;
                var raw = await core.ExecuteScriptAsync(Look);
                string text; using (var m = new MemoryStream(Encoding.UTF8.GetBytes(raw))) text = new DataContractJsonSerializer(typeof(string)).ReadObject(m) as string;
                if (string.IsNullOrEmpty(text)) return;
                var me = Me;
                if (text == "out") { if (me.Google != null) { Edit(b => { var p = b.List.First(x => x.Id == Now); p.Google = p.GoogleName = null; }); try { File.Delete(FaceFile); } catch (Exception) { } LoadFace(); } return; }
                var parts = text.Split('\n'); var mail = Regex.Match(parts[0], @"[\w.+-]+@[\w-]+(\.[\w-]+)+").Value;
                if (mail == "" || mail == me.Google && File.Exists(FaceFile)) return;
                var name = Regex.Match(parts[0], @":\s*([^:(]+?)\s*\(").Groups[1].Value; if (name == "") name = mail.Substring(0, mail.IndexOf('@'));
                Edit(b => { var p = b.List.First(x => x.Id == Now); p.Google = mail; p.GoogleName = name; });
                if (Uri.TryCreate(parts.Last(), UriKind.Absolute, out var pic) && pic.Scheme == "https" && pic.Host.EndsWith(".googleusercontent.com"))
                    using (var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) }) { var b = await h.GetByteArrayAsync(Regex.Replace(pic.AbsoluteUri, @"=s\d+", "=s96")); if (b.Length < 500000) File.WriteAllBytes(FaceFile, b); }
                LoadFace();
            }
            catch (Exception) { }
        }

        static string FaceFile => IoPath.Combine(Dir, "avatar.img");
        public static void LoadFace()
        {
            Face = null;
            try
            {
                if (File.Exists(FaceFile))
                {
                    var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 80; i.StreamSource = new MemoryStream(File.ReadAllBytes(FaceFile)); i.EndInit(); i.Freeze(); Face = i;
                }
            }
            catch (Exception) { }
            Changed?.Invoke();
        }

        /// Кругле фото або перша літера імені
        public static UIElement Avatar(ProfileInfo p, double size)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            var paint = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Paints[Math.Abs(p.Color) % Paints.Length]));
            bool photo = p.Id == Now && Face != null;
            g.Children.Add(new Ellipse { Fill = photo ? new ImageBrush(Face) { Stretch = Stretch.UniformToFill } : (Brush)paint });
            if (!photo) { var t = Ui.Text((Shown(p) + "?").Substring(0, 1).ToUpper(), size * .44, true); t.Foreground = Brushes.White; t.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(t); }
            return g;
        }

        // ---------- панель під кнопкою профілю ----------

        public static UIElement Card(MainWindow w, Action close)
        {
            var me = Me; var p = new StackPanel(); var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var av = (FrameworkElement)Avatar(me, 46); av.Margin = new Thickness(0, 0, 14, 0); head.Children.Add(av);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Ui.Text(Shown(me), 16, true)); t.Children.Add(Ui.Note(me.Google ?? "Акаунт Google не підключено", 1)); head.Children.Add(t); p.Children.Add(head);

            var g = Ui.Button(me.Google == null ? "Увійти в Google" : "Акаунт Google", me.Google == null ? "Primary" : "Soft", () => { close(); w.OpenTab(me.Google == null ? "https://accounts.google.com/ServiceLogin?continue=https%3A%2F%2Fwww.google.com%2F" : "https://myaccount.google.com/", true); });
            g.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(g);
            p.Children.Add(Ui.Note("У кожного профілю свої вкладки, закладки, історія, паролі та входи на сайти. Усе зберігається на цьому комп'ютері.", 12));

            void Line() { var l = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 8) }; l.SetResourceReference(Border.BackgroundProperty, "Line"); p.Children.Add(l); }
            var others = All.Where(x => x.Id != Now).ToList();
            if (others.Count > 0) Line();
            foreach (var o in others)
            {
                var d = new DockPanel { Margin = new Thickness(8, 0, 4, 0) };
                var del = Ui.Button("\uE74D", "TinyButton", async () =>
                {
                    close();
                    if (!Ask.Show(w, "Видалити профіль «" + Shown(o) + "»?", "Його вкладки, закладки, історія, паролі та входи на сайти зникнуть назавжди.", "Видалити", "Скасувати")) return;
                    if (!await Delete(o.Id)) w.ShowNotice("Не вдалося видалити профіль. Закрийте його вікна й спробуйте ще раз.", null, null);
                }); del.FontSize = 13; del.ToolTip = "Видалити профіль"; DockPanel.SetDock(del, Dock.Right); d.Children.Add(del);
                var a = (FrameworkElement)Avatar(o, 28); a.Margin = new Thickness(0, 0, 12, 0); d.Children.Add(a); d.Children.Add(Ui.Text(Shown(o), 14));
                var b = Ui.Button("", "BaseButton", () => { close(); Open(o.Id); }); b.Content = d; b.Height = 44; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.ToolTip = "Відкрити вікно цього профілю"; p.Children.Add(b);
            }
            Line();
            void Act(string glyph, string text, Action run)
            {
                var s = new StackPanel { Orientation = Orientation.Horizontal }; var i = Ui.Glyph(glyph, 15); i.Width = 40; i.Margin = new Thickness(14, 0, -14, 0); s.Children.Add(i); s.Children.Add(Ui.Text(text, 14));
                var b = Ui.Button("", "BaseButton", () => { close(); run(); }); b.Content = s; b.Height = 40; b.HorizontalContentAlignment = HorizontalAlignment.Left; p.Children.Add(b);
            }
            Act("\uE8FA", "Додати профіль", () => { var r = Ask.Fields(w, "Новий профіль", "Створити", ("Назва, наприклад «Робота»", "")); if (r != null) Open(Add(r[0] == "" ? "Профіль " + (All.Count + 1) : r[0])); });
            Act("\uE70F", "Змінити назву", () => { var r = Ask.Fields(w, "Назва профілю", "Зберегти", ("Назва", me.Name)); if (r != null && r[0] != "") Rename(Now, r[0]); });
            return p;
        }
    }
}
