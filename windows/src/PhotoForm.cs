// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Марка и модель по фото наклейки: крупный снимок с рамкой (PhotoLook) и окно на несколько снимков (PhotoForm).
// Прочитанное - только подсказка в полях. Сохраняет человек; снимки остаются в памяти окна и стираются вместе с ним
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Общее для обоих окон: тексты, выбор файлов, чтение в фоне по одному снимку.</summary>
    static class PhotoJob
    {
        // Текст согласован с Тимом 28.12.2026, вторая редакция
        internal const string About = "Текст на фото распознаёт сама Windows на вашем компьютере, интернет для этого не нужен. Сканер берёт из фото только готовый результат: буквы и цифры, которыми обозначены марка и модель. Вы можете их исправить.";
        internal const string Stays = "Сама фотография никуда не уходит, после распознавания её можно удалить. Мы не видим ни снимка, ни того, кто, где и когда его сделал.";
        internal const string Goes = "В общую базу уходит только текст, и только если вы сами нажмёте \"Отправить\". Перед этим сканер покажет всё, что будет отправлено.";
        internal const string How = "Снимайте только марку и номер модели (строка Model или M/N), остальное обрежьте: наклейка ровно, крупно и без бликов.";
        internal const string Lost = "Модель не прочитана. Посмотрите на снимок и впишите её сами.";
        internal const string Cannot = "Эта Windows не умеет читать текст с фотографий. Посмотрите на снимок и впишите модель сами.";

        static readonly object one = new object();
        internal static string[] Choose(IWin32Window owner, bool many)
        {
            using (var d = new OpenFileDialog { Filter = Lang.T("Фотографии|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.heic;*.heif"), Multiselect = many, Title = Lang.T("Фото наклейки") }) return d.ShowDialog(owner) == DialogResult.OK ? d.FileNames : new string[0];
        }
        /// <summary>Прочитать снимок в фоне и вернуться в окно. Снимок копируем: окно может закрыться раньше.</summary>
        internal static void Start(Control form, Bitmap photo, string brand, List<string[]> known, Func<bool> stop, Action<PhotoText> done)
        {
            var copy = (Bitmap)photo.Clone();
            new Thread(() =>
            {
                PhotoText t = null;
                using (copy) lock (one) if (!stop()) try { t = PhotoRead.Read(copy, brand, known, stop); } catch (Exception) { t = new PhotoText(); }      // не прочиталось - человек впишет сам
                if (t == null || stop()) return;
                try { form.BeginInvoke(new Action(delegate { if (!form.IsDisposed && !stop()) done(t); })); } catch (InvalidOperationException) { }      // окно уже закрыли
            }) { IsBackground = true, Name = "photo" }.Start();
        }
        /// <summary>Кусок снимка вокруг найденной строки, чтобы сверить глазами. Строка не найдена - весь снимок.</summary>
        internal static Bitmap Around(Bitmap upright, PhotoText t, int side)
        {
            var all = new Rectangle(0, 0, upright.Width, upright.Height); if (t.Found.Line < 0 || t.Found.Line >= t.Lines.Count) return PhotoRead.Copy(upright, all, side);
            RectangleF r = t.Lines[t.Found.Line].Box; r.Inflate(Math.Max(r.Height, r.Width * 0.12f), r.Height * 1.2f); Rectangle c = Rectangle.Intersect(Rectangle.Round(r), all);
            return PhotoRead.Copy(upright, c.Width < 8 || c.Height < 8 ? all : c, side);
        }
        /// <summary>Нехватка памяти: GDI+ сообщает о ней и как ArgumentException, и как ExternalException.</summary>
        internal static bool Lack(Exception e) { return e is OutOfMemoryException || e is ArgumentException || e is System.Runtime.InteropServices.ExternalException; }
        internal static string Say(PhotoFound f)
        {
            if (f.Score == 0) return Lang.T(Lost);
            if (f.Read != "") return Lang.F("Прочитано {0}, подставлена известная модель {1}. Сверьте со снимком.", f.Read, f.Model);
            return Lang.T("Прочитано с фото. Сверьте со снимком: похожие буквы и цифры легко перепутать.");
        }
    }

    /// <summary>Один снимок крупно: рамка мышью, поворот, марка и модель под снимком.</summary>
    public class PhotoLook : Form
    {
        class View : Panel { public View() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); } }
        readonly View area = new View { Name = "view", Dock = DockStyle.Fill, Cursor = Cursors.Cross };
        readonly ComboBox brand = new ComboBox { Name = "brand", AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems, MaxLength = 40, AccessibleName = "Марка" };
        readonly TextBox model = new TextBox { Name = "model", MaxLength = 60, AccessibleName = "Модель" };
        readonly Label note = new Label { Name = "note", UseMnemonic = false };
        readonly Bitmap whole; readonly List<string[]> known; Bitmap now; volatile int era; int edits, mark, turned; readonly System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer { Interval = 300 }; Point a, b; bool drag, filling, typedModel, typedBrand, reading, framedNow;
        public string Brand { get { return brand.Text.Trim(); } }
        public string Model { get { return model.Text.Trim(); } }
        /// <summary>То, что сейчас на экране: кусок снимка для окна со списком. Забирает вызывающий.</summary>
        public Bitmap Piece() { return (Bitmap)now.Clone(); }

        /// <summary>На сколько повернули снимок от того, каким он был при открытии окна. Changed - снимок повернули или обвели.</summary>
        public int TurnedBy { get { return turned; } }
        public bool Changed { get; private set; }
        /// <summary>Модель правил человек, даже если в итоге стёр.</summary>
        public bool Edited { get { return edits > 0; } }

        /// <summary>photo переходит к окну, оно его и освободит. brand0 и model0 - что уже вписано; read=false - снимок уже читали.</summary>
        public PhotoLook(Bitmap photo, string brand0, string model0, IEnumerable<string> brands, List<string[]> models, Font font, float k, bool read)
        {
            now = (Bitmap)photo.Clone(); whole = photo; known = models; Func<int, int> z = v => (int)(v * k); Rectangle scr = Screen.FromPoint(Cursor.Position).WorkingArea;
            Text = "Марка и модель по фото"; Font = font; ShowIcon = ShowInTaskbar = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; MinimumSize = new Size(z(640), z(460)); ClientSize = new Size(Math.Min(z(900), scr.Width * 8 / 10), Math.Min(z(680), scr.Height * 8 / 10));
            var top = new Label { Name = "about", Dock = DockStyle.Top, Height = z(82), Padding = new Padding(z(10), z(8), z(10), 0), UseMnemonic = false, Text = PhotoJob.About + " " + PhotoJob.Stays };
            top.Text = Lang.T(PhotoJob.About) + " " + Lang.T(PhotoJob.Stays);
            var low = new Panel { Dock = DockStyle.Bottom, Height = z(136) };
            low.Controls.Add(new Label { Text = "Обведите мышью марку и модель, и сканер прочитает только это место.", Left = z(10), Top = z(2), Width = z(616), Height = z(31), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false });
            low.Controls.Add(new Label { Text = "Марка:", Left = z(10), Top = z(37), AutoSize = true }); brand.SetBounds(z(70), z(34), z(170), z(23));
            low.Controls.Add(new Label { Text = "Модель:", Left = z(256), Top = z(37), AutoSize = true }); model.SetBounds(z(320), z(34), z(230), z(23));
            note.SetBounds(z(10), z(64), z(610), z(32));
            var turn = new Button { Name = "turn", Text = "Повернуть", AutoSize = true, Left = z(10), Top = z(100) }; var full = new Button { Name = "full", Text = "Весь снимок", AutoSize = true, Left = z(120), Top = z(100) };
            var ok = new Button { Name = "ok", Text = "Взять", Width = z(100), Height = z(27), DialogResult = DialogResult.OK }; var no = new Button { Name = "no", Text = "Отмена", Width = z(100), Height = z(27), DialogResult = DialogResult.Cancel };
            low.Controls.AddRange(new Control[] { brand, model, note, turn, full, ok, no });
            low.Layout += delegate { no.Location = new Point(low.ClientSize.Width - z(110), z(100)); ok.Location = new Point(no.Left - z(106), z(100)); };
            Controls.Add(area); Controls.Add(top); Controls.Add(low); AcceptButton = ok; CancelButton = no;
            brand.Items.AddRange(brands.ToArray()); filling = true; brand.Text = brand0; model.Text = model0; filling = false; typedBrand = brand0 != ""; typedModel = model0 != "";
            brand.TextChanged += delegate { if (!filling) typedBrand = brand.Text != ""; }; model.TextChanged += delegate { if (!filling) { typedModel = model.Text != ""; edits++; } };
            turn.Click += delegate { era++; Safe(() => { Put(PhotoRead.Turned(now, 90)); Turn(90); Changed = true; }); if (reading) { wait.Stop(); wait.Start(); } };      // прежнее чтение относилось к снимку до поворота; повороты подряд - одно чтение
            wait.Tick += delegate { wait.Stop(); Read(framedNow); };
            full.Click += delegate { wait.Stop(); era++; Safe(() => { Put(PhotoRead.Turned(whole, turned)); mark = edits; Read(false); }); };
            area.Paint += (s, e) =>
            {
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic; e.Graphics.DrawImage(now, Fit());
                if (drag) { Rectangle r = Box(a, b); using (var p = new Pen(Color.White, 3 * k)) e.Graphics.DrawRectangle(p, r); using (var p = new Pen(Color.FromArgb(0, 120, 215), k)) e.Graphics.DrawRectangle(p, r); }
            };
            area.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { a = b = e.Location; drag = true; } };
            area.MouseMove += (s, e) => { if (drag) { b = e.Location; area.Invalidate(); } };
            area.MouseUp += (s, e) => { if (!drag) return; drag = false; b = e.Location; area.Invalidate(); Cut(Box(a, b)); };
            FormClosed += delegate { era = -1; }; Theme.Apply(this);
            Shown += delegate { model.Focus(); if (read) Read(false); else note.Text = PhotoRead.Can ? "" : Lang.T(PhotoJob.Cannot); };
        }
        protected override void Dispose(bool all) { if (all) { era = -1; wait.Dispose(); now.Dispose(); whole.Dispose(); } base.Dispose(all); }
        static Rectangle Box(Point p, Point q) { return Rectangle.FromLTRB(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Max(p.X, q.X), Math.Max(p.Y, q.Y)); }
        RectangleF Fit()
        {
            float r = Math.Min(area.ClientSize.Width / (float)now.Width, area.ClientSize.Height / (float)now.Height); float w = now.Width * r, h = now.Height * r;
            return new RectangleF((area.ClientSize.Width - w) / 2, (area.ClientSize.Height - h) / 2, w, h);
        }
        void Turn(int by) { turned = (turned + by) % 360; }
        /// <summary>Не хватило памяти на снимок - окно остаётся, модель можно вписать.</summary>
        void Safe(Action a) { try { a(); } catch (Exception e) { if (!PhotoJob.Lack(e)) throw; reading = false; note.Text = PhotoJob.Say(new PhotoFound()); } }
        void Put(Bitmap n) { now.Dispose(); now = n; area.Invalidate(); }
        void Cut(Rectangle r)
        {
            RectangleF f = Fit(); float q = now.Width / f.Width;
            Rectangle c = Rectangle.Intersect(new Rectangle((int)((r.X - f.X) * q), (int)((r.Y - f.Y) * q), (int)(r.Width * q), (int)(r.Height * q)), new Rectangle(0, 0, now.Width, now.Height));
            if (c.Width < 12 || c.Height < 8) return;      // просто щелчок
            wait.Stop(); Safe(() => { Put(PhotoRead.Copy(now, c)); Changed = true; mark = edits; Read(true); });
        }
        /// <summary>framed - человек сам обвёл место: прочитанное заменяет и то, что вписано. Иначе вписанное не трогаем.</summary>
        void Read(bool framed)
        {
            int mine = ++era; if (!PhotoRead.Can) { note.Text = Lang.T(PhotoJob.Cannot); return; }
            note.Text = Lang.T("Читаю..."); reading = true; framedNow = framed;
            Safe(() => PhotoJob.Start(this, now, typedBrand ? Brand : "", known, () => era != mine, t =>
            {
                reading = false; if (t.Turn != 0) Safe(() => { Put(PhotoRead.Turned(now, t.Turn)); Turn(t.Turn); Changed = true; });
                filling = true;
                if (t.Found.Brand != "" && !typedBrand) brand.Text = t.Found.Brand;
                bool put = t.Found.Model != "" && edits == mark && (framed || !typedModel);      // вписанное или стёртое, пока читали, не трогаем (Джон 292, 295)
                if (put) { model.Text = t.Found.Model; typedModel = false; }
                filling = false; note.Text = t.Found.Score == 0 || put ? PhotoJob.Say(t.Found) : "";
            }));
        }
    }

    /// <summary>Пример наклейки: обведено то, что нужно, остальное бледное.</summary>
    class Sample : Control
    {
        readonly float k; public Sample(float k) { this.k = k; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true); TabStop = false; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; Func<float, float> z = v => v * k;
            using (var paper = new SolidBrush(Color.FromArgb(250, 250, 247))) g.FillRectangle(paper, z(1), z(1), z(210), z(150)); using (var edge = new Pen(Color.FromArgb(170, 170, 165))) g.DrawRectangle(edge, z(1), z(1), z(210), z(150));
            using (var big = new Font("Arial", z(17), FontStyle.Bold, GraphicsUnit.Pixel)) using (var mid = new Font("Arial", z(14), FontStyle.Bold, GraphicsUnit.Pixel)) using (var small = new Font("Arial", z(10), GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Color.FromArgb(25, 25, 25))) using (var pale = new SolidBrush(Color.FromArgb(185, 185, 180)))
            {
                g.DrawString("BRAND", big, ink, z(14), z(14)); g.DrawString("Model: AB-1234", mid, ink, z(14), z(38));
                g.DrawString("Input: 12V 1A", small, pale, z(14), z(76)); g.DrawString("S/N: 0000000000", small, pale, z(14), z(92)); g.DrawString("MAC: 00-00-00-00-00-00", small, pale, z(14), z(108));
                for (int i = 0; i < 44; i++) if (i * 7 % 5 != 0) g.FillRectangle(pale, z(14 + i * 4), z(126), z(1 + i % 3), z(18));
                using (var p = new Pen(Color.FromArgb(0, 150, 60), z(2.5f))) g.DrawRectangle(p, z(8), z(8), z(150), z(54));
                TextRenderer.DrawText(g, Lang.T("Нужно только то, что в зелёной рамке"), Font, new Rectangle(0, (int)z(153), Width, (int)z(35)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>Что человек решил о снимке.</summary>
    class PhotoAnswer { public Device D; public string What, Brand, Model; }

    /// <summary>Несколько снимков сразу: у каждого устройство, вид, марка и модель, одно "Сохранить" на всех.</summary>
    class PhotoForm : Form
    {
        class Choice { public Device D; public string Text; public override string ToString() { return Text; } }
        /// <summary>Data - снимок, сжатый в памяти; BrandFrom: 0 - пусто, 1 - от устройства, 2 - с фото, 3 - вписал человек. Held - снимок открыт крупно: прочитанное подождёт в Later. Fixed - человек сам повернул или обвёл.</summary>
        class Row { public string File; public byte[] Data; public int Turn, BrandFrom; public PictureBox Pic; public Panel Box; public ComboBox Dev, What, Brand; public TextBox Model; public Label Note; public volatile bool Gone; public bool Typed, Filling, KindSet, Done, Fixed, Held; public Action Later; public string Agreed; }
        internal const int Most = 20;
        readonly FlowLayoutPanel list = new FlowLayoutPanel { Name = "list", Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, AllowDrop = true };
        readonly Label state = new Label { Name = "state", UseMnemonic = false }; readonly Button save = new Button { Name = "save", Text = "Сохранить", Enabled = false }, add = new Button { Name = "add", Text = "Загрузить фото...", AutoSize = true };
        readonly List<Row> rows = new List<Row>(); readonly List<Device> devices; readonly List<string[]> known; readonly string[] brands; readonly Func<List<PhotoAnswer>, List<PhotoAnswer>> store; readonly float k; volatile bool closed; readonly Queue<Row> line = new Queue<Row>(); readonly List<Bitmap> loose = new List<Bitmap>(); bool busy;
        int z(int v) { return (int)(v * k); }

        public PhotoForm(List<Device> devices, List<string[]> known, IEnumerable<string> brands, Func<List<PhotoAnswer>, List<PhotoAnswer>> store, Font font, float k)
        {
            this.devices = devices; this.known = known; this.brands = brands.ToArray(); this.store = store; this.k = k; Font = font;
            Text = "Марка и модель по фото"; ShowIcon = ShowInTaskbar = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; Rectangle scr = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(z(780), Math.Min(z(620), scr.Height * 8 / 10)); MinimumSize = new Size(z(796), z(420)); MaximumSize = new Size(z(796), 0x7FFF);
            var top = new Panel { Dock = DockStyle.Top, Height = z(200) };
            top.Controls.Add(new Label { Name = "how", Text = PhotoJob.How, Left = z(12), Top = z(8), Width = z(530), Height = z(34), Font = new Font(font, FontStyle.Bold), UseMnemonic = false });
            int y = 44; foreach (string t in new[] { PhotoJob.About, PhotoJob.Stays, PhotoJob.Goes }) { top.Controls.Add(new Label { Text = t, Left = z(12), Top = z(y), Width = z(530), Height = z(50), UseMnemonic = false }); y += 51; }
            top.Controls.Add(new Sample(k) { Name = "sample", Left = z(554), Top = z(10), Width = z(214), Height = z(188), AccessibleName = "Пример: на снимке нужны только марка и модель" });
            var low = new Panel { Dock = DockStyle.Bottom, Height = z(48) }; add.Location = new Point(z(12), z(11)); state.SetBounds(z(160), z(8), z(400), z(34)); save.SetBounds(z(566), z(11), z(100), z(27));
            var no = new Button { Name = "no", Text = "Закрыть", Left = z(672), Top = z(11), Width = z(96), Height = z(27), DialogResult = DialogResult.Cancel }; low.Controls.AddRange(new Control[] { add, state, save, no }); CancelButton = no;
            Controls.Add(list); Controls.Add(top); Controls.Add(low);
            add.Click += delegate { Files(PhotoJob.Choose(this, true)); }; save.Click += delegate { Save(); };
            list.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }; list.DragDrop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) Files(f); };
            low.Layout += delegate { state.Left = add.Right + z(8); state.Width = save.Left - z(6) - state.Left; };
            FormClosed += delegate { closed = true; }; Disposed += delegate { foreach (Row r in rows) Drop(r); lock (loose) { foreach (Bitmap b in loose) b.Dispose(); loose.Clear(); } };
            Theme.Apply(this); state.Text = Lang.T(PhotoRead.Can ? "Можно выбрать сразу несколько снимков или перетащить их сюда." : PhotoJob.Cannot);
            Shown += delegate { add.Focus(); };
        }
        static void Drop(Row r) { r.Gone = true; r.Data = null; if (r.Pic.Image != null) { Image i = r.Pic.Image; r.Pic.Image = null; i.Dispose(); } }

        internal void Files(string[] names)
        {
            int over = 0; if (names.Length == 0) return;
            foreach (string n in names) if (rows.Count >= Most) over++; else Add(n);
            state.Text = over > 0 ? Lang.F("За один раз можно взять не больше {0} снимков.", Most) : "";
        }
        /// <summary>Открываем и читаем по одному в фоне: окно не ждёт, и в памяти целиком только один снимок.</summary>
        void Work()
        {
            while (true)
            {
                Row r; lock (line) { if (closed || line.Count == 0) { busy = false; return; } r = line.Dequeue(); }
                Row q = r; Func<bool> stop = () => closed || q.Gone; if (stop()) continue; bool ready = false;
                Action bad = () => { if (q.Gone) return; string why = Lang.F("Этот файл не открылся как фотография: {0}", Path.GetFileName(q.File)); if (q.Typed || q.KindSet || q.BrandFrom == 3 || Chosen(q) != null) { q.Note.Text = why; return; }      /* человек уже начал заполнять - строку не убираем */ state.Text = why; Remove(q); };
                try
                {
                    Bitmap b = PhotoRead.Open(r.File); if (b == null) { Ui(bad); continue; }
                    using (b)
                    {
                        if (stop()) continue; byte[] data = PhotoRead.Pack(b); Bitmap small = PhotoRead.Copy(b, new Rectangle(0, 0, b.Width, b.Height), z(500)); ready = true; Ui(() => { if (q.Gone) small.Dispose(); else { q.Data = data; Show(q, small); } }, small);
                        if (!PhotoRead.Can) { Ui(() => { if (!q.Gone) q.Note.Text = Lang.T(PhotoJob.Cannot); }); continue; }
                        PhotoText t = PhotoRead.Read(b, "", known, stop); if (stop()) continue;
                        Bitmap piece; using (Bitmap up = PhotoRead.Turned(b, t.Turn)) piece = PhotoJob.Around(up, t, z(500));
                        Ui(() => { if (q.Gone) piece.Dispose(); else if (q.Held) { lock (loose) loose.Add(piece); q.Later = () => { lock (loose) loose.Remove(piece); Ready(q, t, piece); }; } else Ready(q, t, piece); }, piece);
                    }
                }
                catch (Exception ex) { if (ex is ThreadAbortException) throw; if (!ready) Ui(bad); else Ui(() => { if (!q.Gone && !q.Done) q.Note.Text = Lang.T(Unread); }); }      // не хватило памяти или снимок испорчен
            }
        }
        /// <summary>Выполнить в окне. Окно уже закрыли - картинку освобождаем здесь же.</summary>
        void Ui(Action a, Bitmap owned = null)
        {
            if (owned != null) lock (loose) loose.Add(owned);
            try { BeginInvoke(new Action(delegate { if (owned != null) lock (loose) loose.Remove(owned); if (!IsDisposed && !closed) a(); else if (owned != null) owned.Dispose(); })); }
            catch (InvalidOperationException) { if (owned != null) { lock (loose) loose.Remove(owned); owned.Dispose(); } }
        }
        const string Unread = "Модель не прочитана. Щёлкните по снимку, чтобы увидеть его крупно, и впишите модель сами.";
        void Ready(Row r, PhotoText t, Bitmap piece)
        {
            r.Done = true; if (r.Fixed) piece.Dispose(); else { r.Turn = t.Turn; Show(r, piece); } r.Filling = true;
            if (t.Found.Brand != "" && r.BrandFrom < 3) { r.Brand.Text = t.Found.Brand; r.BrandFrom = 2; } if (!r.Typed) r.Model.Text = t.Found.Model;
            r.Filling = false; Devices(r, r.Brand.Text.Trim()); r.Note.Text = r.Typed ? "" : t.Found.Score == 0 ? Lang.T(Unread) : PhotoJob.Say(t.Found);
        }
        /// <summary>Устройства для списка: сначала той же марки, потом без модели, потом остальные.</summary>
        static bool Maker(Device d, string brand) { return brand != "" && (string.Equals(d.Brand, brand, StringComparison.OrdinalIgnoreCase) || string.Equals(Base.Prefill(d, null)[1], brand, StringComparison.OrdinalIgnoreCase)); }
        void Devices(Row r, string brand)
        {
            var was = r.Dev.SelectedItem as Choice; Device keep = was == null ? null : was.D; r.Filling = true; r.Dev.Items.Clear();
            r.Dev.Items.Add(new Choice { Text = Lang.T("(выберите устройство)") });
            var same = devices.Where(d => Maker(d, brand)).ToList();
            foreach (Device d in same.Concat(devices.Where(d => !same.Contains(d)).OrderBy(d => d.Answered).ThenBy(d => d.Ip)))
            {
                string name = d.CustomName != "" ? d.CustomName : d.Answered ? Base.Shown(new[] { d.What, d.Brand, d.Model }) : Lang.T(d.Guess); r.Dev.Items.Add(new Choice { D = d, Text = d.IpText + (name == "" ? "" : "  " + name) + (Maker(d, brand) || d.Vendor == "" || name != "" ? "" : "  " + d.Vendor) });
            }
            Device pick = keep; if (pick == null) { var open = same.Where(d => !d.Answered || d.Model == "").ToList(); if (open.Count == 1 && !rows.Any(x => x != r && Chosen(x) == open[0])) pick = open[0]; }      // одно такое устройство - подставляем, несколько - спрашиваем
            r.Dev.SelectedIndex = Math.Max(0, r.Dev.Items.Cast<Choice>().ToList().FindIndex(c => c.D != null && c.D == pick)); r.Filling = false; Kinds(r);
        }
        static Device Chosen(Row r) { var c = r.Dev.SelectedItem as Choice; return c == null ? null : c.D; }
        /// <summary>Вид и марку - от выбранного устройства, пока человек не указал их сам, а марку - ещё и пока её не дало фото.</summary>
        static void Kinds(Row r)
        {
            Device d = Chosen(r); if (d == null) return; string[] p = Base.Prefill(d, null); bool was = r.Filling; r.Filling = true;
            if (!r.KindSet) { r.What.SelectedIndex = -1; r.What.SelectedItem = p[0]; } if (r.BrandFrom < 2) { r.Brand.Text = p[1]; r.BrandFrom = p[1] == "" ? 0 : 1; }
            r.Filling = was;
        }

        void Add(string file)
        {
            var r = new Row { File = file }; rows.Add(r);
            r.Box = new Panel { Width = z(740), Height = z(128), Margin = new Padding(z(12), z(4), 0, z(4)), BorderStyle = BorderStyle.FixedSingle };
            r.Pic = new PictureBox { Left = z(8), Top = z(8), Width = z(250), Height = z(108), SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand, AccessibleName = "Открыть снимок крупно" };
            r.Dev = new ComboBox { Name = "dev", DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Устройство", MaxDropDownItems = 20 }; r.What = new ComboBox { Name = "what", DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Что это", MaxDropDownItems = 20 };
            r.Brand = new ComboBox { Name = "brand", AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems, MaxLength = 40, AccessibleName = "Марка" }; r.Model = new TextBox { Name = "model", MaxLength = 60, AccessibleName = "Модель" };
            r.Note = new Label { Name = "note", UseMnemonic = false }; var drop = new Button { Name = "drop", Text = "Убрать", AutoSize = true };
            r.What.FormattingEnabled = true; r.What.Format += (s, e) => { if (Lang.Code == "ru") e.Value = Lang.Short(e.Value as string); }; r.What.Items.AddRange(Base.Kinds); r.Brand.Items.AddRange(brands);
            Action<string, int, int, Control, int, int> put = (t, lx, y, c, x, w) => { r.Box.Controls.Add(new Label { Text = t, Left = z(lx), Top = z(y + 3), AutoSize = true }); c.SetBounds(z(x), z(y), z(w), z(23)); r.Box.Controls.Add(c); };
            put("Устройство:", 268, 8, r.Dev, 350, 378); put("Что это:", 268, 36, r.What, 350, 150); put("Марка:", 512, 36, r.Brand, 570, 158); put("Модель:", 268, 64, r.Model, 350, 220);
            drop.Location = new Point(z(648), z(63)); r.Note.SetBounds(z(268), z(92), z(462), z(32)); r.Box.Controls.AddRange(new Control[] { r.Pic, drop, r.Note });
            r.Dev.SelectedIndexChanged += delegate { if (!r.Filling) Kinds(r); }; r.Model.TextChanged += delegate { if (!r.Filling) r.Typed = true; }; r.Brand.TextChanged += delegate { if (!r.Filling) r.BrandFrom = 3; }; r.What.SelectedIndexChanged += delegate { if (!r.Filling) r.KindSet = r.What.SelectedIndex >= 0; }; r.Pic.Click += delegate { Look(r); };
            drop.Click += delegate { Remove(r); };
            list.Controls.Add(r.Box); Theme.Apply(r.Box); Devices(r, ""); save.Enabled = true;
            r.Note.Text = Lang.T("Читаю..."); lock (line) { line.Enqueue(r); if (busy) return; busy = true; }
            new Thread(Work) { IsBackground = true, Name = "photos" }.Start();
        }
        void Show(Row r, Bitmap b) { Image old = r.Pic.Image; r.Pic.Image = b; if (old != null) old.Dispose(); }
        void Look(Row r)
        {
            if (r.Data == null) return;      // ещё открывается
            string brand = r.Brand.Text.Trim(), model = r.Model.Text.Trim(); PhotoLook f = null; Bitmap up = null;
            try { using (Bitmap b = PhotoRead.Unpack(r.Data)) up = PhotoRead.Turned(b, r.Turn); f = new PhotoLook(up, brand, model, brands, known, Font, k, false); }
            catch (Exception e) { if (f == null && up != null) up.Dispose(); if (!PhotoJob.Lack(e)) throw; r.Note.Text = Lang.T(PhotoJob.Lost); return; }
            using (f)
            {
                r.Held = true; bool take = f.ShowDialog(this) == DialogResult.OK; r.Held = false; Action later = r.Later; r.Later = null;
                if (take && !r.Gone)      // берём только то, что человек изменил: остальное заполнит чтение, если оно ещё идёт
                {
                    if (f.Changed) { try { using (Bitmap p = f.Piece()) Show(r, PhotoRead.Copy(p, new Rectangle(0, 0, p.Width, p.Height), z(500))); } catch (Exception e) { if (!PhotoJob.Lack(e)) throw; } r.Turn = (r.Turn + f.TurnedBy) % 360; r.Fixed = true; }
                    r.Filling = true; if (f.Brand != brand) { r.Brand.Text = f.Brand; r.BrandFrom = 3; } if (f.Edited || f.Model != model) { r.Model.Text = f.Model; r.Typed = true; r.Note.Text = ""; } r.Filling = false; if (f.Brand != brand) Devices(r, f.Brand);
                }
                if (later != null) { if (closed || r.Gone) { } else later(); }
            }
        }
        void Remove(Row r) { rows.Remove(r); list.Controls.Remove(r.Box); Drop(r); r.Box.Dispose(); save.Enabled = rows.Count > 0; }

        void Bad(Row r, string s, Control c) { r.Note.Text = Lang.T(s); r.Note.ForeColor = Theme.Bad; list.ScrollControlIntoView(r.Box); c.Focus(); }
        internal void Save()
        {
            var l = new List<KeyValuePair<Row, PhotoAnswer>>();
            foreach (Row r in rows)
            {
                Device d = Chosen(r); if (d == null) continue; string brand = r.Brand.Text.Trim(), model = r.Model.Text.Trim(); r.Note.ForeColor = Theme.Text;
                if (l.Any(x => x.Key != r && (x.Value.D == d || d.Mac != "" && x.Value.D.Mac == d.Mac))) { Bad(r, "Это устройство уже выбрано у другого снимка.", r.Dev); return; }
                if (r.What.SelectedIndex < 0) { Bad(r, "Выберите из списка, что это.", r.What); return; }
                string s = Base.Check(model, brand, d); if (s.StartsWith("!")) { Bad(r, model == "" ? "Впишите модель со снимка или уберите этот снимок." : s.Substring(1), r.Model); return; }
                if (s != "" && r.Agreed != model) { r.Agreed = model; Bad(r, s + " Если верно, нажмите \"Сохранить\" ещё раз.", r.Model); return; }
                l.Add(new KeyValuePair<Row, PhotoAnswer>(r, new PhotoAnswer { D = d, What = r.What.SelectedItem as string, Brand = brand, Model = model }));
            }
            if (l.Count == 0) { state.Text = Lang.T("Выберите у снимка устройство, к которому он относится."); return; }
            List<PhotoAnswer> done = store(l.Select(x => x.Value).ToList()); foreach (var x in l.Where(x => done.Contains(x.Value))) Remove(x.Key);
            var lost = l.Where(x => !done.Contains(x.Value)).Select(x => x.Key).ToList(); if (lost.Count > 0) { Bad(lost[0], "Этого устройства уже нет в списке. Выберите другое или закройте окно и просканируйте сеть.", lost[0].Dev); return; }
            if (rows.Count == 0) { DialogResult = DialogResult.OK; return; }
            state.Text = Lang.F("Сохранено: {0}. У остальных снимков выберите устройство.", done.Count);
        }
    }

    public partial class MainForm
    {
        internal const string PhotoTitle = "Марка и модель по фото...";
        /// <summary>Всё, что известно о моделях: по этому списку исправляем похожие знаки в прочитанном.</summary>
        List<string[]> KnownModels() { return Base.Models().Concat(People.Models()).Concat(memory.Where(d => d.SaysModel != "").Select(d => new[] { Base.BrandOf(d.Vendor), d.SaysModel })).Where(m => m[1] != "").ToList(); }
        void ShowPhotos()
        {
            using (var f = new PhotoForm(devices.Where(d => d.HasOui || d.Mac != "" || d.Online).ToList(), KnownModels(), Base.BrandList(memory), StorePhotos, Font, k)) f.ShowDialog(this);
            ShowOffer();
        }
        /// <summary>Строка списка для выбранного устройства. Самой строки уже нет - берём строку того же MAC, но только с тем же ответом или без ответа: чужой ответ не переписываем (Джон 293).</summary>
        Device Same(Device d)
        {
            var all = memory.Concat(devices).Distinct().ToList(); if (all.Contains(d)) return d; string[] had = Inventory.Had(d);
            var l = all.Where(x => d.Mac != "" && x.Mac == d.Mac).ToList(); return l.FirstOrDefault(x => x.Answered == d.Answered && Inventory.Had(x).SequenceEqual(had)) ?? (l.Count == 1 && !l[0].Answered ? l[0] : null);
        }
        /// <summary>Те же правила, что у окна "Что это за устройство". В общую базу отсюда ничего не уходит: только строка "Поделиться?" и её окно с кнопкой "Отправить".</summary>
        List<PhotoAnswer> StorePhotos(List<PhotoAnswer> l)      // возвращает сохранённые: пока окно открыто, устройство могло исчезнуть из списка
        {
            var done = new List<PhotoAnswer>();
            foreach (PhotoAnswer p in l)
            {
                Device d = Same(p.D); if (d == null) continue; string[] had = Inventory.Had(d);
                foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac)) if (Inventory.Takes(x, d, had)) { x.What = p.What; x.Brand = p.Brand; x.Model = p.Model; }
                d.IsNew = false; done.Add(p);
            }
            SaveList(); Rebuild(); SyncBase(); return done;
        }
    }
}
