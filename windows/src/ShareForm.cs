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
        public ShareForm(List<string[]> r, Font font, float k)
        {
            Func<int, int> z = v => (int)(v * k);
            Font = font; Text = "Поделиться с другими?"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false; ClientSize = new Size(z(540), z(486));
            Controls.Add(new Label { Left = z(12), Top = z(12), Width = z(516), Height = z(20), UseMnemonic = false, Text = "Ваш ответ поможет сканеру узнавать такие же устройства у других людей." });
            Controls.Add(new Label { Left = z(12), Top = z(36), Width = z(516), Height = z(20), UseMnemonic = false, Font = new Font(font, FontStyle.Bold), Text = "За новые устройства - медали. Они будут видны вверху окна программы:" });
            Controls.Add(new MedalRow { Name = "medals", Left = z(12), Top = z(60), Width = z(516), Height = z(62) });
            Controls.Add(new Label { Name = "when", Left = z(12), Top = z(128), Width = z(516), Height = z(36), UseMnemonic = false, Text = "Устройство засчитывается, когда так же ответят ещё несколько человек. Поэтому медаль приходит не сразу." });
            Controls.Add(new Label { Left = z(12), Top = z(166), Width = z(516), Height = z(18), UseMnemonic = false, Text = "Уйдёт только то, что в таблице:" });
            var t = new ListView { Name = "table", Left = z(12), Top = z(186), Width = z(516), Height = z(168), View = View.Details, FullRowSelect = true, GridLines = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Что будет отправлено" };
            t.Columns.Add("Что", z(220)); t.Columns.Add("Значение", z(270));
            foreach (string[] x in r) t.Items.Add(new ListViewItem(new[] { Lang.T(x[1]), x[2] == "" ? Lang.T("(ничего)") : x[2] }));
            Controls.Add(t);
            Controls.Add(new Label { Name = "never", Left = z(12), Top = z(362), Width = z(516), Height = z(84), UseMnemonic = false, Text = "Не отправляется: полный MAC-адрес, адреса в вашей сети, имя устройства, ваши названия и комментарии, папки, серийный номер.\nСервер, как любой сайт, видит ваш адрес в интернете. Сам адрес он не записывает, только отпечаток, чтобы одна сеть не голосовала дважды." });
            var yes = new Button { Name = "yes", Text = "Отправить", Left = z(318), Top = z(448), Width = z(100), Height = z(27), DialogResult = DialogResult.Yes };
            var no = new Button { Name = "no", Text = "Не отправлять", Left = z(424), Top = z(448), Width = z(104), Height = z(27), DialogResult = DialogResult.Cancel };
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
            if (set.ShareUrl == "") return;
            List<string[]> r = Share.Record(d);
            if (r == null) return;
            string body = Share.Body(r);
            if (body == d.Shared) return;
            using (var f = new ShareForm(r, Font, k)) if (f.ShowDialog(this) != DialogResult.Yes) return;
            string url = set.ShareUrl; lbStatus.Text = "Отправляю ответ в общую базу...";
            new System.Threading.Thread(() =>
            {
                string err = Share.Send(url, body);
                Ui(() => { if (err == "") { d.Shared = body; SaveList(); lbStatus.Text = "Спасибо, ответ принят. Другим его покажут, когда так же ответят ещё несколько человек."; } else lbStatus.Text = "Ответ не отправлен. " + err; });
            }) { IsBackground = true, Name = "share" }.Start();
        }
    }
}
