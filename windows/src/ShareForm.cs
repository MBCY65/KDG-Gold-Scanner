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
            Controls.Add(new Label { Name = "when", Left = z(12), Top = z(36), Width = z(516), Height = z(54), UseMnemonic = false, Text = "Ответ сам попадает в общую базу, когда так же ответят люди из нескольких разных сетей. Участники сообщества пользуются обновлённой базой каждый день: меню Справка, \"Подключить общую базу KDG\"." });
            Controls.Add(new Label { Left = z(12), Top = z(94), Width = z(516), Height = z(34), UseMnemonic = false, Text = near ? Lang.F("Уйдёт то, что в таблице, и отпечаток роутера для обмена в вашей сети. Получатель: {0}", to) : Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to) });
            var t = new ListView { Name = "table", Left = z(12), Top = z(130), Width = z(516), Height = z(168), View = View.Details, FullRowSelect = true, GridLines = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Что будет отправлено" };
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
                    Ui = Ui, Rows = () => memory.Concat(devices), Url = () => set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, On = () => BaseOn, Joined = () => Settings.Yes(set.Vote, VoteTo),
                    Shine = Lamp, Say = s => lbStatus.Text = s, Save = () => SaveList(), Thanks = Thanks, Ended = Settled, Ask = next => { if (set.Vote == "") Asking(() => AskVote()); next(); },
                    Denied = () => { SaveSettings(); SyncNear(); }      // запись настроек забирает отказ из другого окна к себе
                });
            }
        }
        void Asking(Action ask) { asking++; try { ask(); } finally { asking--; } }

        // Спрашиваем после ответа человека и только о новом: тот же ответ второй раз не предлагаем
        // was - запись общей базы, вместо которой человек назвал свою модель: "нет" о ней уходит только после новой модели, а не рядом с ней.
        void OfferShare(Device d, string[] was = null, string start = null, int? stamp = null)      // start - метка на момент, когда человек начал исправлять (окно модели)
        {
            if (!d.CanShare) return;
            if (was != null && (!d.Answered || People.Same(was, d.Brand, d.Model))) was = null;
            int refused = stamp ?? Settings.Stamp(set.Refused); string tag = start ?? Near.TagFor(d);      // метку фиксируем до окна: что показали, то и уйдёт, и "нет" о прежней модели - с той же
            var parts = new List<Part>(); List<string[]> r = Share.Record(d); string body = r == null ? "" : Share.Body(r), url = Out.Url(); Uri to;
            if (r != null && body != d.Shared && Share.Allowed(url) && Uri.TryCreate(url, UriKind.Absolute, out to))
            {
                string[] row = Inventory.Had(d); bool share = false, near = Share.WithTag(r, tag); Asking(() => { using (var f = new ShareForm(r, Font, k, to.AbsoluteUri, near)) share = f.ShowDialog(this) == DialogResult.Yes; });      // пока человек решает, "всё известно" не шлём
                if (share) parts.Add(new Part { D = d, Row = row, Url = url, Body = body, Tag = near ? tag : "", Refused = refused });
                else { set.OfferSkip = Offer.Skip(set.OfferSkip, r); Out.Drop(new[] { Offer.Sent(body) }); SaveSettings(); }
            }
            if (was != null) Told(d, was, null, tag, parts, refused); else if (parts.Count > 0) Out.Send(parts); else Settled();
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
        void Told(Device d, string[] was, string[] now, string tag = null, List<Part> first = null, int? stamp = null)      // tag - метка, зафиксированная в начале исправления
        {
            int refused = stamp ?? Settings.Stamp(set.Refused);      // до записи списка: ответ дан сейчас, а с новой моделью - до её окна
            bool no = was != null && !ReferenceEquals(was, now); string[] had = Inventory.Had(d); List<Part> parts = first ?? new List<Part>();
            foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac))
            {
                if (no) x.Not = People.Deny(x.Not, was[1], was[2]);
                if (now != null && Inventory.Takes(x, d, had)) { x.What = now[0]; x.Brand = now[1]; x.Model = now[2]; }      // ответ другой строки MAC не заменяем (Джон 1389)
            }
            d.IsNew = false; SaveList(); Rebuild(); SyncBase();
            string url = Out.Url(); if (!d.CanShare || !BaseOn || !Share.Allowed(url)) return;
            if (parts.Count == 0 && (set.Vote == "" || set.Vote.StartsWith("yes") && !Out.Joined())) Asking(() => AskVote());      // получатель сменился - спрашиваем заново. Перед новой моделью не спрашиваем: спросим, когда она дойдёт
            if (parts.Count == 0 && !Out.Joined()) { lbStatus.Text = "Ответ записан на этом компьютере."; return; }
            if (tag == null) tag = Near.TagFor(d);      // метка - та, что сейчас; сменится сеть до отправки - уйдёт без неё
            if (now != null) parts.Add(new Part { D = d, Vote = true, Row = now, Url = url, Body = Share.Vote(now, true), Tag = tag, Refused = refused });      // сначала верная модель: если дойдёт только половина, она не навредит
            if (no) parts.Add(new Part { D = d, Vote = true, No = true, Row = was, Url = url, Body = Share.Vote(was, false), Tag = tag, Refused = refused });
            Out.Send(parts);
        }

        string VoteTo { get { Uri u; return Uri.TryCreate(set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, UriKind.Absolute, out u) ? u.AbsoluteUri : "?"; } }      // полный адрес: другой порт или путь - другой получатель
        /// <summary>Согласие на "да" и "нет": общая база подключена или прежнее участие (до 1.42).</summary>
        bool Helps { get { return BaseOn && Settings.Yes(set.Vote, VoteTo) && Settings.Helps(VoteTo); } }
        /// <summary>Общая база подключена: сканер спрашивает сервер о неузнанных устройствах. Прежнее участие сюда не входит: о вопросах тогда не говорили.</summary>
        bool Asks { get { return BaseOn && set.Vote == "yes2 " + VoteTo; } }
        void Thanks() { if (Answers.MembersOnly && People.HasPass) AskServer(true); }      // сервер отвечал только участникам, а ответ только что приняли

        /// <summary>Единственный путь к согласию: сначала объяснение, по умолчанию "Не сейчас". Прежний участник, который отказался от вопросов, остаётся прежним участником.</summary>
        bool AskVote(bool ask = true)
        {
            if (set.Owes) { SaveSettings(); if (set.Owes) return false; }
            set.Renew(); if (Asks) { Lamp(); return true; }      // её только что подключили в другом окне программы
            string to = VoteTo; bool was = Settings.Yes(set.Vote, to); int known = set.Refused;
            bool yes = Theme.Say(this, Lang.T(Answers.AskText) + (was ? "\n\n" + Lang.T(Answers.WasText) : "") + "\n\n" + Lang.F("Получатель: {0}", to) + "\n\n" + Lang.T("Передумать можно в любой момент: меню Справка."), App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true, true, "Подключить", "Не сейчас") == DialogResult.Yes;
            if (!BaseOn || to != VoteTo) return false;      // пока окно было открыто, получателя сменили: согласие давали не ему
            if (yes) set.Agree(to, known); else if (was) set.Stay(to, known); else set.Refuse(); set.AskTold = true; SaveSettings(); SyncNear(); if (!yes && !was) { Near.Forget(); DropUnsent(); } Lamp(); if (ask) { Fresh(true); AskServer(true); } return Settings.Yes(set.Vote, VoteTo) && (yes || was);
        }

        int asking; bool Sending { get { return asking > 0 || Out.Busy; } }      // человек решает или ответ в пути: они важнее, и талон придёт с ними
        bool whole, dropped;      // whole - вся своя сеть просканирована до конца, и из списка ничего не удаляли; dropped - с начала сканирования что-то удалили
        /// <summary>Сканирование или отправка закончились: предложить поделиться и спросить общую базу о неузнанных.</summary>
        void Settled() { ShowOffer(); AskServer(false); }

        bool askBusy;
        /// <summary>Спросить общую базу об устройствах, которых нет во встроенных списках: только если человек её подключил. byHand - он сам попросил: тогда говорим о любом исходе.</summary>
        void AskServer(bool byHand)
        {
            if (!Asks || askBusy || Sending || scanner != null) return;
            if (!Settings.MayFetch()) { if (byHand) lbStatus.Text = "Настройки сейчас заняты другой программой. Повторите через минуту."; return; }
            List<Answers.Note> l = Answers.Due(devices, byHand);
            if (l.Count == 0) { if (byHand) lbStatus.Text = Answers.Rest > 0 ? Answers.RestText : "Новых вопросов к общей базе KDG нет."; return; }
            askBusy = true; Lamp(); if (byHand) lbStatus.Text = "Спрашиваю общую базу KDG...";
            new System.Threading.Thread(() =>
            {
                var got = Answers.Got.Failed; try { got = Answers.Ask(l, false); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // фоновый поток: сбой в нём закрыл бы программу
                Ui(() =>
                {
                    askBusy = false; Rebuild(); Lamp(); ShowOffer(); if (got == Answers.Got.Nothing) return;
                    var asked = new HashSet<string>(l.Select(q => q.Key)); int n = devices.Count(d => d.Online && FromPeople(d, Kind.What(d)) != null && Answers.About(d) != null && asked.Contains(Answers.About(d).Key));
                    string said = n > 0 ? Lang.F("Общая база KDG подсказала {0} {0|модель|модели|моделей}.", n) : got == Answers.Got.Members ? Lang.T(Answers.MembersText) : got == Answers.Got.Failed ? Lang.T("Общая база KDG не ответила, сканер попробует ещё раз.") : got == Answers.Got.Later ? Lang.T(Answers.RestText) : Lang.T("Общая база KDG ничего нового об этих устройствах не подсказала.");
                    if (byHand) lbStatus.Text = said; else if (n > 0 && scanner == null) { bool same = paceSaid == lbStatus.Text; lbStatus.Text = Lang.T(lbStatus.Text) + " " + said; if (same) paceSaid = lbStatus.Text; }
                    if (got == Answers.Got.Ok && l.Count >= 50) AskServer(false);      // устройств больше, чем входит в один вопрос
                });
            }) { IsBackground = true, Name = "ask" }.Start();
        }
    }
}
