// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно "Карта сети" для Linux. Содержание, раскладка и рисование - в общем Map.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using D = System.Drawing;

namespace KdgNetScanner
{
    class MapBoard : Control
    {
        public NetMap Map; public Device Picked; public double Scale = 1; public MapLook Colors = MapLook.Screen(); public Action Opened, Placed;
        MapGrip held; Point heldAt; bool moving;      // взятое мышью: карточка, рамка за заголовок или роутер; moving - уже тянут, а не щёлкнули
        public bool Holding { get { return held != null; } }
        /// <summary>Карту меняют посреди переноса: тянутое к новой карте не относится.</summary>
        public void Cancel() { held = null; moving = false; Cursor = Cursor.Default; if (grabbed != null) grabbed.Capture(null); grabbed = null; }
        IPointer grabbed;
        static readonly Cursor hand = new Cursor(StandardCursorType.SizeAll);
        protected override Size MeasureOverride(Size s) { return Map == null ? new Size() : new Size(Map.Size.Width * Scale, Map.Size.Height * Scale); }
        public override void Render(DrawingContext g)
        {
            D.Color b = Colors.Back; g.FillRectangle(new SolidColorBrush(Color.FromRgb(b.R, b.G, b.B)), new Rect(Bounds.Size)); if (Map == null) return;
            using (g.PushTransform(Matrix.CreateScale(Scale, Scale))) Map.Draw(new D.Graphics(g), Colors, Picked);
        }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e); if (Map == null) return; Point p = e.GetPosition(this); MapItem i = Map.Hit(new D.PointF((float)(p.X / Scale), (float)(p.Y / Scale)));
            Picked = i == null ? null : i.D; InvalidateVisual(); if (i != null && e.ClickCount == 2 && Opened != null) { Opened(); return; }
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            held = Map.Grip(new D.PointF((float)(p.X / Scale), (float)(p.Y / Scale))); heldAt = p; moving = false; if (held != null) { e.Pointer.Capture(this); grabbed = e.Pointer; }
        }
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e); if (Map == null) return; Point p = e.GetPosition(this);
            if (held == null) { MapGrip g = Map.Grip(new D.PointF((float)(p.X / Scale), (float)(p.Y / Scale))); Cursor = g != null && g.Item == null ? hand : Cursor.Default; return; }      // рамку за заголовок и роутер видно, что можно тащить
            if (!moving && Math.Abs(p.X - heldAt.X) <= 4 && Math.Abs(p.Y - heldAt.Y) <= 4) return;      // дрогнула рука при щелчке - это ещё не перенос
            moving = true; Cursor = hand; Map.Move(held, (float)((p.X - heldAt.X) / Scale), (float)((p.Y - heldAt.Y) / Scale)); heldAt = p; InvalidateVisual();
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e); if (held == null) return; MapGrip m = held; bool was = moving; held = null; moving = false; Cursor = Cursor.Default; e.Pointer.Capture(null); grabbed = null;
            if (was && Map != null) { Map.Keep(m); if (Placed != null) Placed(); }
        }
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); grabbed = null; if (held != null) { held = null; moving = false; Cursor = Cursor.Default; if (Placed != null) Placed(); } }      // мышь увели: тянутое возвращается на место

    }

    class MapWindow : Sub
    {
        readonly MapBoard board = new MapBoard { FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; readonly ToggleButtonRow tabs = new ToggleButtonRow("Общая", "Проводная", "Wi-Fi", "По портам свича"); readonly ScrollViewer view;
        readonly ComboBox how = new ComboBox { ItemsSource = new[] { "по видам устройств", "по местам" }, SelectedIndex = 0 }; readonly CheckBox off = new CheckBox { Content = "И те, что не в сети" };
        readonly ComboBox which = new ComboBox { IsVisible = false }; readonly Func<MapView, bool, bool, NetMap> make; readonly Func<List<Switch>> known; readonly Func<Switch, NetMap> sockets; readonly Func<Window, System.Threading.Tasks.Task<bool>> ask; readonly TextBlock word = new TextBlock { Text = "Собрать устройства" }; int was; bool busy; double zoom; readonly Button reset, plan;      // 0 - вся карта в окне

        public MapWindow(Window on, Func<MapView, bool, bool, NetMap> build, Action<Window, Device> edit, Func<List<Switch>> switches, Func<Switch, NetMap> ports, Func<Window, System.Threading.Tasks.Task<bool>> plug) : base(on, "Карта сети", 1150, 720)
        {
            make = build; known = switches; sockets = ports; ask = plug; view = new ScrollViewer { Content = board, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            Action name = async () => { if (board.Picked == null) await Ask.Say(this, "Сначала щёлкните на карте по устройству.\n\nМожно подписать, где оно стоит: \"2-й этаж\", \"гостиная\", \"бойлерная\"."); else edit(this, board.Picked); };
            reset = Act("Вернуть раскладку программы", () => { if (board.Map != null) board.Map.Forget(); Fresh(); });      // всегда доступна: на выключенной кнопке подсказка не видна, а из неё человек узнаёт, что значки можно тащить
            ToolTip.SetTip(reset, Lang.T("Значки, рамки (за заголовок) и роутер можно перетаскивать мышью, место запоминается для каждого вида карты. Эта кнопка возвращает раскладку программы."));
            board.Placed = Fresh;
            plan = Act("План помещения...", () => { });
            var pick = new MenuItem { Header = Lang.T("Выбрать картинку...") }; var big = new MenuItem { Header = Lang.T("Крупнее") }; var small = new MenuItem { Header = Lang.T("Мельче") }; var drop = new MenuItem { Header = Lang.T("Убрать план") };
            pick.Click += delegate { Pick(); }; big.Click += delegate { if (board.Map != null) { board.Map.Scale(1.2f); Fresh(); } }; small.Click += delegate { if (board.Map != null) { board.Map.Scale(1 / 1.2f); Fresh(); } }; drop.Click += delegate { if (board.Map != null) { board.Map.SetPlan(""); Fresh(); } };
            var menu = new ContextMenu { ItemsSource = new[] { pick, big, small, drop } }; menu.Opening += delegate { bool on = board.Map != null && board.Map.HasPlan; big.IsEnabled = small.IsEnabled = drop.IsEnabled = on; pick.IsEnabled = board.Map != null; };
            plan.ContextMenu = menu; plan.Click += delegate { menu.Open(plan); };
            ToolTip.SetTip(plan, Lang.T("Положить под карту план помещения (картинку или скан) и расставить значки по нему мышью. План свой у каждого вида карты."));
            board.Opened = name; tabs.Changed = Turn; which.SelectionChanged += delegate { Fresh(); }; how.SelectionChanged += delegate { Fresh(); }; off.IsCheckedChanged += delegate { Fresh(); }; view.SizeChanged += delegate { if (zoom == 0) Fit(); };
            var row = new WrapPanel { Margin = new Thickness(8, 5) };
            foreach (Control c in new Control[] { word, how, which, off, Act("Название и место...", name), Act("Свич...", async () => { if (await ask(this)) Ports(); else Fresh(); }), Act("-", () => Zoom(1 / 1.2)), Act("+", () => Zoom(1.2)), Act("По окну", () => { zoom = 0; Fit(); }), plan, reset, Act("Сохранить картинку...", Save) }) { c.Margin = new Thickness(3, 2); c.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(c); }
            var top = new Border { Background = new SolidColorBrush(Look.Panel), Child = tabs }; var foot = new Border { Background = new SolidColorBrush(Look.Panel), Child = row }; var dock = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(top); dock.Children.Add(foot); dock.Children.Add(view); Content = dock; tabs.Paint();
            view.PointerWheelChanged += (s, e) => { if (board.Holding) { e.Handled = true; return; } if (e.KeyModifiers == KeyModifiers.Control) { Zoom(e.Delta.Y > 0 ? 1.1 : 1 / 1.1); e.Handled = true; } }; Opened += delegate { Fresh(); };
        }
        /// <summary>Показать порты свича.</summary>
        public void Ports() { tabs.Go((int)MapView.Ports); }
        async void Turn()
        {
            if (tabs.Current == (int)MapView.Ports && known().Count == 0) { tabs.Current = was; tabs.Paint(); if (busy) return; busy = true; bool ok = await ask(this); busy = false; if (ok && known().Count > 0) Ports(); return; }
            was = tabs.Current; Fresh();
        }
        NetMap Make(int v) { if (v == (int)MapView.Ports) { List<Switch> l = known(); return sockets(l[Math.Max(0, Math.Min(l.Count - 1, which.SelectedIndex))]); } return make((MapView)v, how.SelectedIndex == 1, off.IsChecked == true); }
        /// <summary>Перечитать устройства: сканирование могло добавить новые, а человек - подписать место.</summary>
        public void Fresh()
        {
            if (board.Holding) board.Cancel();
            List<Switch> l = known(); if (l.Count == 0 && tabs.Current == (int)MapView.Ports) { tabs.Go(0); return; } bool p = tabs.Current == (int)MapView.Ports;
            if (which.ItemCount != l.Count) { which.ItemsSource = l.Select(SwitchPorts.Title).ToList(); which.SelectedIndex = l.Count > 0 ? 0 : -1; } word.IsVisible = how.IsVisible = off.IsVisible = !p; which.IsVisible = p && l.Count > 1;
            tabs.Counts(Make(0).Total, Make(1).Total, Make(2).Total); board.Map = Make(tabs.Current); Again();
        }
        /// <summary>Разложить заново: после переноса мышью рамки обнимают свои карточки, карта растёт.</summary>
        void Again() { if (board.Map == null) return; if (zoom == 0) Fit(); else { board.Map.Arrange(view.Bounds.Width / Math.Max(1, view.Bounds.Height)); Lay(); } }
        void Lay() { board.InvalidateMeasure(); board.InvalidateVisual(); }
        void Fit()
        {
            if (board.Map == null || view.Bounds.Width < 50) return; double w = view.Bounds.Width - 4, h = view.Bounds.Height - 4; board.Map.Arrange(w / h); board.Scale = Math.Min(1.5, Math.Min(w / board.Map.Size.Width, h / board.Map.Size.Height)); Lay();
        }
        void Zoom(double by) { if (board.Map == null) return; zoom = board.Scale = Math.Max(0.2, Math.Min(4, board.Scale * by)); Lay(); }

        async void Pick()
        {
            if (board.Map == null) return;
            IReadOnlyList<IStorageFile> l;
            try { l = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Lang.T("План помещения"), AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType(Lang.T("Картинки")) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif" } } } }); }
            catch (Exception ex) { await Ask.Say(this, Lang.T("Картинка не подошла:") + "\n" + ex.Message); return; }
            if (l == null || l.Count == 0 || board.Map == null) return; string path = l[0].TryGetLocalPath(); if (path == null) { await Ask.Say(this, Lang.T("Картинка не подошла:") + "\n" + Lang.T("Файл не найден.")); return; }
            string name, err = MapPlaces.Take(path, out name);
            if (err != "") { await Ask.Say(this, Lang.T("Картинка не подошла:") + "\n" + Lang.T(err)); return; }
            board.Map.SetPlan(name); Fresh();
        }
        async void Save()
        {
            NetMap m = Make(tabs.Current); m.Arrange(1.41); string n = "Карта сети " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".png";
            IStorageFile f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Lang.T("Сохранить картинку"), SuggestedFileName = Lang.T(n), DefaultExtension = "png", FileTypeChoices = new[] { FilePickerFileTypes.ImagePng } }); if (f == null) return;
            try { using (Stream s = await f.OpenWriteAsync()) Picture(m, s); } catch (Exception ex) { await Ask.Say(this, "Не сохранилось:\n" + ex.Message); }
        }
        /// <summary>Картинка вдвое крупнее экрана, всегда на светлом фоне.</summary>
        static void Picture(NetMap m, Stream s)
        {
            double k = Math.Min(2, Math.Sqrt(40000000.0 / Math.Max(1, m.Size.Width * m.Size.Height)));      // не больше 40 млн точек: карта с большим планом не съест память
            var one = new MapBoard { FlowDirection = FlowDirection.LeftToRight, Map = m, Scale = k, Colors = new MapLook() }; var size = new Size(m.Size.Width * k, m.Size.Height * k); one.Measure(size); one.Arrange(new Rect(size));
            using (var b = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height))) { b.Render(one); b.Save(s); }
        }
    }
}
