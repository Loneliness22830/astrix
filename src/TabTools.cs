using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Lumen
{
    /// Дії з вкладками: кілька одразу, закриті, однакові, знімок при наведенні, порядок Ctrl+Tab
    public partial class MainWindow
    {
        // ---------- кілька вкладок одразу ----------

        List<Tab> Chosen => Tabs.Where(t => t.Marked).ToList();
        internal void Mark(Tab t, bool range)
        {
            if (Current != null && !Current.Marked && Chosen.Count == 0) Current.Marked = true;
            if (range && Current != null) { int a = Tabs.IndexOf(Current), b = Tabs.IndexOf(t); for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) Tabs[i].Marked = true; }
            else t.Marked = !t.Marked;
            if (Chosen.Count < 2 && Current?.Marked == true) Current.Marked = false;
            foreach (var i in Shelf.Items) i.Look();
        }
        internal void Unmark() { bool any = false; foreach (var t in Tabs) if (t.Marked) { t.Marked = false; any = true; } if (any) foreach (var i in Shelf.Items) i.Look(); }

        void ManyMenu(UIElement at)
        {
            var l = Chosen; string n = Many(l.Count);
            ShowMenu(at, new object[]
            {
                Item("Нова група: " + n, "\uE8F4", () => { var r = Ask.Fields(this, "Нова група", "Створити", ("Назва, наприклад «Навчання»", "")); if (r != null) { var g = NewGroup(l[0], r[0] == "" ? "Нова група" : r[0]); foreach (var t in l) { t.Pinned = false; t.Group = g; } GroupsChanged(); Unmark(); } }),
                Item("Додати в закладки", "\uE734", () => { Toast("Додано закладок: " + Keep(l, null)); Unmark(); }, null, l.Any(t => Urls.IsWeb(t.Url))),
                Item("Копіювати посилання", "\uE71B", () => { Copy(string.Join("\r\n", l.Where(t => !t.Internal).Select(t => t.Url)), "Посилання скопійовано"); Unmark(); }),
                Item("Приспати", "\uE708", async () => { Unmark(); foreach (var t in l) await t.Sleep(true); }),
                new Separator(),
                Item("Закрити: " + n, "\uE711", () => CloseMany(l, null)),
            });
        }
        internal static string Many(int n) => n + (n % 10 == 1 && n % 100 != 11 ? " вкладка" : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20) ? " вкладки" : " вкладок");

        // ---------- закрити й повернути ----------

        static int _batch;
        public void CloseMany(List<Tab> l, string say)
        {
            if (l.Count == 0) { if (say != null) Toast(say); return; }
            Unmark(); if (l.Count == Tabs.Count) OpenTab(Urls.NewTab, true);
            int b = ++_batch; foreach (var t in l) CloseTab(t, true, b);
            Toast("Закрито: " + Many(l.Count), "Повернути", ReopenTab);
        }
        List<Tab> Below(Tab t) => Tabs.Skip(Tabs.IndexOf(t) + 1).Where(x => !x.Pinned).ToList();
        List<Tab> Twins() => Tabs.Where(t => !t.Internal).GroupBy(t => t.Url).SelectMany(g => g.OrderByDescending(t => t.Selected).ThenByDescending(t => t.Pinned).ThenByDescending(t => t.View != null).Skip(1)).Where(t => !t.Pinned).ToList();
        public void CloseTwins() => CloseMany(Twins(), "Однакових вкладок немає");

        public void ReopenTab() { if (ClosedTabs.Count > 0) Reopen(ClosedTabs[ClosedTabs.Count - 1]); }
        void Reopen(SavedTab s)
        {
            var l = s.Batch == 0 ? new List<SavedTab> { s } : ClosedTabs.Where(x => x.Batch == s.Batch).ToList();
            ClosedTabs.RemoveAll(l.Contains); Tab last = null;
            foreach (var x in Enumerable.Reverse(l))
            {
                var t = last = new Tab(Private) { Window = this }; t.Restore(x);
                if (x.Group != null && !x.Pinned) { t.Group = Groups.FirstOrDefault(g => g.Name == x.Group); if (t.Group == null) Groups.Add(t.Group = new TabGroup { Name = x.Group, Color = x.Color }); }
                Tabs.Insert(Math.Max(0, Math.Min(x.At, Tabs.Count)), t); Hook(t);
            }
            Arrange(); Shelf.Sync(); Select(last); SessionChanged();
        }

        public void ClosedMenu(UIElement at)
        {
            var l = new List<object>(); var seen = new HashSet<int>();
            foreach (var s in Enumerable.Reverse(ClosedTabs))
            {
                if (s.Batch != 0 && !seen.Add(s.Batch)) continue;
                int n = s.Batch == 0 ? 1 : ClosedTabs.Count(x => x.Batch == s.Batch); var x0 = s;
                l.Add(Item(n > 1 ? (s.Group != null ? "Група «" + Short(s.Group) + "»: " : "Разом: ") + Many(n) : Short2(string.IsNullOrEmpty(s.Title) ? Urls.Pretty(s.Url) : s.Title), n > 1 ? "\uE8F4" : "\uE7A7", () => Reopen(x0), l.Count == 0 ? "Ctrl+Shift+T" : null));
                if (l.Count == 14) break;
            }
            if (l.Count == 0) l.Add(Item("Закритих вкладок немає", "\uE7A7", () => { }, null, false));
            ShowMenu(at, l);
        }
        static string Short2(string s) => s.Length > 46 ? s.Substring(0, 45) + "…" : s;

        // ---------- група ----------

        int Keep(List<Tab> l, string folder)
        {
            int n = 0;
            foreach (var t in l) if (Urls.IsWeb(t.Url) && !Store.Bookmarks.Any(b => b.Url == t.Url && b.Folder == folder)) { Store.Bookmarks.Add(new Site { Url = t.Url, Title = t.Shown, Folder = folder }); n++; }
            Store.SaveBookmarks(); return n;
        }
        /// Рядок кольорових кружечків у меню групи
        FrameworkElement Dots(TabGroup g)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-28, 2, 0, 2) };
            for (int i = 0; i < TabGroup.Paints.Length; i++)
            {
                int c = i; var b = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brushes.Transparent, BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 3, 0), ToolTip = TabGroup.Names[i] };
                if (g.Color == i) b.SetResourceReference(Border.BorderBrushProperty, "Text"); b.Child = new Ellipse { Width = 16, Height = 16, Fill = TabGroup.Paint(i) };
                b.PreviewMouseLeftButtonUp += (s, e) => { g.Color = c; GroupsChanged(); }; p.Children.Add(b);
            }
            return p;
        }

        // ---------- перетягнуті й скопійовані посилання ----------

        void InitTabs()
        {
            Root.AllowDrop = true;
            Root.DragOver += (s, e) => { if (e.Handled) return; e.Effects = Links.From(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Root.Drop += (s, e) => { if (e.Handled) return; e.Handled = true; Tab last = null; foreach (var u in Links.From(e.Data)) last = OpenTab(u, false); if (last != null) { Select(last); Activate(); } };
            ShelfScroll.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { e.Handled = true; OpenTab(Urls.NewTab, true); } };
            BottomRow.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { e.Handled = true; OpenTab(Urls.NewTab, true); } };
            PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; Current?.Back(); } else if (e.ChangedButton == MouseButton.XButton2) { e.Handled = true; Current?.Forward(); } };
        }
        public void OpenCopied()
        {
            try
            {
                var l = Links.From(Clipboard.GetDataObject()); var text = l.Count == 0 && Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
                if (l.Count > 0) foreach (var u in l) OpenTab(u, true);
                else if (text != "" && text.Length < 300 && !text.Contains("\n")) OpenTab(Urls.Search(text), true);
                else Toast("Скопійованого посилання немає");
            }
            catch (Exception) { Toast("Не вдалося прочитати скопійоване"); }
        }

        // ---------- Ctrl+Tab ----------

        List<Tab> _ring; Dictionary<Tab, DateTime> _ringUsed; int _ringAt; DispatcherTimer _ringTimer;
        void StepRecent(int d)
        {
            if (_ring == null)
            {
                _ring = Tabs.OrderByDescending(t => t == Current ? DateTime.MaxValue : t.LastUsed).ToList(); _ringUsed = Tabs.ToDictionary(t => t, t => t.LastUsed); _ringAt = 0;
                _ringTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
                _ringTimer.Tick += (s, e) =>
                {
                    if (Native.Down(0x11)) return;
                    _ringTimer.Stop(); foreach (var t in _ring.Skip(1)) if (t != Current && _ringUsed.TryGetValue(t, out var u)) t.LastUsed = u;      // вкладки, повз які лише пройшли
                    _ring = null;
                };
                _ringTimer.Start();
            }
            _ring.RemoveAll(t => !Tabs.Contains(t)); if (_ring.Count == 0) return;
            _ringAt = (_ringAt + d + _ring.Count) % _ring.Count; Select(_ring[_ringAt]);
        }

        // ---------- знімок сторінки при наведенні ----------

        DispatcherTimer _peekWait; TabView _peek;
        internal void PeekOver(TabView v)
        {
            if (!Store.Settings.Peek || TabDrag.Busy || !IsActive) return;
            _peek = v; if (_peekWait == null) { _peekWait = new DispatcherTimer(); _peekWait.Tick += (s, e) => { _peekWait.Stop(); PeekShow(); }; }
            _peekWait.Stop(); _peekWait.Interval = TimeSpan.FromMilliseconds(PeekPopup.IsOpen ? 60 : 480); _peekWait.Start();
        }
        internal void PeekOut() { _peek = null; _peekWait?.Stop(); PeekPopup.IsOpen = false; }
        void PeekShow()
        {
            var v = _peek; if (v == null || !v.IsMouseOver || _menu?.IsOpen == true || Panel.IsOpen || TabDrag.Busy) return;
            var t = v.Tab; bool narrow = v.Tab.Pinned || Shelf.Compact || Shelf.Flat; if (t.Internal && !narrow) { PeekPopup.IsOpen = false; return; }
            PeekPic.Visibility = t.Thumb != null && !t.Selected ? Visibility.Visible : Visibility.Collapsed; PeekImage.Source = t.Thumb;
            PeekTitle.Text = t.Shown; PeekHost.Text = t.Internal ? "" : Urls.Host(t.Url); PeekHost.Visibility = t.Internal ? Visibility.Collapsed : Visibility.Visible;
            PeekNote.Text = t.Internal ? "" : t.Asleep ? "Спить, пам'ять не займає" : (t.Mb >= 1 ? t.Mb.ToString("0") + " МБ" : "Відкрита") + (t.Audio ? ", грає звук" : "") + (t.Every > 0 ? ", оновлюється кожні " + t.Every + " хв" : ""); PeekNote.Visibility = PeekHost.Visibility;
            PeekPopup.IsOpen = false; PeekPopup.PlacementTarget = v; PeekPopup.Placement = Mode == "right" ? PlacementMode.Left : Mode == "top" ? PlacementMode.Bottom : Mode == "bottom" ? PlacementMode.Top : PlacementMode.Right;
            PeekPopup.IsOpen = true;
        }

        // ---------- коротке повідомлення знизу ----------

        DispatcherTimer _toast; Action _toastAct;
        public string ToastShown => ToastPopup.IsOpen ? ToastText.Text : "";
        public void Toast(string text, string button = null, Action act = null)
        {
            ToastPopup.IsOpen = false; ToastText.Text = text; ToastBtn.Content = button; ToastBtn.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible; _toastAct = act;
            ToastBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            ToastPopup.HorizontalOffset = Math.Max(0, (Stage.ActualWidth - ToastBox.DesiredSize.Width) / 2); ToastPopup.VerticalOffset = Stage.ActualHeight - ToastBox.DesiredSize.Height - 8; ToastPopup.IsOpen = true;
            if (_toast == null) { _toast = new DispatcherTimer(); _toast.Tick += (s, e) => { if (ToastBox.IsMouseOver) return; _toast.Stop(); ToastPopup.IsOpen = false; }; }
            _toast.Stop(); _toast.Interval = TimeSpan.FromSeconds(button == null ? 3 : 6); _toast.Start();
        }
        void Toast_Click(object s, RoutedEventArgs e) { ToastPopup.IsOpen = false; _toastAct?.Invoke(); }
        internal void Copy(string text, string say)
        {
            for (int i = 0; i < 4; i++) try { Clipboard.SetText(text); if (say != null) Toast(say); return; } catch (Exception) { System.Threading.Thread.Sleep(30); }
            Toast("Не вдалося скопіювати. Спробуйте ще раз");
        }
    }
}
