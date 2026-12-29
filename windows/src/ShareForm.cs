// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно "Поделиться?". Что уходит и куда - в Share.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;

namespace KdgNetScanner
{
    /// <summary>Окно "Поделиться?". Отмена и закрытие значат "нет".</summary>
    public class ShareForm : Form
    {
        internal const string Never = "Не отправляется: полный MAC-адрес, адреса в вашей сети, имя устройства, ваши названия и комментарии, папки. Проверьте, что в марке и модели нет серийного номера и личных данных.\nСервер, как любой сайт, видит ваш адрес в интернете, и хостинг ведёт технический журнал запросов. С ответом сохраняется не адрес, а только отметка, что из этой сети о модели уже отвечали.";
        public ShareForm(List<string[]> r, Font font, float k, string to, bool near)
        {
            Func<int, int> z = v => (int)(v * k);
            Font = font; Text = "Поделиться с другими?"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false; ClientSize = new Size(z(540), z(464));
            Controls.Add(new Label { Left = z(12), Top = z(12), Width = z(516), Height = z(20), UseMnemonic = false, Text = "Ваш ответ поможет сканеру узнавать такие же устройства у других людей." });
            Controls.Add(new Label { Name = "when", Left = z(12), Top = z(36), Width = z(516), Height = z(54), UseMnemonic = false, Text = "Ответ сам попадает в общую базу, когда так же ответят люди из нескольких разных сетей. Участники сообщества получают её обновлённой каждый день: меню Справка, \"Участвовать в общей базе устройств\"." });
            Controls.Add(new Label { Left = z(12), Top = z(94), Width = z(516), Height = z(near ? 34 : 18), UseMnemonic = false, Text = near ? Lang.F("Уйдёт то, что в таблице, и отпечаток роутера для обмена в вашей сети. Получатель: {0}", to) : Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to) });
            var t = new ListView { Name = "table", Left = z(12), Top = z(near ? 130 : 114), Width = z(516), Height = z(near ? 168 : 184), View = View.Details, FullRowSelect = true, GridLines = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Что будет отправлено" };
            t.Columns.Add("Что", z(220)); t.Columns.Add("Значение", z(270));
            foreach (string[] x in r) t.Items.Add(new ListViewItem(new[] { Lang.T(x[1]), x[2] == "" ? Lang.T("(ничего)") : x[0] == "what" ? Lang.T(x[2]) : x[2] }));      // вид уходит по-русски, как его знает сервер
            Controls.Add(t);
            Controls.Add(new Label { Name = "never", Left = z(12), Top = z(306), Width = z(516), Height = z(118), UseMnemonic = false, Text = Never });
            var yes = new Button { Name = "yes", Text = "Отправить", Left = z(318), Top = z(428), Width = z(100), Height = z(27), DialogResult = DialogResult.Yes };
            var no = new Button { Name = "no", Text = "Не отправлять", Left = z(424), Top = z(428), Width = z(104), Height = z(27), DialogResult = DialogResult.Cancel };
            Controls.Add(yes); Controls.Add(no); CancelButton = no;
            Theme.Apply(this);
            Shown += delegate { no.Focus(); };
        }
    }

    public partial class MainForm
    {
        Outbox outbox;
        /// <summary>Отправка ответов: порядок, согласие и повтор - в Outbox, здесь только окно.</summary>
        Outbox Out
        {
            get
            {
                return outbox ?? (outbox = new Outbox
                {
                    Ui = Ui, Rows = () => memory.Concat(devices), Url = () => set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, On = () => BaseOn, Joined = () => set.Vote == "yes " + VoteTo,
                    Shine = Lamp, Say = s => lbStatus.Text = s, Save = () => SaveList(), Thanks = Thanks, Ended = Settled, Ask = next => { if (set.Vote == "") Asking(() => AskVote()); next(); },
                    Denied = () => { SaveSettings(); SyncNear(); }      // запись настроек забирает отказ из другого окна к себе
                });
            }
        }
        void Asking(Action ask) { asking++; try { ask(); } finally { asking--; } }

