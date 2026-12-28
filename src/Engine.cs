using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Lumen
{
    static class Engine
    {
        static Task<CoreWebView2Environment> _env;
        public static Task<CoreWebView2Environment> Env() => _env ?? (_env = Create());
        public static void Reset() { _env = null; Guard.Reset(); }

        static Task<CoreWebView2Environment> Create()
        {
            // process-per-site: кілька вкладок одного сайту живуть в одному процесі.
            // Різні сайти лишаються ізольованими, захист рушія не змінюється.
            // Далі економія пам'яті, захисту не торкається:
            //  - відео тримає наперед до 60 МБ замість 150;
            //  - картинка сторінок у відеопам'яті має межу 256 МБ;
            //  - попередні сторінки не лишаються цілими в пам'яті;
            //  - немає запасного порожнього процесу.
            var args = "--process-per-site --mse-video-buffer-size-limit-mb=60 --mse-audio-buffer-size-limit-mb=6 --force-gpu-mem-available-mb=256 --disable-features=BackForwardCache,SpareRendererForSitePerProcess";
#if SELFTEST
            args = Environment.GetEnvironmentVariable("LUMEN_ARGS") ?? args;
#endif
            var o = new CoreWebView2EnvironmentOptions(args) { Language = "uk", AreBrowserExtensionsEnabled = true };
            return CoreWebView2Environment.CreateAsync(null, Path.Combine(Store.Dir, "Profile"), o);
        }

#if SELFTEST
        public static async Task<string> Detail()
        {
            var l = new List<string> { "вікно " + Native.Memory(Process.GetCurrentProcess().Id) / 1048576 };
            foreach (var p in (await _env).GetProcessInfos()) l.Add(p.Kind + " " + Native.Memory(p.ProcessId) / 1048576);
            return string.Join(", ", l);
        }
#endif
        public static async Task<List<CoreWebView2ProcessExtendedInfo>> Processes()
        {
            if (_env == null) return new List<CoreWebView2ProcessExtendedInfo>();
            try { return (await (await _env).GetProcessExtendedInfosAsync()).ToList(); } catch (Exception) { return new List<CoreWebView2ProcessExtendedInfo>(); }
        }

        /// Розподіляє пам'ять рушія між вкладками й повертає загальну
        public static async Task<long> Weigh()
        {
            long sum = Native.Memory(Process.GetCurrentProcess().Id);
            var tabs = MainWindow.All.SelectMany(w => w.Tabs).ToList(); var got = new Dictionary<Tab, double>();
            foreach (var x in await Processes())
            {
                var b = Native.Memory(x.ProcessInfo.ProcessId); sum += b;
                if (x.ProcessInfo.Kind != CoreWebView2ProcessKind.Renderer) continue;
                var mine = Owners(x, tabs);
                foreach (var t in mine) got[t] = (got.TryGetValue(t, out var o) ? o : 0) + b / 1048576.0 / mine.Count;
            }
            if (MainWindow.All.Any(w => w.IsActive && w.Current?.Internal == false && !w.Current.Loading)) Watching = sum / 1048576;
            foreach (var t in tabs) t.Weigh(got.TryGetValue(t, out var mb) ? mb : 0);
            return sum / 1048576;
        }

        /// Коротка робота з даними профілю, коли жодної сторінки ще не відкрито
        public static async Task WithCore(Func<CoreWebView2, Task> act)
        {
            var c = await (await Env()).CreateCoreWebView2ControllerAsync(new IntPtr(-3));
            try { c.IsVisible = false; await act(c.CoreWebView2); } finally { c.Close(); }
        }

        public static long Watching;      // скільки було, коли людина дивилась на сайт, а не на цю сторінку

        public static List<Tab> Owners(CoreWebView2ProcessExtendedInfo x, List<Tab> tabs)
        {
            var ids = new HashSet<uint>();
            foreach (var f in x.AssociatedFrameInfos) for (var a = f; a != null; a = a.ParentFrameInfo) ids.Add(a.FrameId);
            return tabs.Where(t => t.Core != null && ids.Contains(t.Core.FrameId)).ToList();
        }

        // Пам'ять, яку програма й усі її процеси рушія тримають лише для себе
        public static async Task<long> MemoryMb()
        {
            var ids = new List<int> { Process.GetCurrentProcess().Id };
            if (_env != null) try { ids.AddRange((await _env).GetProcessInfos().Select(p => p.ProcessId)); } catch (Exception) { }
            long sum = 0;
            foreach (var id in ids) sum += Native.Memory(id);
            return sum / 1048576;
        }
    }

    static class AdBlock
    {
        static string[] _domains;
        public static string[] Domains
        {
            get
            {
                if (_domains != null) return _domains;
                using (var r = new StreamReader(typeof(AdBlock).Assembly.GetManifestResourceStream("blocklist")))
                    return _domains = r.ReadToEnd().Split('\n').Select(x => x.Trim()).Where(x => x != "" && x[0] != '#').ToArray();
            }
        }

        public static bool OnFor(string pageUrl) => Store.Settings.AdBlock && !Store.Settings.AdAllow.Contains(Urls.Host(pageUrl));

        public static async Task Toggle(string pageUrl)
        {
            var h = Urls.Host(pageUrl);
            if (h == "") return;
            bool on = Store.Settings.AdAllow.Remove(h); if (!on) Store.Settings.AdAllow.Add(h);
            Store.SaveSettings(); await Guard.Site(h, on);
        }

        public static bool Listed(string host) => host != "" && Domains.Any(d => host == d || host.EndsWith("." + d));

        public static void Attach(CoreWebView2 core, CoreWebView2Environment env, Tab tab)
        {
            foreach (var d in Domains)
            {
                core.AddWebResourceRequestedFilter("*://" + d + "/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                core.AddWebResourceRequestedFilter("*://*." + d + "/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            }
            core.WebResourceRequested += (s, e) =>
            {
                // Якщо людина сама відкрила такий сайт, не заважаємо
                var host = Urls.Host(tab.Url);
                if (!OnFor(tab.Url) || Domains.Any(d => host == d || host.EndsWith("." + d))) return;
                e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "Access-Control-Allow-Origin: *");
                tab.Blocked++;
            };
        }
    }
}
