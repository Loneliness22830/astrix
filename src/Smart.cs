using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Lumen
{
    /// Рахує просто в адресному рядку: 12*3, (5+7)/2, 200+10%
    static class Calc
    {
        public static bool Try(string q, out string answer)
        {
            answer = null; var s = q.Trim().TrimEnd('=').Trim();
            if (s.Length < 3 || !Regex.IsMatch(s, @"^[\d\s+\-*/×÷:^().,%−]+$") || !Regex.IsMatch(s, @"\d[\s)%]*[+\-*/×÷:^−][\s(\-−]*\d")) return false;
            if (Regex.IsMatch(s, @"^\+?[\d\s()\-−]+$") && Regex.Matches(s, @"[-−]").Count > 1 && !Regex.IsMatch(s, @"\([-−]") || Regex.IsMatch(s, @"^\d+(\.\d+){2,}|^\d{1,2}:\d{2}$|^0\d")) return false;      // телефон, дата, година
            _s = Regex.Replace(s, @"\s", "").Replace('×', '*').Replace('÷', '/').Replace(':', '/').Replace('−', '-').Replace(',', '.'); _i = 0;
            try
            {
                double v = Sum();
                if (_i != _s.Length || double.IsNaN(v) || double.IsInfinity(v)) return false;
                answer = Math.Round(v, 10).ToString("#,0.##########", Uk); return true;
            }
            catch (Exception) { return false; }
        }
        static readonly NumberFormatInfo Uk = new NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "\u00A0" };
        static string _s; static int _i; static bool _pct;
        static char C => _i < _s.Length ? _s[_i] : '\0';
        static double Sum() { double a = Mul(); while (C == '+' || C == '-') { char o = C; _i++; double b = Mul(); if (_pct) b = a * b; a = o == '+' ? a + b : a - b; _pct = false; } return a; }
        static double Mul() { double a = Pow(); while (C == '*' || C == '/') { char o = C; _i++; double b = Pow(); _pct = false; a = o == '*' ? a * b : a / b; } return a; }
        static double Pow() { double a = One(); if (C == '^') { _i++; double b = Pow(); _pct = false; return Math.Pow(a, b); } return a; }
        static double One()
        {
            _pct = false; if (C == '-') { _i++; return -One(); }
            double v;
            if (C == '(') { _i++; v = Sum(); if (C != ')') throw new FormatException(); _i++; }
            else { int k = _i; while (char.IsDigit(C) || C == '.') _i++; v = double.Parse(_s.Substring(k, _i - k), CultureInfo.InvariantCulture); }
            _pct = false; if (C == '%') { _i++; v /= 100; _pct = true; }
            return v;
        }
    }

    /// Пошуковики та швидкий пошук на окремих сайтах
    static class Seek
    {
        public class Place { public string Id, Name, Url, Hint; }
        public static readonly Place[] Engines =
        {
            new Place { Id = "google", Name = "Google", Url = "https://www.google.com/search?q=", Hint = "https://www.google.com/complete/search?client=chrome&hl=uk&ie=utf-8&oe=utf-8&q=" },
            new Place { Id = "duck", Name = "DuckDuckGo", Url = "https://duckduckgo.com/?q=", Hint = "https://duckduckgo.com/ac/?type=list&q=" },
            new Place { Id = "bing", Name = "Bing", Url = "https://www.bing.com/search?q=", Hint = "https://api.bing.com/osjson.aspx?query=" },
        };
        public static Place Now => Engines.FirstOrDefault(e => e.Id == Store.Settings.Engine) ?? Engines[0];

        // Перше слово: де шукати. Sure: такого слова в звичайному пошуку не буває, тож одразу йдемо на сайт.
        static readonly (string keys, string name, string url, bool sure)[] Sites =
        {
            ("yt ют ютуб", "YouTube", "https://www.youtube.com/results?search_query=", true),
            ("вікі wiki", "Вікіпедії", "https://uk.wikipedia.org/w/index.php?search=", true),
            ("tt тт", "TikTok", "https://www.tiktok.com/search?q=", true),
            ("olx олх", "OLX", "https://www.olx.ua/uk/list/q-", true),
            ("gh", "GitHub", "https://github.com/search?q=", true),
            ("розетка rozetka", "Rozetka", "https://rozetka.com.ua/ua/search/?text=", false),
            ("мапа карта map", "Google Картах", "https://www.google.com/maps/search/", false),
            ("фото pic", "Google Зображеннях", "https://www.google.com/search?udm=2&q=", false),
            ("переклад перекласти", "Google Перекладачі", "https://translate.google.com/?sl=auto&tl=uk&text=", false),
        };
        public static OmniItem Site(string q, out bool sure)
        {
            sure = false; int i = q.IndexOf(' ');
            if (i < 1 || i == q.Length - 1) return null;
            var w = q.Substring(0, i).ToLowerInvariant(); var rest = q.Substring(i + 1).Trim();
            foreach (var s in Sites) if (s.keys.Split(' ').Contains(w)) { sure = s.sure; return new OmniItem { Glyph = "\uE721", Title = rest, Sub = "Шукати на " + s.name, Url = s.url + Uri.EscapeDataString(rest) }; }
            return null;
        }

        static HttpClient _http;
#if SELFTEST
        public static string Test;
#endif
        /// Підказки пошуковика. Надсилається лише набраний текст, без cookie. Адреси сайтів не надсилаються.
        public static async Task<List<string>> Hints(string q, bool isPrivate)
        {
            var none = new List<string>(); q = q.Trim();
            if (isPrivate || !Store.Settings.Suggest || q.Length < 2 || q.Length > 100 || Urls.LooksLikeAddress(q) || q.Contains("://") || q.Contains("@") || q.Contains("\\")) return none;
            try
            {
                if (_http == null) { _http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(3) }; _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"); }
                var u = Now.Hint;
#if SELFTEST
                u = Test ?? u;
#endif
                var b = await _http.GetByteArrayAsync(u + Uri.EscapeDataString(q));
                using (var r = JsonReaderWriterFactory.CreateJsonReader(b, XmlDictionaryReaderQuotas.Max))
                    return XElement.Load(r).Elements().Skip(1).First().Elements().Select(x => x.Value).Where(x => x != "" && !Urls.IsWeb(x)).Take(8).ToList();
            }
            catch (Exception) { return none; }
        }
    }

    static class Links
    {
        static readonly HashSet<string> Spy = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "fbclid", "gclid", "gclsrc", "dclid", "wbraid", "gbraid", "yclid", "ysclid", "msclkid", "twclid", "ttclid", "igshid", "igsh", "mc_cid", "mc_eid", "_ga", "_gl", "_hsenc", "_hsmi", "mkt_tok", "ref_src", "ref_url", "spm", "srsltid", "vero_id", "oly_enc_id", "oly_anon_id", "__twitter_impression"
        };
        static readonly Dictionary<string, string> Local = new Dictionary<string, string>
        {
            { "youtube.com", "si feature pp ab_channel" }, { "youtu.be", "si feature" }, { "tiktok.com", "is_from_webapp sender_device sender_web_id _r _t is_copy_url web_id share_app_id share_link_id" },
            { "google.com", "ved ei sca_esv gs_lp sclient sxsrf source uact oq aqs sourceid ie rlz biw bih dpr iflsig gs_lcrp gs_lcp" }, { "instagram.com", "img_index" }, { "x.com", "s t" }, { "twitter.com", "s t" }, { "open.spotify.com", "si" }, { "olx.ua", "reason" }
        };
        /// Прибирає з посилання мітки, за якими стежать, хто ним поділився
        public static string Clean(string u)
        {
            if (!Urls.IsWeb(u)) return u;
            int h = u.IndexOf('#'); var tail = h < 0 ? "" : u.Substring(h); var s = h < 0 ? u : u.Substring(0, h); int q = s.IndexOf('?');
            if (tail.StartsWith("#:~:text=")) tail = "";
            if (q < 0) return s + tail;
            Local.TryGetValue(Urls.Host(u), out var own); var mine = new HashSet<string>((own ?? "").Split(' '));
            var keep = s.Substring(q + 1).Split('&').Where(p => { var n = p.Split('=')[0]; return p != "" && !n.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) && !Spy.Contains(n) && !mine.Contains(n); }).ToList();
            return s.Substring(0, q) + (keep.Count > 0 ? "?" + string.Join("&", keep) : "") + tail;
        }

        /// Посилання й файли з буфера або з перетягнутого
        public static List<string> From(System.Windows.IDataObject d)
        {
            var l = new List<string>();
            try
            {
                if (d == null) return l;
                if (d.GetDataPresent(System.Windows.DataFormats.FileDrop) && d.GetData(System.Windows.DataFormats.FileDrop) is string[] files) l.AddRange(files.Where(File.Exists).Select(f => new Uri(f).AbsoluteUri));
                else if (d.GetData(System.Windows.DataFormats.UnicodeText) is string t) l.AddRange(t.Split('\r', '\n').Select(x => x.Trim()).Where(x => x != "" && Urls.LooksLikeAddress(x)).Select(Urls.Parse).Where(x => !Urls.IsInternal(x)));
            }
            catch (Exception) { }
            return l.Distinct().Take(30).ToList();
        }

        public static string Json(string s)
        {
            var b = new StringBuilder("\"");
            foreach (var c in s) if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32 || c == '\u2028' || c == '\u2029') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c);
            return b.Append('"').ToString();
        }
    }
}