        // Спрашиваем после ответа человека и только о новом: тот же ответ второй раз не предлагаем
        // was - запись общей базы, вместо которой человек назвал свою модель: "нет" о ней уходит только после новой модели, а не рядом с ней.
        void OfferShare(Device d, string[] was = null, string start = null)      // start - метка на момент, когда человек начал исправлять (окно модели)
        {
            if (!d.CanShare) return;
            if (was != null && (!d.Answered || People.Same(was, d.Brand, d.Model))) was = null;
            string tag = start ?? Near.TagFor(d);      // метку фиксируем до окна: что показали, то и уйдёт, и "нет" о прежней модели - с той же
            var parts = new List<Part>(); List<string[]> r = Share.Record(d); string body = r == null ? "" : Share.Body(r), url = Out.Url(); Uri to;
            if (r != null && body != d.Shared && Share.Allowed(url) && Uri.TryCreate(url, UriKind.Absolute, out to))
            {
                string[] row = Inventory.Had(d); bool share = false, near = Share.WithTag(r, tag); Asking(() => { using (var f = new ShareForm(r, Font, k, to.Host, near)) share = f.ShowDialog(this) == DialogResult.Yes; });      // пока человек решает, "всё известно" не шлём
                if (share) parts.Add(new Part { D = d, Row = row, Url = url, Body = body, Tag = near ? tag : "", Refused = Settings.Stamp(set.Refused) });
                else { set.OfferSkip = Offer.Skip(set.OfferSkip, r); Out.Drop(new[] { Offer.Sent(body) }); SaveSettings(); }
            }
            if (was != null) Told(d, was, null, tag, parts); else if (parts.Count > 0) Out.Send(parts); else Settled();
        }

        /// <summary>Перестал участвовать: всё, что не ушло, стираем. Вызывать после сохранения настроек.</summary>
        void DropUnsent() { Out.Clear(); }

        // ---------- "Да" и "Нет" о записи общей базы ----------
        static readonly Dictionary<bool, Image> icons = new Dictionary<bool, Image>();
        static Image VoteIcon(bool yes) { Image i; if (!icons.TryGetValue(yes, out i)) icons[yes] = i = new Bitmap(typeof(App).Assembly.GetManifestResourceStream(yes ? "yes.png" : "no.png")); return i; }

        /// <summary>Запись общей базы, из которой взято показанное название; null - название не оттуда.</summary>
        static string[] FromPeople(Device d, string shown)
        {
            if (d.Answered) return null;
            Hit h = Library.Find(d); return h != null && h.Row != null && h.Text == shown ? h.Row : null;
        }

