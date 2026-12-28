using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Lumen
{
    public class Suggestion { public string Glyph { get; set; } public string Title { get; set; } public string Sub { get; set; } public string Url { get; set; } }

    static class Urls
    {
        public const string NewTab = "lumen://newtab", History = "lumen://history", Bookmarks = "lumen://bookmarks", Downloads = "lumen://downloads", Settings = "lumen://settings", Load = "lumen://load";
        static readonly Regex Domain = new Regex(@"^[^\s/?#@:]+\.[^\s/?#@:.\d][^\s/?#@:.]+\.?(:\d{1,5})?([/?#].*)?$", RegexOptions.CultureInvariant);
        static readonly Regex Ip = new Regex(@"^(localhost|\d{1,3}(\.\d{1,3}){3}|\[[0-9a-f:]+\])(:\d{1,5})?([/?#].*)?$", RegexOptions.IgnoreCase);

        public static bool IsInternal(string u) => u != null && u.StartsWith("lumen://", StringComparison.OrdinalIgnoreCase);
        public static bool IsWeb(string u) => u != null && (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        public static string Search(string q) => "https://www.google.com/search?q=" + Uri.EscapeDataString(q);

        public static bool LooksLikeAddress(string t)
        {
            t = t.Trim();
            if (IsWeb(t) || IsInternal(t) || t.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return true;
            if (Regex.IsMatch(t, @"^[a-zA-Z]:[\\/]")) return File.Exists(t);
            return Domain.IsMatch(t) || Ip.IsMatch(t);
        }

        public static string Parse(string t)
        {
            t = (t ?? "").Trim();
            if (t == "") return NewTab;
            if (!LooksLikeAddress(t)) return Search(t);
            if (IsWeb(t) || IsInternal(t) || t.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return t;
            if (Regex.IsMatch(t, @"^[a-zA-Z]:[\\/]")) return new Uri(t).AbsoluteUri;
            return (Ip.IsMatch(t) ? "http://" : "https://") + t;
        }

        public static string Host(string u)
        {
            if (!Uri.TryCreate(u, UriKind.Absolute, out var x) || !IsWeb(u)) return "";
            var h = x.IdnHost.ToLowerInvariant();
            return h.StartsWith("www.") ? h.Substring(4) : h;
        }

        // Адреса для показу: без https:// і www., читабельною мовою
        public static string Pretty(string u)
        {
            if (string.IsNullOrEmpty(u) || IsInternal(u)) return "";
            var s = u;
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(8);
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4);
            int i = s.IndexOfAny(new[] { '/', '?', '#' });
            if (i >= 0)
            {
                // Розкодовуємо лише шлях: назву сайту підробити так не можна
                var tail = s.Substring(i);
                try { var d = Uri.UnescapeDataString(tail); if (!d.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\uFFFD' || c >= '\u200B' && c <= '\u202E')) tail = d; } catch (Exception) { }
                s = s.Substring(0, i) + tail;
            }
            return s.EndsWith("/") && s.IndexOf('/') == s.Length - 1 ? s.TrimEnd('/') : s;
        }

        public static List<Suggestion> Suggest(string text)
        {
            var q = text.Trim();
            var list = new List<Suggestion>();
            if (q == "") return list;
            bool addr = LooksLikeAddress(q);
            var first = addr ? new Suggestion { Glyph = "\uE774", Title = q, Sub = "Відкрити сайт", Url = Parse(q) }
                             : new Suggestion { Glyph = "\uE721", Title = q, Sub = "Шукати в Google", Url = Search(q) };
            var words = q.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var found = new Dictionary<string, (double score, Suggestion s)>();
            void Try(string url, string title, double basis, string glyph)
            {
                var pretty = Pretty(url);
                if (pretty == "") return;
                var low = pretty.ToLowerInvariant(); var tl = (title ?? "").ToLowerInvariant();
                foreach (var w in words) if (low.IndexOf(w, StringComparison.Ordinal) < 0 && tl.IndexOf(w, StringComparison.Ordinal) < 0) return;
                double score = basis + (low.StartsWith(words[0], StringComparison.Ordinal) ? 60 : 0) + (tl.StartsWith(words[0], StringComparison.Ordinal) ? 25 : 0) - Math.Min(20, low.Length / 8.0);
                if (found.TryGetValue(pretty, out var old)) { found[pretty] = (Math.Max(score, old.score) + 4, old.s); return; }
                found[pretty] = (score, new Suggestion { Glyph = glyph, Title = string.IsNullOrEmpty(title) ? pretty : title, Sub = pretty, Url = url });
            }
            foreach (var b in Store.Bookmarks) Try(b.Url, b.Title, 40, "\uE735");
            foreach (var f in Store.Favorites) Try(f.Url, f.Title, 30, "\uE735");
            foreach (var v in Store.History) Try(v.Url, v.Title, Math.Min(30, v.Count * 3), "\uE81C");
            list.Add(first);
            list.AddRange(found.Values.OrderByDescending(x => x.score).Take(7).Select(x => x.s));
            return list;
        }

        // Дописування адреси: «you» → «youtube.com»
        public static string Complete(string typed)
        {
            if (typed.Length < 2 || typed.IndexOf(' ') >= 0) return null;
            string best = null; double top = 0; var sums = new Dictionary<string, double>();
            void Add(string url, double w)
            {
                var h = Host(url);
                if (h == "" || !h.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return;
                sums.TryGetValue(h, out var s); sums[h] = s + w;
            }
            foreach (var v in Store.History) Add(v.Url, v.Count);
            foreach (var b in Store.Bookmarks) Add(b.Url, 5);
            foreach (var f in Store.Favorites) Add(f.Url, 3);
            foreach (var p in sums) if (p.Value > top) { top = p.Value; best = p.Key; }
            return best;
        }
    }
}
