using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lumen
{
    /// Те, що вкладка пам'ятає про сайт: звук, масштаб, затемнення, дозволи, оновлення
    public partial class Tab
    {
        public string Name;                     // своя назва, яку дала людина
        public string Shown => string.IsNullOrEmpty(Name) ? Title : Name;
        public bool Marked, Reading;            // вибрана через Ctrl; відкрито режим читання
        public int Every;                       // оновлювати кожні стільки хвилин
        public readonly List<SiteAsk> Asks = new List<SiteAsk>();
        DispatcherTimer _every, _again; string _zoomHost; bool _dark, _lost; int _tries;

        /// Скільки нових повідомлень сайт показує в назві: «(3) Telegram»
        public int Unread
        {
            get
            {
                var m = Regex.Match(Title ?? "", Urls.Host(Url) == "mail.google.com" ? @"\((\d{1,3})\)" : @"^\s*\((\d{1,3})\+?\)");
                return m.Success ? int.Parse(m.Groups[1].Value) : 0;
            }
        }

        public bool Quiet => Muted || Store.Settings.QuietSites.Contains(Urls.Host(Url));
        public void SyncSound() { try { if (Core != null && Core.IsMuted != Quiet) Core.IsMuted = Quiet; } catch (Exception) { } Raise(); }
        public void ToggleMute()
        {
            if (Quiet) { Muted = false; if (Store.Settings.QuietSites.Remove(Urls.Host(Url))) Store.SaveSettings(); } else Muted = true;
            SyncSound();
        }

        // ---------- масштаб ----------

        public void SyncZoom(bool again = false)
        {
            var h = Urls.Host(Url); if (View == null || Internal || h == _zoomHost && !again) return;
            _zoomHost = h; double z = Store.Settings.Zooms.TryGetValue(h, out var v) ? v : 1;
            try { if (Math.Abs(View.ZoomFactor - z) > .005) View.ZoomFactor = z; } catch (Exception) { }
        }
        public void KeepZoom()
        {
            var h = Urls.Host(Url); if (h == "" || Private || View == null) return;
            double z = Math.Round(View.ZoomFactor, 3); if (Math.Abs(z - 1) < .01) Store.Settings.Zooms.Remove(h); else Store.Settings.Zooms[h] = z;
            Store.SaveSettings();
        }

        // ---------- затемнення ----------

        public async void SyncDark()
        {
            bool want = Store.Settings.DarkPages && !Store.Settings.DarkSkip.Contains(Urls.Host(Url)); if (Core == null || want == _dark) return;
            _dark = want; try { await Core.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride", want ? "{\"enabled\":true}" : "{}"); } catch (Exception) { }
        }

        // ---------- оновлення за часом і після зникнення інтернету ----------

        public void SetEvery(int min)
        {
            Every = min; _every?.Stop(); _every = null;
            if (min > 0) { _every = new DispatcherTimer { Interval = TimeSpan.FromMinutes(min) }; _every.Tick += (s, e) => { if (!Loading && !Internal && Core != null && !Reading) Reload(); else if (Asleep) Wake(); }; _every.Start(); }
            Raise(); Window?.SessionChanged();
        }

        void Loaded(bool ok, CoreWebView2WebErrorStatus why)
        {
            _lost = !ok && (why == CoreWebView2WebErrorStatus.Disconnected || why == CoreWebView2WebErrorStatus.HostNameNotResolved || why == CoreWebView2WebErrorStatus.ConnectionReset || why == CoreWebView2WebErrorStatus.ConnectionAborted || why == CoreWebView2WebErrorStatus.Timeout || why == CoreWebView2WebErrorStatus.CannotConnect);
            _again?.Stop(); if (ok) { _tries = 0; return; }
            if (!_lost || _tries >= 4) return;
            _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(new[] { 3, 8, 20, 60 }[_tries++]) }; _again.Tick += (s, e) => { _again.Stop(); if (_lost && Selected && !Loading) Reload(); }; _again.Start();
        }
        /// Windows каже, що зв'язок повернувся
        public void NetBack() { if (_lost && !Loading && Core != null) { _tries = 0; Reload(); } }

        // ---------- дозволи ----------

        void Permit(CoreWebView2PermissionRequestedEventArgs e)
        {
            var about = SiteAsk.About(e.PermissionKind); if (about == null) return;      // решту вирішує сам рушій
            if (e.PermissionKind == CoreWebView2PermissionKind.Notifications && Store.Settings.NoNotify) { e.State = CoreWebView2PermissionState.Deny; e.SavesInProfile = false; e.Handled = true; return; }
            var host = Urls.Host(e.Uri); Asks.Add(new SiteAsk { Host = host == "" ? "Сторінка" : host, Text = about.Value.ask, Glyph = about.Value.glyph, E = e, Wait = e.GetDeferral() });
            Raise();
        }
        void DropAsks() { if (Asks.Count == 0) return; var l = Asks.ToList(); Asks.Clear(); foreach (var a in l) a.Answer(null); }

        /// Стерти все, що сайт зберіг: cookie, сховище, кеш
        public async Task ForgetSite()
        {
            var c = Core; if (c == null || !Urls.IsWeb(Url)) return;
            try
            {
                foreach (var k in await c.CookieManager.GetCookiesAsync(Url)) c.CookieManager.DeleteCookie(k);
                await c.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", "{\"origin\":" + Links.Json(new Uri(Url).GetLeftPart(UriPartial.Authority)) + ",\"storageTypes\":\"all\"}");
            }
            catch (Exception ex) { App.Log(ex); }
            Reload();
        }

        // ---------- виконати на сторінці та в усіх вбудованих програвачах ----------

        public async Task<List<string>> Everywhere(string js, Func<string, bool> enough)
        {
            var c = Core; var res = new List<string>(); if (c == null) return res;
            var arg = "{\"expression\":" + Links.Json(js) + ",\"userGesture\":true,\"awaitPromise\":true,\"returnByValue\":true}"; const string on = "{\"autoAttach\":true,\"waitForDebuggerOnStart\":false,\"flatten\":true}", off = "{\"autoAttach\":false,\"waitForDebuggerOnStart\":false,\"flatten\":true}";
            var found = new Queue<string>(); var rec = c.GetDevToolsProtocolEventReceiver("Target.attachedToTarget");
            EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> h = (s, e) => { var j = e.ParameterObjectAsJson; if (j.Contains("\"type\":\"iframe\"")) found.Enqueue(Regex.Match(j, "\"sessionId\":\"([^\"]+)\"").Groups[1].Value); };
            rec.DevToolsProtocolEventReceived += h;
            try
            {
                res.Add(await Limit(c.CallDevToolsProtocolMethodAsync("Runtime.evaluate", arg)) ?? ""); if (enough != null && enough(res[0])) return res;
                await c.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", on); await Task.Delay(120);
                for (int i = 0; i < 25 && found.Count > 0; i++)
                {
                    var id = found.Dequeue();
                    try
                    {
                        res.Add(await Limit(c.CallDevToolsProtocolMethodForSessionAsync(id, "Runtime.evaluate", arg)) ?? ""); if (enough != null && enough(res.Last())) break;
                        await c.CallDevToolsProtocolMethodForSessionAsync(id, "Target.setAutoAttach", on); await Task.Delay(60);
                    }
                    catch (Exception) { }
                }
                await c.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", off);
            }
            catch (Exception ex) { App.Log(ex); }
            finally { rec.DevToolsProtocolEventReceived -= h; }
            return res;
        }
    }
}
