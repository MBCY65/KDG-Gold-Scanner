// SPDX-License-Identifier: Apache-2.0
#if !LINUX
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    sealed class LocalForm : Form
    {
        readonly LocalUI ui;
        readonly CheckBox on = new CheckBox { AutoSize = true, Text = LocalUI.Switch };
        readonly CheckBox comments = new CheckBox { AutoSize = true, Text = LocalUI.Also };
        readonly Label summary = Line(""), status = Line(""), peer = Line(""), digits = Line("");
        readonly FlowLayoutPanel group = Stack(), pairing = Stack(), found = Stack(), verify = Stack();
        readonly TextBox ip = new TextBox { AccessibleName = LocalUI.Manual, RightToLeft = RightToLeft.No };
        readonly Button add, cancel, retry, leave;
        readonly Label profile = Line("");
        readonly Timer poll = new Timer { Interval = 5000 };
        bool checking;
        readonly Font large;
        bool rendering;

        static Label Line(string text)
        {
            return new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(5, 6, 5, 6) };
        }

        static FlowLayoutPanel Stack()
        {
            return new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        }

        static Button Act(string text, Action action)
        {
            var b = new Button { AutoSize = true, Text = Lang.T(text), UseMnemonic = false };
            b.Click += delegate { action(); };
            return b;
        }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            row.Controls.AddRange(controls);
            return row;
        }

        internal LocalForm(Font font, Icon icon, float scale, LocalUI state)
        {
            ui = state;
            Text = LocalUI.Title; Font = font; Icon = icon;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Func<int, int> z = n => (int)(n * scale);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(680), area.Width - z(60)), Math.Min(z(560), area.Height - z(80)));
            MinimumSize = new Size(z(420), z(300));
            var body = Stack();
            body.Padding = new Padding(z(14));
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scroll.Controls.Add(body);
            var close = Act("Закрыть", Close);
            CancelButton = close;
            Controls.Add(scroll);
            Controls.Add(new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(6)), Controls = { close } });
            var about = Line(LocalUI.About);
            var portable = Line(LocalUI.Portable);
            portable.Visible = !Setup.Here;
            add = Act(LocalUI.Add, ui.Begin);
            cancel = Act(LocalUI.Decline, () => ui.Confirm(false));
            retry = Act(LocalUI.Retry, ui.RetryPair);
            leave = Act(LocalUI.Leave, delegate
            {
                if (Theme.Say(this, Lang.T(LocalUI.ResetPrompt), LocalUI.Title, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, safe: true) == DialogResult.Yes) ui.Reset();
            });
            profile.Tag = Theme.Raw;
            profile.Visible = false;
            poll.Tick += delegate { Profile(); };
            Shown += delegate { Profile(); poll.Start(); };
            ip.Width = z(245);
            pairing.Controls.Add(Row(Line(LocalUI.Manual), ip, Act(LocalUI.Connect, () => ui.ConnectTo(ip.Text))));
            pairing.Controls.Add(found);
            large = new Font(font.FontFamily, 30, FontStyle.Bold);
            digits.Font = large; digits.RightToLeft = RightToLeft.No;
            var compare = Line(LocalUI.Compare);
            verify.Controls.AddRange(new Control[] { peer, digits, compare, Act(LocalUI.Allow, () => ui.Confirm(true)) });
            body.Controls.AddRange(new Control[] { on, about, comments, portable, profile, summary, add, verify, status, pairing, Row(cancel, retry), group, leave });
            foreach (var c in new Control[] { status, peer, digits, summary }) c.Tag = Theme.Raw;
            Action fit = delegate
            {
                foreach (var c in new Control[] { on, about, portable, profile, summary, status, peer, compare })
                    c.MaximumSize = new Size(Math.Max(200, scroll.ClientSize.Width - z(72)), 0);
            };
            scroll.ClientSizeChanged += delegate { fit(); };
            Theme.Apply(this);
            fit();
            on.CheckedChanged += delegate { if (!rendering) ui.Toggle(on.Checked); };
            comments.CheckedChanged += delegate { if (!rendering) ui.Include(comments.Checked); };
            ui.Render += Render;
            ui.ShowCode += Raise;
            FormClosed += delegate
            {
                ui.Render -= Render;
                ui.ShowCode -= Raise;
                ui.Confirm(false);
            };
            Render();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                poll.Dispose();
                ui.Render -= Render;
                ui.ShowCode -= Raise;
            }
            base.Dispose(disposing);
            if (disposing) large.Dispose();
        }

        async void Profile()
        {
            if (checking) return;
            checking = true;
            string adapter = ui.AdapterId;
            bool? isPublic = await System.Threading.Tasks.Task.Run(() => LocalProfile.IsPublic(adapter));
            checking = false;
            if (IsDisposed || adapter != ui.AdapterId) return;
            profile.Text = Lang.T(isPublic.HasValue ? LocalUI.Public : LocalUI.Unknown);
            profile.Visible = isPublic != false;
        }

        void Exclude(LocalUI.Roster roster, Local.Member member)
        {
            string id = member.Id;
            if (ui.Half(id))
            {
                if (Theme.Say(this, Lang.F(LocalUI.Partial, roster.Identity(member)), LocalUI.Title,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, safe: true) == DialogResult.Yes) ui.Remove(id, null, true);
                return;
            }
            var choices = roster.Members.Where(m => m.Id != id).ToDictionary(m => m.Id, m =>
                new CheckBox { AutoSize = true, UseMnemonic = false, Tag = Theme.Raw, Text = ui.Description(roster, m),
                    MaximumSize = new Size(ClientSize.Width - 48, 0), Checked = false });
            using (var dialog = ExclusionDialog(Lang.F(LocalUI.Forget, roster.Identity(member)), choices.Values.ToArray()))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var keep = choices.Where(p => p.Value.Checked).Select(p => p.Key).ToArray();
                using (var confirm = ExclusionDialog(roster.Exclusion(member, keep), null))
                    if (confirm.ShowDialog(this) == DialogResult.OK) ui.Remove(id, keep, false, choices.Keys);
            }
        }

        internal Form ExclusionDialog(string text, CheckBox[] choices)
        {
            var dialog = new Form { Text = Lang.T(LocalUI.Title), Font = Font, ClientSize = ClientSize,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false };
            var list = Stack();
            var prompt = Line(text);
            prompt.Tag = Theme.Raw;
            prompt.MaximumSize = new Size(ClientSize.Width - 48, 0);
            list.Controls.Add(prompt);
            if (choices != null)
            {
                var warning = Line(LocalUI.Keep);
                warning.MaximumSize = prompt.MaximumSize;
                list.Controls.Add(warning);
                list.Controls.AddRange(choices);
            }
            var no = Act(choices == null ? "Нет" : "Отмена", dialog.Close);
            var yes = Act(choices == null ? "Да" : "Исключить", () => dialog.DialogResult = DialogResult.OK);
            dialog.CancelButton = dialog.AcceptButton = no;
            dialog.Controls.Add(new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12), Controls = { list } });
            dialog.Controls.Add(new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Controls = { no, yes } });
            Theme.Apply(dialog);
            dialog.Shown += delegate { no.Focus(); };
            return dialog;
        }

        void Raise()
        {
            WindowState = FormWindowState.Normal;
            Activate();
            cancel.Focus();
        }

        static void Clear(Control box)
        {
            while (box.Controls.Count != 0) box.Controls[0].Dispose();
        }

        void Render()
        {
            rendering = true;
            on.Checked = ui.On;
            on.Enabled = !ui.Starting || ui.On;
            leave.Enabled = !ui.Starting;
            leave.Visible = !ui.Adding;
            retry.Visible = ui.CanRetry;
            comments.Checked = ui.Comments;
            comments.Enabled = ui.Running;
            summary.Visible = ui.Running;
            var roster = ui.Running ? ui.ReadGroup() : null;
            summary.Text = roster == null ? "" : roster.Self + "\n" + ui.Summary;
            status.Text = ui.Message;
            status.Visible = status.Text != "";
            add.Visible = ui.Running && !ui.Adding && !ui.Busy;
            verify.Visible = ui.Code != "";
            cancel.Visible = ui.Adding;
            pairing.Visible = ui.CanConnect;
            digits.Text = ui.Code;
            peer.Text = ui.Peer;
            Clear(found);
            foreach (var item in ui.Found)
            {
                string address = item.Key.ToString();
                var label = Line(item.Value + "  " + address);
                label.Tag = Theme.Raw;
                found.Controls.Add(Row(label, Act(LocalUI.Connect, () => ui.ConnectTo(address))));
            }
            Clear(group);
            group.Visible = !ui.Adding;
            if (roster == null) { rendering = false; return; }
            foreach (var question in roster.Invitations)
            {
                var label = Line(roster.Question(question));
                label.MaximumSize = new Size(Math.Max(220, ClientSize.Width - 210), 0);
                label.Tag = Theme.Raw;
                group.Controls.Add(Row(label, Act("Нет", () => ui.Answer(question, false)),
                    Act("Да", () => ui.Answer(question, true))));
            }
            foreach (var member in roster.Members)
            {
                var label = Line(ui.Description(roster, member));
                label.MaximumSize = new Size(Math.Max(220, ClientSize.Width - 170), 0);
                label.Tag = Theme.Raw;
                group.Controls.Add(Row(label, Act(ui.Half(member.Id) ? "Забыть" : "Исключить", () => Exclude(roster, member))));
            }
            Theme.Apply(found);
            Theme.Apply(group);
            rendering = false;
        }
    }

    public partial class MainForm
    {
        LocalUI exchange;

        void ShowLocal()
        {
            using (var form = new LocalForm(Font, Icon, k, exchange)) form.ShowDialog(this);
        }

        void LocalNotice(string text)
        {
            lbStatus.Text = text;
            if (!Notice.Busy()) Notice.Pop(Font, k, LocalUI.Title, text, Tips, "local", Reveal, HintsChanged);
        }

        void TakeLocal()
        {
            var device = card.Key as Device;
            if (device == null || device.Received == null) return;
            var view = device.Received;
            var menu = new ContextMenuStrip();
            foreach (var option in LocalUI.Options(view))
            {
                string text = string.Join(" - ", LocalUI.Row(option));
                var item = new ToolStripMenuItem(LocalUI.Short(text).Replace("&", "&&"));
                item.Click += delegate
                {
                    bool yes = Theme.Say(this, text, LocalUI.Own, MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, scroll: text.Length > 420) == DialogResult.Yes;
                    if (exchange.Decide(view, option, yes)) { SaveList(); SyncBase(); Rebuild(); }
                };
                menu.Items.Add(item);
            }
            menu.Closed += delegate { Ui(menu.Dispose); };
            menu.Show(card.Take, new Point(0, card.Take.Height));
        }
    }
}
#endif