        /// <summary>Ответ человека о записи общей базы. was - что показывали (null - показывали не её), now - что это на самом деле (null - он не знает).
        /// first - что уйдёт раньше: новая модель, которую он вписал сам.</summary>
        void Told(Device d, string[] was, string[] now, string tag = null, List<Part> first = null)      // tag - метка, зафиксированная в начале исправления
        {
            int refused = Settings.Stamp(set.Refused);      // до записи списка: ответ дан сейчас
            bool no = was != null && !ReferenceEquals(was, now); string[] had = Inventory.Had(d); List<Part> parts = first ?? new List<Part>();
            foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac))
            {
                if (no) x.Not = People.Deny(x.Not, was[1], was[2]);
                if (now != null && Inventory.Takes(x, d, had)) { x.What = now[0]; x.Brand = now[1]; x.Model = now[2]; }      // ответ другой строки MAC не заменяем (Джон 1389)
            }
            d.IsNew = false; SaveList(); Rebuild(); SyncBase();
            string url = Out.Url(); if (!d.CanShare || !BaseOn || !Share.Allowed(url)) return;
            if (parts.Count == 0 && (set.Vote == "" || set.Vote.StartsWith("yes") && !Out.Joined())) { Asking(() => AskVote()); refused = Settings.Stamp(set.Refused); }      // получатель сменился - спрашиваем заново. Перед новой моделью не спрашиваем: спросим, когда она дойдёт
            if (parts.Count == 0 && !Out.Joined()) { lbStatus.Text = "Ответ записан на этом компьютере."; return; }
            if (tag == null) tag = Near.TagFor(d);      // метка - та, что сейчас; сменится сеть до отправки - уйдёт без неё
            if (now != null) parts.Add(new Part { D = d, Vote = true, Row = now, Url = url, Body = Share.Vote(now, true), Tag = tag, Refused = refused });      // сначала верная модель: если дойдёт только половина, она не навредит
            if (no) parts.Add(new Part { D = d, Vote = true, No = true, Row = was, Url = url, Body = Share.Vote(was, false), Tag = tag, Refused = refused });
            Out.Send(parts);
        }

        string VoteTo { get { Uri u; return Uri.TryCreate(set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, UriKind.Absolute, out u) ? u.AbsoluteUri : "?"; } }      // полный адрес: другой порт или путь - другой получатель
        bool Helps { get { return BaseOn && set.Vote == "yes " + VoteTo && Settings.Helps(VoteTo); } }

        /// <summary>Ежедневную базу сервер отдаёт по талону, а талон даёт за ответ.</summary>
        bool Gets { get { return People.HasPass && Helps; } }
        void Thanks() { if (!Gets) return; lbStatus.Text = Lang.T(lbStatus.Text) + " " + Lang.T("Теперь обновлённая база приходит каждый день."); thanked = true; Fresh(true); if (!peopleBusy) thanked = false; }

        /// <summary>Единственный путь к согласию: сначала объяснение, по умолчанию "Не сейчас".</summary>
        bool AskVote(bool fetch = true)
        {
            set.Renew(); string have = People.Date == DateTime.MinValue ? "" : Lang.F("У вас база от {0}.", Dates.Day(People.Date)) + " ";
            bool yes = Theme.Say(this, "Участвовать в общей базе устройств?\n\nЭтот сканер бесплатный и без рекламы.\n\nЭту базу устройств сообщество собирает вместе. Участники получают обновлённую базу каждый день. Чтобы участвовать, анонимно поделитесь информацией о марках и моделях устройств своей сети. Вместе с ней передаются технические признаки, по которым сканер узнаёт такие же устройства. Ваше имя и ваши названия устройств никуда не передаются.\n\nВы назвали модель, которой нет в базе, и её узнают сканеры других людей. Они назвали свою, и её узнает ваш. Чем больше участников, тем больше устройств определяется у вас.\n\n" + have + Lang.T("Остальные получают обычный выпуск базы, он выходит реже.") + " " + Lang.T("Достаточно одного ответа, дальше обновлённая база приходит каждый день сама, пока вы участвуете.")
                + "\n\nВаши \"да\" и \"нет\" уходят сразу, а с ними вид, производитель и модель устройства, первая половина его MAC-адреса, порты и службы, версия программы. О новой модели сначала покажем, что уйдёт. Адреса, имена и список вашей сети не уходят. Если сканер узнал в вашей сети всё, он сообщит базе только это и версию программы.\n" + Lang.T(NearText) + "\nСервер, как любой сайт, видит ваш адрес в интернете, и хостинг ведёт технический журнал запросов. С ответом сохраняется не адрес, а только отметка, что из этой сети о модели уже отвечали.\nПолучатель: " + VoteTo + "\n\nПередумать можно в любой момент: меню Справка.", App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true, true, "Участвовать", "Не сейчас") == DialogResult.Yes;
            if (yes) set.Vote = "yes " + VoteTo; else set.Refuse(); set.NearTold = true; SaveSettings(); SyncNear(); if (!yes) { Near.Forget(); DropUnsent(); } Lamp(); if (fetch) Fresh(true); Settled(); return yes && set.Vote != "no";
        }

        int asking; bool Sending { get { return asking > 0 || Out.Busy; } }      // человек решает или ответ в пути: они важнее, и талон придёт с ними
        bool whole, settling; DateTime settled;      // whole - вся своя сеть просканирована до конца, и из списка ничего не удаляли
        bool dropped;      // с начала сканирования что-то удалили: оно могло быть неузнанным
        /// <summary>Помощник, у которого всё узнано: отвечать не о чем, и это не отказ (Тим, 20.12.2026). Сообщаем базе только это и получаем талон, как за ответ.</summary>
        void Settled()
        {
            ShowOffer();
            if (!whole || settling || Sending || scanner != null || !BaseOn || People.HasPass) return;
            TimeSpan ago = DateTime.UtcNow - settled; if (ago >= TimeSpan.Zero && ago < TimeSpan.FromHours(1)) return;
            List<Device> here = devices.Where(d => d.Online).ToList(); if (here.Count == 0 || here.Any(d => d.Doubt || Kind.What(d) == "") || !Helps) return;
            settling = true; settled = DateTime.UtcNow; int refused = set.Refused; string to = VoteTo, url = set.ShareUrl != "" ? set.ShareUrl : App.ShareTo;
            new System.Threading.Thread(() =>
            {
                Reply r = Share.Send(url, Share.AllKnown(), "", () => Settings.Consent(to, true, refused));      // согласие могли отозвать в другом окне программы
                Ui(() => { settling = false; if (r.Error == "" && !r.Denied && Gets) { lbStatus.Text = "Теперь обновлённая база приходит каждый день."; Fresh(true); } });      // не вышло - молча, повторим через час
            }) { IsBackground = true, Name = "settled" }.Start();
        }
    }
}
