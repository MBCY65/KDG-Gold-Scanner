// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно "Сообщить об ошибке или пожелании" для Linux. Автоматические отчёты о сбоях включаются по желанию. Отправка и очистка от личного - в общем Feedback.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace KdgNetScanner
{
    public static partial class Feedback
    {
        /// <summary>Сведения о программе и системе. Ничего о сети, устройствах и человеке.</summary>
        public static string About(double k)
        {
            string os = "Linux"; try { string l = File.ReadLines("/etc/os-release").FirstOrDefault(x => x.StartsWith("PRETTY_NAME=")); if (l != null) os = l.Substring(12).Trim('"'); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return App.Title + " " + App.Version + " для Linux\n" + os + ", ядро " + Environment.OSVersion.Version + ", " + RuntimeInformation.OSArchitecture + ", язык " + System.Globalization.CultureInfo.CurrentUICulture.Name + "\nОболочка: " + (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "неизвестна") + ", " + (Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "?") + ", масштаб экрана " + (int)Math.Round(k * 100) + "%";
        }

        static readonly HashSet<string> told = new HashSet<string>(); static bool open;
        /// <summary>Сбой в окне: программа работает дальше и предлагает сообщить. Об одном и том же сбое - один раз за запуск.</summary>
        public static void Watch(Window main, Func<bool> auto, Action<bool> change)
        {
            Dispatcher.UIThread.UnhandledException += (s, e) =>
            {
                string t = Describe(e.Exception); Console.Error.WriteLine(t); e.Handled = true; if (open || !told.Add(t)) return; open = true;
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        if (auto() && App.Feedback != "")
                        {
                            string details = About(main.RenderScaling) + "\n\n" + t;
                            string body = Body("crash", "", "", details, Array.Empty<KeyValuePair<string, byte[]>>());
                            await System.Threading.Tasks.Task.Run(() => Send(App.Feedback, body));
                        }
                        else await new ReportWindow(main, t, change).ShowDialog(main);
                    }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                    finally { open = false; }
                });
            };
        }
    }

    /// <summary>Картинка к сообщению. Перерисована заново: скрытых сведений из файла (место съёмки, автор) в ней не остаётся.</summary>
    class Photo : IDisposable
    {
        public Action Changed = delegate { };      // картинку перерисовали: показать новую там, где видна прежняя
        public void Dispose() { Changed = delegate { }; Image.Dispose(); from.Dispose(); }
        public const int Most = 5; const int Side = 2560, Heavy = 900 * 1024; public Bitmap Image; public byte[] Data; readonly Bitmap from; public readonly List<Rect> Hidden = new List<Rect>();      // закрашенное - в долях картинки
        public Photo(Bitmap b) { from = b; Draw(); }
        public void Draw()
        {
            double side = Side;
            for (int i = 0; i < 6; i++, side *= 0.75)
            {
                double r = Math.Min(1, side / Math.Max(from.PixelSize.Width, from.PixelSize.Height)); var size = new PixelSize(Math.Max(1, (int)(from.PixelSize.Width * r)), Math.Max(1, (int)(from.PixelSize.Height * r))); var t = new RenderTargetBitmap(size, new Vector(96, 96));
                using (DrawingContext g = t.CreateDrawingContext()) { var full = new Rect(0, 0, size.Width, size.Height); g.FillRectangle(Brushes.White, full); g.DrawImage(from, new Rect(from.Size), full); foreach (Rect h in Hidden) g.FillRectangle(Brushes.Black, new Rect(h.X * size.Width, h.Y * size.Height, h.Width * size.Width, h.Height * size.Height)); }
                using (var m = new MemoryStream()) { t.Save(m); Data = m.ToArray(); }
                if (Data.Length > Heavy && i < 5) { t.Dispose(); continue; }      // тяжёлая: пробуем меньше
                Bitmap was = Image; Image = t; Changed(); if (was != null) Dispatcher.UIThread.Post(was.Dispose, DispatcherPriority.Background); return;      // прежнюю убираем, когда окно уже нарисовало новую
            }
        }
        /// <summary>null, если это не картинка или она слишком большая.</summary>
        public static Photo Load(string file)
        {
            try { if (new FileInfo(file).Length > 40 * 1024 * 1024) return null; using (Stream s = File.OpenRead(file)) { var b = Bitmap.DecodeToWidth(s, 2560); return new Photo(b); } }
            catch (Exception ex) { if (ex is OutOfMemoryException) throw; return null; }      // чем именно файл не понравился, человеку не важно
        }
    }

    /// <summary>Картинка крупно. Лишнее (имена, адреса) закрашивается мышью.</summary>
    class PhotoWindow : Sub
    {
        public bool Removed;
        class View : Control
        {
            public Photo Of; Point a, b; bool drag;
            Rect Fit() { double r = Math.Min(1, Math.Min(Bounds.Width / Of.Image.Size.Width, Bounds.Height / Of.Image.Size.Height)), w = Of.Image.Size.Width * r, h = Of.Image.Size.Height * r; return new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h); }
            public override void Render(DrawingContext g) { g.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); g.DrawImage(Of.Image, new Rect(Of.Image.Size), Fit()); if (drag) g.FillRectangle(new SolidColorBrush(Colors.Black, 0.6), new Rect(a, b).Normalize()); }
            protected override void OnPointerPressed(PointerPressedEventArgs e) { a = b = e.GetPosition(this); drag = true; e.Pointer.Capture(this); }
            protected override void OnPointerMoved(PointerEventArgs e) { if (drag) { b = e.GetPosition(this); InvalidateVisual(); } }
            protected override void OnPointerReleased(PointerReleasedEventArgs e)
            {
                if (!drag) return; drag = false; e.Pointer.Capture(null); Rect f = Fit(), q = new Rect(a, e.GetPosition(this)).Normalize().Intersect(f); if (q.Width >= 3 && q.Height >= 3) { Of.Hidden.Add(new Rect((q.X - f.X) / f.Width, (q.Y - f.Y) / f.Height, q.Width / f.Width, q.Height / f.Height)); Of.Draw(); } InvalidateVisual();
            }
        }
        public PhotoWindow(Window on, Photo p) : base(on, "Картинка к сообщению", 980, 640)
        {
            var v = new View { Of = p, Cursor = new Cursor(StandardCursorType.Cross) }; var top = new TextBlock { Text = "Чтобы скрыть имена или адреса, выделите их мышью: нажмите в одном углу и протяните до противоположного. Прямоугольник закрасится чёрным.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right, Children = { Act("Не прикладывать", () => { Removed = true; Close(); }), Act("Убрать закраску", () => { p.Hidden.Clear(); p.Draw(); v.InvalidateVisual(); }), Act("Готово", Close) } };
            var d = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(row, Dock.Bottom); d.Children.Add(top); d.Children.Add(row); d.Children.Add(v); Content = d;
        }
    }

    class ReportWindow : Sub
    {
        readonly RadioButton bug = new RadioButton { Content = "Сообщить об ошибке", IsChecked = true, GroupName = "kind" }, wish = new RadioButton { Content = "Высказать пожелание", GroupName = "kind" };
        readonly TextBox text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 120, MaxLength = 20000 }, info = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90, MaxLength = 100000 }, mail = new TextBox { MaxLength = 200, MinWidth = 300 };
        readonly CheckBox add = new CheckBox { Content = "Приложить сведения о программе. Лишнее здесь можно стереть:", IsChecked = true }; readonly TextBlock ask = new TextBlock { TextWrapping = TextWrapping.Wrap }, state = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 34 };
        readonly Button send, copy, close, file, snap; readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; readonly List<Photo> pics = new List<Photo>(); readonly string crash; readonly Window main; bool busy, done;

        public ReportWindow(Window on, string crashed, Action<bool> change = null) : base(on, crashed == null ? "Обратная связь" : App.Title + ": произошла ошибка", 640, 100)
        {
            main = on; crash = crashed ?? ""; Height = double.NaN; SizeToContent = SizeToContent.Height; CanResize = false;
            send = Act("Отправить", Send); copy = Act("Скопировать", async () => { if (Clipboard == null) return; await Clipboard.SetTextAsync(App.Title + " " + App.Version + "\n\n" + ((text.Text ?? "").Trim() + (add.IsChecked == true ? "\n\n---\n" + info.Text : "")).Trim()); state.Text = "Скопировано."; }); close = Act("Закрыть", Close); file = Act("Добавить картинку...", Pick); snap = Act("Снять окно сканера", Snap);
            var box = new StackPanel { Margin = new Thickness(16, 12), Spacing = 8 }; if (crash == "") box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { bug, wish } });
            box.Children.Add(ask); box.Children.Add(text); box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { file, snap, new TextBlock { Text = "или вставьте снимок: Ctrl+V", VerticalAlignment = VerticalAlignment.Center } } }); box.Children.Add(row); box.Children.Add(add); box.Children.Add(info);
            if (change != null)
            {
                var always = new CheckBox { Content = "Дальше отправлять отчёты о сбоях автоматически, без этого окна" };
                box.Children.Add(always);
                Closed += delegate { if (done && always.IsChecked == true) change(true); };
            }
            box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Ваша почта, если нужен ответ:", VerticalAlignment = VerticalAlignment.Center }, mail } }); box.Children.Add(state); box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { send, copy, close } }); Content = box;
            info.Text = Words.Each(Feedback.About(on.RenderScaling)) + (crash == "" ? "" : "\n\n" + crash); bug.IsCheckedChanged += delegate { Prompt(); }; text.TextChanged += delegate { Ready(); }; add.IsCheckedChanged += delegate { Ready(); };
            Closing += (s, e) => { if (busy) e.Cancel = true; }; Closed += delegate { row.Children.Clear(); foreach (Photo p in pics) p.Dispose(); }; AddHandler(KeyDownEvent, (s, e) => { if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control && !busy && !done) Paste(); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            Prompt(); Ready(); Opened += delegate { Dispatcher.UIThread.Post(() => text.Focus(), DispatcherPriority.Background); };
        }
        void Prompt()
        {
            ask.Text = crash != "" ? "В программе произошла ошибка, это наша вина. Помогите её исправить: напишите, что вы делали перед этим. Если программа ведёт себя странно, закройте её и откройте снова." : bug.IsChecked == true ? "Что вы делали, что случилось и что должно было быть?" : "Чего не хватает или что сделать удобнее?";
            state.Text = "Уйдёт только то, что видно в этом окне, и номер версии программы. Только когда вы нажмёте \"Отправить\".";
        }
        void Ready()
        {
            bool free = !busy && !done; copy.IsEnabled = !busy && ((text.Text ?? "").Trim() != "" || crash != "" && add.IsChecked == true); send.IsEnabled = free && (copy.IsEnabled || pics.Count > 0); file.IsEnabled = snap.IsEnabled = free && pics.Count < Photo.Most; close.IsEnabled = !busy;
            text.IsEnabled = mail.IsEnabled = add.IsEnabled = bug.IsEnabled = wish.IsEnabled = free; info.IsEnabled = free && add.IsChecked == true;
        }
        async void Pick()
        {
            IReadOnlyList<IStorageFile> l = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Lang.T("Картинки к сообщению"), AllowMultiple = true, FileTypeFilter = new[] { new FilePickerFileType(Lang.T("Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.gif").Split('|')[0]) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp" } } } });
            string bad = ""; foreach (IStorageFile f in l) { if (pics.Count >= Photo.Most) break; string path = f.Path.IsAbsoluteUri && f.Path.IsFile ? f.Path.LocalPath : null; Photo p = path == null ? null : Photo.Load(path); if (p == null) bad = f.Name; else Add(p); } if (bad != "") state.Text = "Это не картинка, или она слишком большая: " + bad;
        }
        async void Paste() { if (Clipboard == null) return; try { Bitmap b = await Clipboard.TryGetBitmapAsync(); if (b != null) Add(new Photo(b)); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); } }
        /// <summary>Рисует само окно, поэтому чужие окна поверх в снимок не попадают.</summary>
        void Snap()
        {
            double k = main.RenderScaling; var b = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)(main.ClientSize.Width * k)), Math.Max(1, (int)(main.ClientSize.Height * k))), new Vector(96 * k, 96 * k)); b.Render(main); Add(new Photo(b)); state.Text = "На снимке видны названия и адреса ваших устройств. Щёлкните по картинке, чтобы закрасить лишнее.";
        }
        void Add(Photo p)
        {
            if (pics.Count >= Photo.Most) { p.Dispose(); state.Text = "Можно приложить не больше пяти картинок."; return; } pics.Add(p); var i = new Image { Source = p.Image, Width = 100, Height = 60, Stretch = Stretch.Uniform }; p.Changed = () => i.Source = p.Image; var b = new Border { Child = i, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Look.Line), Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent };
            ToolTip.SetTip(b, "Щёлкните, чтобы посмотреть крупно, закрасить лишнее или убрать"); b.PointerReleased += delegate { Dispatcher.UIThread.Post(async () => { if (busy || done) return; var w = new PhotoWindow(this, p); await w.ShowDialog(this); if (w.Removed) { pics.Remove(p); row.Children.Remove(b); i.Source = null; p.Dispose(); Ready(); } else i.Source = p.Image; }); }; row.Children.Add(b); Ready();
        }
        void Send()
        {
            string body = Feedback.Body(crash != "" ? "crash" : bug.IsChecked == true ? "bug" : "wish", text.Text ?? "", mail.Text ?? "", add.IsChecked == true ? info.Text ?? "" : "", pics.Select(p => new KeyValuePair<string, byte[]>("png", p.Data))); busy = true; Ready(); state.Text = "Отправляю...";
            new Thread(() =>
            {
                string err = Feedback.Send(App.Feedback, body);
                Dispatcher.UIThread.Post(() => { busy = false; done = err == ""; Ready(); state.Text = done ? "Спасибо! Сообщение получено." + ((mail.Text ?? "").Trim() == "" ? "" : " Если понадобится, мы ответим вам на почту.") : err + " Текст остался в окне, можно отправить ещё раз."; });
            }) { IsBackground = true, Name = "feedback" }.Start();
        }
    }
}
