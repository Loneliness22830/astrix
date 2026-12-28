using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Lumen
{
    public class Site { public string Url { get; set; } public string Title { get; set; } public string Folder { get; set; } }
    public class Visit { public string Url { get; set; } public string Title { get; set; } public long Time { get; set; } public int Count { get; set; } }
    public class SavedTab
    {
        public string Url { get; set; } public string Title { get; set; } public bool Pinned { get; set; } public string Group { get; set; } public string Name { get; set; } public int Every { get; set; }
        [IgnoreDataMember] public int Batch; [IgnoreDataMember] public int At; [IgnoreDataMember] public int Color;      // лише для «Повернути закриту»
    }
    public class SavedWindow
    {
        public List<SavedTab> Tabs { get; set; } = new List<SavedTab>();
        public List<string> Groups { get; set; } = new List<string>();
        public List<string> Shut { get; set; } = new List<string>();
        public List<int> Colors { get; set; } = new List<int>();
        public int Active { get; set; }
        public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; }
        public bool Max { get; set; }
    }
    public class DownloadRecord { public string Path { get; set; } public string Url { get; set; } public string State { get; set; } public long Total { get; set; } public long Time { get; set; } }
    public class Settings
    {
        public string Theme { get; set; } = "dark";
        public bool Restore { get; set; } = true;
        public int SleepMinutes { get; set; } = 10;
        public bool AdBlock { get; set; } = true;
        public string AdId { get; set; }
        public string AdVersion { get; set; }
        public string Tabs { get; set; } = "left";      // left, right, top, bottom
        public bool Compact { get; set; }
        public double Side { get; set; } = 280;
        public bool AutoUpdate { get; set; } = true;
        public List<string> AdAllow { get; set; } = new List<string>();
        public List<string> NoSleep { get; set; } = new List<string>();
        public bool Suggest { get; set; } = true;       // підказки пошуковика під час набору
        public string Engine { get; set; } = "google";
        public bool Recent { get; set; }                // Ctrl+Tab за порядком користування
        public bool Peek { get; set; } = true;          // знімок сторінки при наведенні на вкладку
        public bool NoNotify { get; set; }              // нікому не дозволяти сповіщення
        public bool DarkPages { get; set; }
        public List<string> DarkSkip { get; set; } = new List<string>();
        public List<string> QuietSites { get; set; } = new List<string>();
        public Dictionary<string, double> Zooms { get; set; } = new Dictionary<string, double>();
        public int ReaderSize { get; set; } = 19;
        public string ReaderTheme { get; set; } = "dark";   // dark, light, warm
        public string Version { get; set; }
        public string Notes { get; set; }
    }

    /// Усі дані профілю лежать у %LocalAppData%\Lumen на цьому комп'ютері й нікуди не надсилаються.
    static class Store
    {
        public static readonly string Dir = Profiles.Dir;

        public static Settings Settings;
        public static List<Site> Bookmarks, Favorites;
        public static List<Visit> History;
        public static List<SavedWindow> Session;
        public static List<DownloadRecord> Downloads;
        public static event Action BookmarksChanged;

        static readonly Dictionary<string, Func<byte[]>> _dirty = new Dictionary<string, Func<byte[]>>();
        static readonly object _disk = new object();
        static DispatcherTimer _timer;

        public static void Init()
        {
            Directory.CreateDirectory(Dir);
            Settings = Load<Settings>("settings.json") ?? new Settings();
            Bookmarks = Load<List<Site>>("bookmarks.json") ?? new List<Site>();
            History = Load<List<Visit>>("history.json") ?? new List<Visit>();
            Session = Load<List<SavedWindow>>("session.json") ?? new List<SavedWindow>();
            Downloads = Load<List<DownloadRecord>>("downloads.json") ?? new List<DownloadRecord>();
            Favorites = Load<List<Site>>("favorites.json") ?? new List<Site>
            {
                new Site { Url = "https://www.youtube.com/", Title = "YouTube" },
                new Site { Url = "https://www.google.com/", Title = "Google" },
                new Site { Url = "https://web.telegram.org/", Title = "Telegram" },
                new Site { Url = "https://www.tiktok.com/", Title = "TikTok" },
                new Site { Url = "https://mail.google.com/", Title = "Gmail" },
            };
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
            _timer.Tick += (s, e) => { _timer.Stop(); var jobs = Take(); Task.Run(() => Write(jobs)); };
        }

        static T Load<T>(string name) where T : class
        {
            var path = Path.Combine(Dir, name);
            foreach (var p in new[] { path, path + ".bak" })
            {
                if (!File.Exists(p)) continue;
                try { using (var f = File.OpenRead(p)) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(f); }
                catch (Exception) { try { File.Copy(p, p + ".broken", true); } catch (Exception) { } }
            }
            return null;
        }

        static void Later<T>(string name, Func<T> snapshot)
        {
            lock (_dirty) _dirty[name] = () =>
            {
                using (var m = new MemoryStream()) { new DataContractJsonSerializer(typeof(T)).WriteObject(m, snapshot()); return m.ToArray(); }
            };
            if (!_timer.IsEnabled) _timer.Start();
        }

        static List<KeyValuePair<string, byte[]>> Take()
        {
            lock (_dirty)
            {
                var list = _dirty.Select(x => new KeyValuePair<string, byte[]>(x.Key, x.Value())).ToList();
                _dirty.Clear();
                return list;
            }
        }

        static void Write(List<KeyValuePair<string, byte[]>> jobs)
        {
            lock (_disk)
                foreach (var j in jobs)
                    try
                    {
                        var path = Path.Combine(Dir, j.Key);
                        File.WriteAllBytes(path + ".tmp", j.Value);
                        if (File.Exists(path)) File.Replace(path + ".tmp", path, path + ".bak");
                        else File.Move(path + ".tmp", path);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
        }

        public static void Flush() { _timer?.Stop(); Write(Take()); }

        public static void SaveSettings() => Later("settings.json", () => Settings);
        public static void SaveBookmarks() { Later("bookmarks.json", () => Bookmarks); BookmarksChanged?.Invoke(); }
        public static void SaveFavorites() => Later("favorites.json", () => Favorites);
        public static void SaveHistory() => Later("history.json", () => History);
        public static void SaveDownloads() => Later("downloads.json", () => Downloads);
        public static void SaveSession() => Later("session.json", () => Session);

        public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public static DateTime Local(long t) => DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime;

        public static void AddVisit(string url, string title)
        {
            var today = DateTime.Today;
            for (int i = 0; i < History.Count && Local(History[i].Time).Date == today; i++)
                if (History[i].Url == url)
                {
                    var v = History[i];
                    if (Now - v.Time > 5) v.Count++;
                    v.Time = Now;
                    if (!string.IsNullOrEmpty(title)) v.Title = title;
                    History.RemoveAt(i); History.Insert(0, v);
                    SaveHistory(); return;
                }
            History.Insert(0, new Visit { Url = url, Title = title, Time = Now, Count = 1 });
            if (History.Count > 5000) History.RemoveRange(5000, History.Count - 5000);
            SaveHistory();
        }
    }
}
