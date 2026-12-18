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
        public ShareForm(List<string[]> r, Font font, float k, string to)
        {
            Func<int, int> z = v => (int)(v * k);
            Font = font; Text = "Поделиться с другими?"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false; ClientSize = new Size(z(540), z(464));
            Controls.Add(new Label { Left = z(12), Top = z(12), Width = z(516), Height = z(20), UseMnemonic = false, Text = "Ваш ответ поможет сканеру узнавать такие же устройства у других людей." });
            Controls.Add(new Label { Name = "when", Left = z(12), Top = z(36), Width = z(516), Height = z(54), UseMnemonic = false, Text = "Ответ попадает в общую базу, когда так же ответят люди из нескольких разных сетей и мы его проверим. Базу получает любой сканер: меню Справка, \"Обновить общую базу устройств\"." });
            Controls.Add(new Label { Left = z(12), Top = z(94), Width = z(516), Height = z(18), UseMnemonic = false, Text = Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to) });
            var t = new ListView { Name = "table", Left = z(12), Top = z(114), Width = z(516), Height = z(184), View = View.Details, FullRowSelect = true, GridLines = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Что будет отправлено" };
            t.Columns.Add("Что", z(220)); t.Columns.Add("Значение", z(270));
            foreach (string[] x in r) t.Items.Add(new ListViewItem(new[] { Lang.T(x[1]), x[2] == "" ? Lang.T("(ничего)") : x[0] == "what" ? Lang.T(x[2]) : x[2] }));      // вид уходит по-русски, как его знает сервер
            Controls.Add(t);
            Controls.Add(new Label { Name = "never", Left = z(12), Top = z(306), Width = z(516), Height = z(118), UseMnemonic = false, Text = "Не отправляется: полный MAC-адрес, адреса в вашей сети, имя устройства, ваши названия и комментарии, папки. Проверьте, что в марке и модели нет серийного номера и личных данных.\nСервер, как любой сайт, видит ваш адрес в интернете, и хостинг ведёт технический журнал запросов. В ответе сохраняется только короткий отпечаток сети, чтобы считать ответы из разных сетей." });
            var yes = new Button { Name = "yes", Text = "Отправить", Left = z(318), Top = z(428), Width = z(100), Height = z(27), DialogResult = DialogResult.Yes };
            var no = new Button { Name = "no", Text = "Не отправлять", Left = z(424), Top = z(428), Width = z(104), Height = z(27), DialogResult = DialogResult.Cancel };
            Controls.Add(yes); Controls.Add(no); CancelButton = no;
            Theme.Apply(this);
            Shown += delegate { no.Focus(); };
        }
    }

    public partial class MainForm
    {
        // Спрашиваем после ответа человека и только о новом: тот же ответ второй раз не предлагаем
        void OfferShare(Device d)
        {
            List<string[]> r = Share.Record(d);
            if (r == null) return;
            string body = Share.Body(r);
            if (body == d.Shared) return;
            string url = set.ShareUrl != "" ? set.ShareUrl : App.ShareTo; Uri to; if (!Share.Allowed(url) || !Uri.TryCreate(url, UriKind.Absolute, out to)) return;
            using (var f = new ShareForm(r, Font, k, to.Host)) if (f.ShowDialog(this) != DialogResult.Yes) return;
            lbStatus.Text = "Отправляю ответ в общую базу...";
            new System.Threading.Thread(() =>
            {
                string err = Share.Send(url, body);
                Ui(() => { if (err == "") { d.Shared = body; SaveList(); lbStatus.Text = "Спасибо, ответ принят. Другим его покажут, когда так же ответят ещё несколько человек."; } else lbStatus.Text = "Ответ не отправлен. " + err; });
            }) { IsBackground = true, Name = "share" }.Start();
        }
    }
}
