using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Lumen
{
    /// Керує uBlock Origin Lite. Це окрема програма з ліцензією GPL, вона лежить у папці adblock без змін.
    /// У приватних вікнах розширення не працюють, там діє власний короткий список (AdBlock).
    static class Guard
    {
        static readonly string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "adblock");
        static readonly string[] Lists = { "ublock-filters", "easylist", "easyprivacy", "pgl", "ublock-badware", "urlhaus-full", "ukr-0", "rus-0", "annoyances-overlays" };
        static CoreWebView2BrowserExtension _ext; static Task _ready;
        public static bool Full { get; private set; }
        public static string Problem;
        public static void Reset() { _ready = null; _ext = null; Full = false; }

        /// Перша сторінка чекає, доки блокувальник стане на місце, щоб реклама не встигла з'явитися
        public static async Task Ready(CoreWebView2 core, CoreWebView2Environment env)
        {
            var t = _ready ?? (_ready = Setup(core.Profile, env));
            await Task.WhenAny(t, Task.Delay(15000));
        }

        static string Version() { var m = Regex.Match(File.ReadAllText(Path.Combine(Dir, "manifest.json")), "\"version\"\\s*:\\s*\"([^\"]+)\""); return m.Success ? m.Groups[1].Value : "?"; }

        static async Task Setup(CoreWebView2Profile profile, CoreWebView2Environment env)
        {
            try
            {
                if (!File.Exists(Path.Combine(Dir, "manifest.json"))) { Problem = "немає файлів блокувальника"; return; }
                var s = Store.Settings; var ver = Version() + "|" + Dir + "|" + string.Join(",", Lists);
                _ext = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == s.AdId);
                bool fresh = _ext == null || s.AdVersion != ver;
                if (fresh)
                {
                    if (_ext != null) await _ext.RemoveAsync();
                    _ext = await profile.AddBrowserExtensionAsync(Dir);
                    s.AdId = _ext.Id; Store.SaveSettings();
                }
                if (_ext.IsEnabled != s.AdBlock && !fresh) await _ext.EnableAsync(s.AdBlock);
                if (fresh)
                {
                    var say = new List<string>
                    {
                        "{what:'applyRulesets',enabledRulesets:[" + string.Join(",", Lists.Select(l => "'" + l + "'")) + "]}",
                        "{what:'setDefaultFilteringMode',level:3}", "{what:'setShowBlockedCount',state:false}", "{what:'setPopupBlockMode',state:true}"
                    };
                    say.AddRange(s.AdAllow.Select(h => Mode(h, false)));
                    await Say(env, say);
                    s.AdVersion = ver; Store.SaveSettings();
                    if (!s.AdBlock) await _ext.EnableAsync(false);
                }
                Full = true; Problem = null;
            }
            catch (Exception ex) { App.Log(ex); Problem = ex.Message; }
        }

        static string Mode(string host, bool on) => "{what:'setFilteringMode',hostname:'" + Regex.Replace(host, "[^a-z0-9.-]", "") + "',level:" + (on ? 3 : 0) + "}";

        /// Команди приймає лише сторінка самого розширення, тож на мить відкриваємо її невидимою
        static async Task<List<string>> Say(CoreWebView2Environment env, IEnumerable<string> messages)
        {
            var res = new List<string>();
            var c = await env.CreateCoreWebView2ControllerAsync(new IntPtr(-3));
            try
            {
                c.IsVisible = false; var core = c.CoreWebView2; var done = new TaskCompletionSource<bool>();
                core.NavigationCompleted += (s, e) => done.TrySetResult(e.IsSuccess);
                core.Navigate("chrome-extension://" + _ext.Id + "/matched-rules.html");
                if (await Task.WhenAny(done.Task, Task.Delay(10000)) != done.Task || !done.Task.Result) throw new IOException("сторінка блокувальника не відкрилась");
                foreach (var m in messages)
                {
                    var t = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"expression\":\"chrome.runtime.sendMessage(" + m + ")\",\"awaitPromise\":true,\"returnByValue\":true}");
                    if (await Task.WhenAny(t, Task.Delay(20000)) != t) throw new TimeoutException("блокувальник не відповів на " + m);
                    res.Add(t.Result); if (t.Result.Contains("exceptionDetails")) throw new InvalidOperationException(t.Result);
                }
            }
            finally { c.Close(); }
            return res;
        }

        public static async Task Site(string host, bool on)
        {
            if (!Full || _ext == null) return;
            try { await Say(await Engine.Env(), new[] { Mode(host, on) }); } catch (Exception ex) { App.Log(ex); }
        }
        public static async Task Switch(bool on)
        {
            Store.Settings.AdBlock = on; Store.SaveSettings();
            if (_ext != null) try { await _ext.EnableAsync(on); } catch (Exception ex) { App.Log(ex); }
        }
#if SELFTEST
        public static async Task<string> Ask(string m) => (await Say(await Engine.Env(), new[] { m }))[0];
#endif
    }
}
