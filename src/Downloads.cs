using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Web.WebView2.Core;

namespace Lumen
{
    public class DownloadItem : INotifyPropertyChanged
    {
        public string Path { get; set; }
        public string Url { get; set; }
        public long Total { get; set; }
        public long Received { get; set; }
        public long Time { get; set; }
        public string State { get; set; } = "run";   // run, pause, done, fail, cancel
        public string Reason { get; set; }
        public bool Private { get; set; }
        internal CoreWebView2DownloadOperation Op;
        long _lastBytes; DateTime _lastAt = DateTime.UtcNow; double _speed;

        public string Name => System.IO.Path.GetFileName(Path ?? "");
        public bool Active => State == "run" || State == "pause";
        public bool Done => State == "done";
        public bool CanShow => Done && File.Exists(Path);
        public bool Unknown => State == "run" && Total <= 0;
        public double Percent => Total > 0 ? Math.Min(100, 100.0 * Received / Total) : 0;
        public string PauseText => State == "pause" ? "Продовжити" : "Призупинити";
        public string Info
        {
            get
            {
                switch (State)
                {
                    case "run":
                        var s = Size(Received) + (Total > 0 ? " з " + Size(Total) : "");
                        if (_speed > 1000) s += " · " + Size((long)_speed) + "/с" + (Total > 0 ? " · " + Left((Total - Received) / _speed) : "");
                        return s;
                    case "pause": return "Призупинено · " + Size(Received) + (Total > 0 ? " з " + Size(Total) : "");
                    case "done": return File.Exists(Path) ? Size(Total) + " · " + Urls.Host(Url) : "Файл переміщено або видалено";
                    case "cancel": return "Скасовано";
                    default: return Reason ?? "Не вдалося завантажити";
                }
            }
        }

        static string Left(double sec) => sec < 60 ? "ще " + Math.Max(1, (int)sec) + " с" : sec < 3600 ? "ще " + (int)(sec / 60) + " хв" : "ще " + (int)(sec / 3600) + " год";
        public static string Size(long b) => b < 1024 ? b + " Б" : b < 1048576 ? (b / 1024.0).ToString("0") + " КБ" : b < 1073741824 ? (b / 1048576.0).ToString("0.0") + " МБ" : (b / 1073741824.0).ToString("0.00") + " ГБ";

        public event PropertyChangedEventHandler PropertyChanged;
        public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

        internal void Measure()
        {
            var now = DateTime.UtcNow; var dt = (now - _lastAt).TotalSeconds;
            if (dt < 0.4) return;
            var v = (Received - _lastBytes) / dt;
            _speed = _speed == 0 ? v : _speed * 0.6 + v * 0.4;
            _lastBytes = Received; _lastAt = now;
            Changed();
        }

        public void TogglePause() { try { if (State == "pause") { Op?.Resume(); State = "run"; } else { Op?.Pause(); State = "pause"; } } catch (Exception) { } Changed(); }
        public void Cancel() { try { Op?.Cancel(); } catch (Exception) { } }
        public void Open() { try { if (File.Exists(Path)) Process.Start(new ProcessStartInfo(Path) { UseShellExecute = true }); } catch (Exception) { } }
        public void Show() { try { if (File.Exists(Path)) Process.Start("explorer.exe", "/select,\"" + Path + "\""); } catch (Exception) { } }
    }

    static class Downloads
    {
        public static readonly ObservableCollection<DownloadItem> Normal = new ObservableCollection<DownloadItem>(), Hidden = new ObservableCollection<DownloadItem>();
        public static ObservableCollection<DownloadItem> For(bool isPrivate) => isPrivate ? Hidden : Normal;
        public static event Action Changed;
        public static bool Any => Normal.Concat(Hidden).Any(x => x.Active);

        public static void Init()
        {
            foreach (var r in Store.Downloads) Normal.Add(new DownloadItem { Path = r.Path, Url = r.Url, State = r.State, Total = r.Total, Received = r.Total, Time = r.Time });
        }

        static void Save()
        {
            Store.Downloads = Normal.Where(x => !x.Active).Take(200).Select(x => new DownloadRecord { Path = x.Path, Url = x.Url, State = x.State, Total = x.Total, Time = x.Time }).ToList();
            Store.SaveDownloads();
        }

        public static void Start(Tab tab, CoreWebView2DownloadStartingEventArgs e)
        {
            e.Handled = true;    // показуємо власний список замість стандартного
            var op = e.DownloadOperation;
            var d = new DownloadItem { Op = op, Path = e.ResultFilePath, Url = op.Uri, Total = Convert.ToInt64(op.TotalBytesToReceive ?? 0), Private = tab.Private, Time = Store.Now };
            tab.ActiveDownloads++;
            For(tab.Private).Insert(0, d);
            op.BytesReceivedChanged += (s, a) => { d.Received = op.BytesReceived; if (op.TotalBytesToReceive != null) d.Total = Convert.ToInt64(op.TotalBytesToReceive); d.Measure(); };
            op.StateChanged += (s, a) =>
            {
                if (d.State == "done" || d.State == "cancel") return;
                d.Path = op.ResultFilePath;
                d.Received = op.BytesReceived;
                if (op.State == CoreWebView2DownloadState.InProgress) { d.State = "run"; d.Changed(); return; }
                if (op.State == CoreWebView2DownloadState.Completed) { d.State = "done"; d.Total = d.Received; }
                else if (op.InterruptReason == CoreWebView2DownloadInterruptReason.UserPaused) { d.State = "pause"; d.Changed(); return; }
                else
                {
                    d.State = op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "cancel" : "fail";
                    d.Reason = Why(op.InterruptReason);
                }
                d.Op = null;
                tab.ActiveDownloads--;
                tab.ReleaseIfOrphan();
                d.Changed(); Save(); Changed?.Invoke();
            };
            Changed?.Invoke();
        }

        static string Why(CoreWebView2DownloadInterruptReason r)
        {
            var n = r.ToString();
            if (n.Contains("Malicious") || n.Contains("SecurityCheck") || n.Contains("BlockedByPolicy")) return "Файл заблоковано: він може бути небезпечним";
            if (n.Contains("NoSpace")) return "На диску мало місця";
            if (n.Contains("AccessDenied")) return "Немає доступу до папки";
            if (n.StartsWith("Network")) return "Зник зв'язок з інтернетом";
            if (n.StartsWith("Server")) return "Сайт не віддав файл";
            return "Не вдалося завантажити";
        }

        public static void Remove(DownloadItem d) { if (d.Active) return; For(d.Private).Remove(d); if (!d.Private) Save(); Changed?.Invoke(); }
        public static void Clear(bool isPrivate)
        {
            var l = For(isPrivate);
            foreach (var d in l.Where(x => !x.Active).ToList()) l.Remove(d);
            if (!isPrivate) Save();
            Changed?.Invoke();
        }
        public static void CancelAll() { foreach (var d in Normal.Concat(Hidden).Where(x => x.Active).ToList()) d.Cancel(); }
    }
}
