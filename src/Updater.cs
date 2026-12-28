using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Lumen
{
    [DataContract] class Release
    {
        [DataMember] public string tag_name { get; set; }
        [DataMember] public string body { get; set; }
        [DataMember] public List<Asset> assets { get; set; }
    }
    [DataContract] class Asset
    {
        [DataMember] public string name { get; set; }
        [DataMember] public string browser_download_url { get; set; }
        [DataMember] public string digest { get; set; }
        [DataMember] public long size { get; set; }
    }

    /// Перевіряє нові версії на GitHub. Надсилає лише запит «яка версія остання», без жодних даних про людину.
    static class Updater
    {
        const string Repo = "Loneliness22830/astrix";
        public static Release Ready;
        public static string Status = "";
        static double _progress = -1;
        public static event Action Changed;
        static DispatcherTimer _timer;

        static HttpClient Http() { var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Lumen/" + App.Version); return h; }

        public static void Start()
        {
            var s = Store.Settings;
            if (s.Version != App.Version)
            {
                bool updated = s.Version != null;
                s.Version = App.Version; Store.SaveSettings();
                if (updated) MainWindow.LastActive(false)?.ShowNotice("Lumen оновлено до версії " + App.Version + ".", "Що нового", () => { var w = MainWindow.LastActive(false); w?.ShowPanel(w.MenuBtn, News("Що нового у " + App.Version, s.Notes), 420); });
            }
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
            _timer.Tick += async (a, b) => { _timer.Interval = TimeSpan.FromHours(6); if (Store.Settings.AutoUpdate && Ready == null) await Check(); };
            _timer.Start();
        }

        public static bool Newer(string tag) => System.Version.TryParse((tag ?? "").TrimStart('v'), out var v) && v > System.Version.Parse(App.Version);

        public static async Task Check()
        {
            Status = "Перевіряю…"; Changed?.Invoke();
            try
            {
                using (var h = Http())
                using (var r = await h.GetAsync("https://api.github.com/repos/" + Repo + "/releases/latest"))
                {
                    if (r.StatusCode == System.Net.HttpStatusCode.NotFound) { Status = "Нових версій ще немає"; Changed?.Invoke(); return; }
                    r.EnsureSuccessStatusCode();
                    using (var s = await r.Content.ReadAsStreamAsync())
                    {
                        var x = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(s);
                        Ready = Newer(x.tag_name) && Setup(x) != null ? x : null;
                        Status = Ready != null ? "Доступна версія " + x.tag_name.TrimStart('v') : "У вас остання версія";
                    }
                }
            }
            catch (Exception) { Status = "Не вдалося перевірити. Можливо, немає інтернету"; }
            Changed?.Invoke();
        }

        static Asset Setup(Release r) => r.assets?.FirstOrDefault(a => a.name.EndsWith(".exe") && a.browser_download_url.StartsWith("https://github.com/" + Repo + "/releases/"));

        static StackPanel News(string title, string notes)
        {
            var p = new StackPanel();
            p.Children.Add(Ui.Text(title, 17, true));
            foreach (var l in (notes ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x != "" && !x.StartsWith("#")).Take(14))
                p.Children.Add(Ui.Note((l.StartsWith("- ") ? "•  " + l.Substring(2) : l).Replace("**", "").Replace("`", ""), 7));
            return p;
        }

        public static UIElement Card(MainWindow w)
        {
            if (Ready == null) return Ui.Note(Status);
            var p = News("Що нового у " + Ready.tag_name.TrimStart('v'), Ready.body);
            if (_progress >= 0) p.Children.Add(Ui.Note("Завантажую: " + (int)(_progress * 100) + "%", 14));
            else
            {
                var b = Ui.Button("Оновити зараз", "Primary", async () => await Install()); b.Margin = new Thickness(0, 16, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left;
                p.Children.Add(b);
                p.Children.Add(Ui.Note(_error ?? "Браузер закриється, оновиться й відкриє ті самі вкладки. Закладки, історія та налаштування лишаться.", 10));
            }
            return p;
        }
        static string _error;

        static async Task Install()
        {
            if (_progress >= 0) return;
            var a = Setup(Ready); _error = null; _progress = 0; Changed?.Invoke();
            try
            {
                var dir = Path.Combine(Store.Dir, "Updates"); Directory.CreateDirectory(dir);
                foreach (var old in Directory.GetFiles(dir)) try { File.Delete(old); } catch (Exception) { }
                var file = Path.Combine(dir, "Lumen-Setup.exe");
                using (var h = Http())
                using (var r = await h.GetAsync(a.browser_download_url, HttpCompletionOption.ResponseHeadersRead))
                {
                    r.EnsureSuccessStatusCode();
                    using (var s = await r.Content.ReadAsStreamAsync())
                    using (var f = File.Create(file))
                    {
                        var buf = new byte[81920]; long got = 0, shown = 0; int n;
                        while ((n = await s.ReadAsync(buf, 0, buf.Length)) > 0)
                        {
                            await f.WriteAsync(buf, 0, n); got += n;
                            if (a.size > 0 && got - shown > a.size / 25) { shown = got; _progress = Math.Min(1, (double)got / a.size); Changed?.Invoke(); }
                        }
                    }
                }
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(file))
                {
                    var hash = "sha256:" + BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                    if (string.IsNullOrEmpty(a.digest) || !hash.Equals(a.digest, StringComparison.OrdinalIgnoreCase)) { File.Delete(file); throw new InvalidDataException("контрольна сума не збіглася"); }
                }
                Store.Settings.Notes = Ready.body; Store.SaveSettings();
                _progress = -1;
                var dirNow = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                if (Downloads.Any && !Ask.Show(MainWindow.LastActive(null), "Завантаження ще триває", "Якщо оновитися зараз, файл не довантажиться.", "Оновити", "Зачекати")) { Changed?.Invoke(); return; }
                Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1 /DIR=\"" + dirNow + "\"") { UseShellExecute = true });
                Profiles.QuitOthers(); Downloads.CancelAll(); App.Quit();
            }
            catch (Exception ex) { App.Log(ex); _progress = -1; _error = "Не вдалося оновити: " + ex.Message; Changed?.Invoke(); }
        }
    }
}
