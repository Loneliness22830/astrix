using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Lumen
{
    public partial class App : Application
    {
        public static readonly string Version = typeof(App).Assembly.GetName().Version.ToString(3);
        public static bool Quitting;
        public static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        Mutex _mutex; string _pipe;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            try { Directory.CreateDirectory(Store.Dir); ProfileOptimization.SetProfileRoot(Store.Dir); ProfileOptimization.StartProfile("startup.jit"); } catch (Exception) { }
            _pipe = Profiles.Pipe(Store.Dir);
            _mutex = new Mutex(true, @"Local\" + _pipe, out bool first);
            if (!first && Pass(e.Args)) { Shutdown(); return; }
            Native.SetCurrentProcessExplicitAppUserModelID("Lumen.Browser");
            DispatcherUnhandledException += (s, a) =>
            {
                Log(a.Exception); a.Handled = true;
                if (Lumen.MainWindow.All.Count == 0) Shutdown(1);
            };
            Store.Init(); Downloads.Init(); Profiles.LoadFace();
            SessionEnding += (s, a) => { Quitting = true; Lumen.MainWindow.CaptureSession(); Store.Flush(); };
            Listen();
            Open(e.Args, true);
            var sleep = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
            sleep.Tick += (s, a) => SleepIdle();
            sleep.Start();
            Updater.Start();
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (s, a) => { if (a.IsAvailable) Dispatcher.BeginInvoke(new Action(async () => { await Task.Delay(1500); foreach (var t in Lumen.MainWindow.All.SelectMany(w => w.Tabs).ToList()) t.NetBack(); })); };
#if SELFTEST
            if (e.Args.Contains("--selftest")) SelfTest.Run();
#endif
        }

        public static void Log(Exception ex)
        {
            try
            {
                var f = Path.Combine(Store.Dir, "errors.log");
                if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("s") + " " + Version + "\r\n" + ex + "\r\n\r\n");
            }
            catch (Exception) { }
        }

        void Open(string[] args, bool start)
        {
            if (!start && args.Contains("--quit")) { Quit(); return; }
            bool priv = args.Contains("--private");
            var urls = args.Where(a => !a.StartsWith("--") && Urls.LooksLikeAddress(a)).Select(Urls.Parse).Where(u => !Urls.IsInternal(u)).ToList();
            if (start)
            {
                if (!priv && Store.Settings.Restore && Store.Session.Any(w => w.Tabs.Count > 0))
                    foreach (var s in Store.Session.Where(w => w.Tabs.Count > 0).ToList()) new Lumen.MainWindow(false).Restore(s);
                else if (urls.Count == 0 || priv) { var w = new Lumen.MainWindow(priv); w.Show(); if (urls.Count == 0) w.OpenTab(Urls.NewTab, true); }
            }
            var win = Lumen.MainWindow.LastActive(priv);
            if (win == null || priv && !start) { win = new Lumen.MainWindow(priv); win.Show(); if (urls.Count == 0) win.OpenTab(Urls.NewTab, true); }
            else if (args.Contains("--new-window") && !start) { win = new Lumen.MainWindow(false); win.Show(); if (urls.Count == 0) win.OpenTab(Urls.NewTab, true); }
            foreach (var u in urls) win.OpenTab(u, true);
            if (!start) { if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal; win.Activate(); Native.SetForegroundWindow(win.Handle); }
        }

        bool Pass(string[] args)
        {
            try
            {
                using (var c = new NamedPipeClientStream(".", _pipe, PipeDirection.Out))
                {
                    c.Connect(4000); Native.AllowSetForegroundWindow(-1);
                    using (var w = new StreamWriter(c)) w.Write(string.Join("\n", args));
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        void Listen()
        {
            var me = WindowsIdentity.GetCurrent().User;
            Task.Factory.StartNew(() =>
            {
                while (true)
                    try
                    {
                        var sec = new PipeSecurity(); sec.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                        using (var p = new NamedPipeServerStream(_pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, sec))
                        {
                            p.WaitForConnection();
                            string[] a; using (var r = new StreamReader(p)) a = r.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                            Dispatcher.BeginInvoke(new Action(() => Open(a, false)));
                        }
                    }
                    catch (Exception) { Thread.Sleep(500); }
            }, TaskCreationOptions.LongRunning);
        }

        public static async void SleepIdle()
        {
            int min = Store.Settings.SleepMinutes;
            if (min <= 0) return;
            foreach (var t in Lumen.MainWindow.All.SelectMany(w => w.Tabs).Where(t => !t.Selected && !t.Pinned && t.View != null && DateTime.Now - t.LastUsed > TimeSpan.FromMinutes(2) && !Store.Settings.NoSleep.Contains(Urls.Host(t.Url))).ToList()) await t.Freeze();
            foreach (var t in Lumen.MainWindow.All.SelectMany(w => w.Tabs).ToList())
                if (!t.Selected && !t.Pinned && t.View != null && DateTime.Now - t.LastUsed > TimeSpan.FromMinutes(min) && !Store.Settings.NoSleep.Contains(Urls.Host(t.Url)))
                    if (!await t.Sleep()) t.LastUsed = DateTime.Now - TimeSpan.FromMinutes(min - 1);   // спробуємо пізніше
        }

        static bool _dying;
        public static void EngineDied()
        {
            if (_dying) return;
            _dying = true;
            Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                Engine.Reset();
                foreach (var w in Lumen.MainWindow.All.ToList()) foreach (var t in w.Tabs.ToList()) t.EngineDied();
                foreach (var w in Lumen.MainWindow.All.ToList()) w.Current?.Wake();
                _dying = false;
            }));
        }

        public static void ApplyTheme() { foreach (var w in Lumen.MainWindow.All) w.ApplyTheme(); }

        public static bool Quit()
        {
            if (Downloads.Any && !Ask.Show(Lumen.MainWindow.LastActive(null), "Завантаження ще триває", "Якщо закрити браузер, файл не довантажиться.", "Закрити", "Зачекати")) return false;
            Quitting = true; Lumen.MainWindow.CaptureSession();
            foreach (var w in Lumen.MainWindow.All.ToList()) w.Close();
            Finish();
            return true;
        }

        public static void Finish() { Downloads.CancelAll(); Store.Flush(); Current.Shutdown(); }
    }
}
