using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lumen
{
    /// Власний диспетчер: усе, що браузер забирає в комп'ютера, в одному місці
    class LoadPage : ListPage
    {
        class Part { public string Name, Glyph, Note; public ImageSource Icon; public long Mb; public double Cpu; public Tab Tab; public int Order; }
        readonly StackPanel _l = new StackPanel { Margin = new Thickness(0, 0, 8, 30) };
        readonly TextBlock _mem = Ui.Text("", 30, true), _cpu = Ui.Text("", 30, true);
        readonly DispatcherTimer _t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        readonly TextBlock _watch = Ui.Note("");
        public List<string> Rows = new List<string>();
        Dictionary<int, double> _last = new Dictionary<int, double>(); readonly Stopwatch _clock = Stopwatch.StartNew(); bool _busy;

        public LoadPage(MainWindow w) : base(w, "Навантаження")
        {
            Side(Ui.Button("Приспати інші вкладки", "Soft", w.SleepOthers));
            var top = new Grid { Margin = new Thickness(0, 0, 8, 12) }; top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition());
            Big(top, 0, _mem, _watch); Big(top, 1, _cpu, Ui.Note("Процесор"));
            DockPanel.SetDock(top, Dock.Top); Body.Children.Add(top);
            Body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _l });
            _t.Tick += (s, e) => Measure();
            IsVisibleChanged += (s, e) => { if (IsVisible) { Measure(); _t.Start(); } else _t.Stop(); };
            Unloaded += (s, e) => _t.Stop(); Loaded += (s, e) => { if (IsVisible) _t.Start(); };
        }
        static void Big(Grid g, int col, TextBlock value, TextBlock name)
        {
            var p = new StackPanel(); p.Children.Add(value); p.Children.Add(name);
            var c = Ui.Card(p, new Thickness(18, 12, 18, 14)); c.Margin = new Thickness(col == 0 ? 0 : 5, 0, col == 0 ? 5 : 0, 0); Grid.SetColumn(c, col); g.Children.Add(c);
        }

        async void Measure()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var parts = new List<Part>(); var now = new Dictionary<int, double>();
                double ms = Math.Max(1, _clock.Elapsed.TotalMilliseconds); _clock.Restart();
                double Cpu(int pid) { var c = Native.Cpu(pid); now[pid] = c; return _last.TryGetValue(pid, out var o) ? Math.Max(0, (c - o) / ms / Environment.ProcessorCount * 100) : 0; }
                int me = Process.GetCurrentProcess().Id;
                parts.Add(new Part { Name = "Вікно Lumen", Glyph = "\uE737", Mb = Native.Memory(me), Cpu = Cpu(me), Order = 1 });
                var tabs = MainWindow.All.SelectMany(x => x.Tabs).ToList();
                var info = await Engine.Processes();
                var byTab = new Dictionary<Tab, Part>();
                foreach (var x in info)
                {
                    int id = x.ProcessInfo.ProcessId; var kind = x.ProcessInfo.Kind;
                    var p = new Part { Mb = Native.Memory(id), Cpu = Cpu(id), Order = 3, Glyph = "\uE950" };
                    if (p.Mb == 0) continue;
                    if (kind == CoreWebView2ProcessKind.Renderer)
                    {
                        // Сайт із вбудованими програвачами чи банерами живе в кількох процесах. Для людини це одна вкладка, тож складаємо їх в один рядок.
                        var mine = Engine.Owners(x, tabs);
                        foreach (var t in mine)
                        {
                            if (!byTab.TryGetValue(t, out var row)) { byTab[t] = row = new Part { Tab = t, Name = t.Private ? "Приватна вкладка" : t.Title, Note = Urls.Host(t.Url), Icon = t.Icon, Glyph = "\uE774", Order = 0 }; parts.Add(row); }
                            row.Mb += p.Mb / mine.Count; row.Cpu += p.Cpu / mine.Count;
                        }
                        if (mine.Count > 0) continue;
                        p.Name = Store.Settings.AdBlock && Guard.Full ? "Блокувальник реклами й фонові процеси" : "Фонові процеси";
                    }
                    else p.Name = kind == CoreWebView2ProcessKind.Gpu ? "Графіка й відео" : kind == CoreWebView2ProcessKind.Browser ? "Рушій" : "Мережа, звук та інші служби";
                    parts.Add(p);
                }
                _last = now;
                foreach (var g in parts.Where(p => p.Order == 3).GroupBy(p => p.Name).Where(g => g.Count() > 1).ToList())
                {
                    foreach (var p in g) parts.Remove(p);
                    parts.Add(new Part { Name = g.Key, Glyph = "\uE950", Order = 3, Mb = g.Sum(p => p.Mb), Cpu = g.Sum(p => p.Cpu) });
                }
                _mem.Text = Mb(parts.Sum(p => p.Mb)); _cpu.Text = parts.Sum(p => p.Cpu).ToString("0.0") + "%";
                Rows = parts.OrderBy(p => p.Order).Select(p => p.Name).ToList();
                _watch.Text = Engine.Watching > 0 ? "Пам'ять Lumen разом із рушієм. Поки сайт був на екрані: " + Engine.Watching + " МБ" : "Пам'ять Lumen разом із рушієм";
                _l.Children.Clear();
                foreach (var p in parts.OrderBy(p => p.Order).ThenByDescending(p => p.Mb)) _l.Children.Add(Row(p));
                int asleep = tabs.Count(t => t.Asleep);
                if (asleep > 0) _l.Children.Add(Ui.Note("Ще вкладок, які сплять і не займають пам'ять: " + asleep + ".", 10));
            }
            catch (Exception ex) { App.Log(ex); _t.Stop(); }
            finally { _busy = false; }
        }
        static string Mb(long b) => (b / 1048576.0).ToString("0") + " МБ";

        UIElement Row(Part p)
        {
            var d = new DockPanel { Margin = new Thickness(10, 9, 0, 9) };
            void Right(UIElement e) { DockPanel.SetDock(e, Dock.Right); d.Children.Add(e); }
            var tab = p.Tab;
            Right(new Border { Width = 104, Child = tab != null && !tab.Selected ? Ui.Button("Приспати", "Flat", async () => { await tab.Sleep(true); Measure(); }) : null });
            var c = Ui.Text(p.Cpu.ToString("0.0") + "%"); c.Width = 70; c.TextAlignment = TextAlignment.Right; Right(c);
            var m = Ui.Text(Mb(p.Mb)); m.Width = 90; m.TextAlignment = TextAlignment.Right; Right(m);
            d.Children.Add(p.Icon != null ? new Image { Source = p.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 14, 0) } : new Border { Width = 30, Child = Ui.Glyph(p.Glyph, 15) } as UIElement);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var n = Ui.Text(p.Name); n.TextWrapping = TextWrapping.NoWrap; n.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(n);
            if (p.Note != null) { var s = Ui.Note(p.Note, 0); s.FontSize = 12.5; t.Children.Add(s); }
            d.Children.Add(t);
            return d;
        }
        public override void Refresh() { if (IsVisible) Measure(); }
    }
}
