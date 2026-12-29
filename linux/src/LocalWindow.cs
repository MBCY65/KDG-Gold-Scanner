// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KdgNetScanner
{
    sealed class LocalWindow : Sub
    {
        readonly LocalUI ui;
        readonly CheckBox on = new CheckBox { Content = Line(LocalUI.Switch) };
        readonly CheckBox comments = new CheckBox { Content = LocalUI.Also };
        readonly TextBlock summary = Raw(), status = Raw(), peer = Raw(), digits = Raw();
        readonly StackPanel group = Stack(), pairing = Stack(), found = Stack(), verify = Stack();
        readonly TextBox ip = new TextBox { Width = 240, FlowDirection = FlowDirection.LeftToRight };
        readonly Button add, cancel, retry, leave;
        bool rendering;

        static StackPanel Stack() { return new StackPanel { Spacing = 8 }; }
        static TextBlock Raw() { return new TextBlock { Classes = { Words.Raw }, TextWrapping = TextWrapping.Wrap }; }
        static TextBlock Line(string text) { return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }; }

        static WrapPanel Row(params Control[] controls)
        {
            var row = new WrapPanel();
            foreach (var c in controls)
            {
                c.Margin = new Thickness(0, 3, 10, 3);
                row.Children.Add(c);
            }
            return row;
        }

        internal LocalWindow(Window owner, LocalUI state) : base(owner, LocalUI.Title, 680, 560)
        {
            ui = state;
            add = Act(LocalUI.Add, ui.Begin);
            cancel = Act(LocalUI.Decline, () => ui.Confirm(false));
            retry = Act(LocalUI.Retry, ui.RetryPair);
            leave = Act(LocalUI.Leave, async () =>
            {
                if (await Ask.Sure(this, Lang.T(LocalUI.ResetPrompt))) ui.Reset();
            });
            pairing.Children.Add(Row(Line(LocalUI.Manual), ip, Act(LocalUI.Connect, () => ui.ConnectTo(ip.Text ?? ""))));
            pairing.Children.Add(found);
            digits.FontSize = 42;
            digits.FontWeight = FontWeight.Bold;
            digits.FlowDirection = FlowDirection.LeftToRight;
            verify.Children.Add(peer);
            verify.Children.Add(digits);
            verify.Children.Add(Line(LocalUI.Compare));
            verify.Children.Add(Act(LocalUI.Allow, () => ui.Confirm(true)));
            var body = new StackPanel { Margin = new Thickness(18), Spacing = 12,
                Children = { on, Line(LocalUI.About), comments, summary, add, verify, status, pairing, Row(cancel, retry), group, leave } };
            var foot = new Border { Background = new SolidColorBrush(Look.Panel), Padding = new Thickness(12, 8), Child = Act("Закрыть", Close) };
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = new DockPanel { Children = { foot, new ScrollViewer { Content = body } } };
            on.IsCheckedChanged += delegate { if (!rendering) ui.Toggle(on.IsChecked == true); };
            comments.IsCheckedChanged += delegate { if (!rendering) ui.Include(comments.IsChecked == true); };
            ui.Render += Render;
            ui.ShowCode += Raise;
            Closed += delegate
            {
                ui.Render -= Render;
                ui.ShowCode -= Raise;
                ui.Confirm(false);
            };
            Render();
        }

        async void Exclude(LocalUI.Roster roster, Local.Member member)
        {
            string id = member.Id;
            if (ui.Half(id))
            {
                if (await Ask.Sure(this, Lang.F(LocalUI.Partial, roster.Identity(member)))) ui.Remove(id, null, true);
                return;
            }
            var list = Stack();
            list.MaxWidth = 540;
            list.Children.Add(Label(Lang.F(LocalUI.Forget, roster.Identity(member))));
            list.Children.Add(Line(LocalUI.Keep));
            var choices = roster.Members.Where(m => m.Id != id).ToDictionary(m => m.Id, m =>
                new CheckBox { Content = Label(ui.Description(roster, m)), IsChecked = false });
            foreach (var c in choices.Values) list.Children.Add(c);
            if (!await Ask.Box(this, LocalUI.Title, new ScrollViewer { MaxHeight = 440, Content = list },
                "Исключить", "Отмена", null, true)) return;
            var keep = choices.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray();
            var prompt = Label(roster.Exclusion(member, keep));
            prompt.MaxWidth = 540;
            if (await Ask.Box(this, LocalUI.Title, new ScrollViewer { MaxHeight = 440, Content = prompt },
                "Да", "Нет", null, true)) ui.Remove(id, keep, false, choices.Keys);
        }

        void Raise()
        {
            WindowState = WindowState.Normal;
            Activate();
            cancel.Focus();
            digits.BringIntoView();
        }

        static TextBlock Label(string text)
        {
            var label = Raw();
            label.Text = text;
            label.VerticalAlignment = VerticalAlignment.Center;
            return label;
        }

        void Render()
        {
            rendering = true;
            on.IsChecked = ui.On;
            on.IsEnabled = !ui.Starting || ui.On;
            leave.IsEnabled = !ui.Starting;
            leave.IsVisible = !ui.Adding;
            retry.IsVisible = ui.CanRetry;
            comments.IsChecked = ui.Comments;
            comments.IsEnabled = ui.Running;
            summary.IsVisible = ui.Running;
            var roster = ui.Running ? ui.ReadGroup() : null;
            summary.Text = roster == null ? "" : roster.Self + "\n" + ui.Summary;
            status.Text = ui.Message;
            status.IsVisible = status.Text != "";
            add.IsVisible = ui.Running && !ui.Adding && !ui.Busy;
            verify.IsVisible = ui.Code != "";
            cancel.IsVisible = ui.Adding;
            pairing.IsVisible = ui.CanConnect;
            digits.Text = ui.Code;
            peer.Text = ui.Peer;
            found.Children.Clear();
            foreach (var item in ui.Found)
            {
                string address = item.Key.ToString();
                found.Children.Add(Row(Label(item.Value + "  " + address), Act(LocalUI.Connect, () => ui.ConnectTo(address))));
            }
            group.Children.Clear();
            group.IsVisible = !ui.Adding;
            if (roster == null) { rendering = false; return; }
            foreach (var question in roster.Invitations)
                group.Children.Add(Row(Label(roster.Question(question)), Act("Нет", () => ui.Answer(question, false)),
                    Act("Да", () => ui.Answer(question, true))));
            foreach (var member in roster.Members)
                group.Children.Add(Row(Label(ui.Description(roster, member)),
                    Act(ui.Half(member.Id) ? "Забыть" : "Исключить", () => Exclude(roster, member))));
            rendering = false;
        }
    }

    partial class MainWindow
    {
        LocalUI exchange;
        Button takeLocal;

        void LocalNotice(string text)
        {
            state.Text = text;
            ShowHint(LocalUI.Title, text, null, "local");
        }

        void TakeLocal()
        {
            if (!(cardKey is Device device) || device.Received == null) return;
            var view = device.Received;
            var menu = new ContextMenu();
            foreach (var option in LocalUI.Options(view))
            {
                string text = string.Join(" - ", LocalUI.Row(option));
                var item = new MenuItem { Header = new TextBlock { Classes = { Words.Raw }, Text = LocalUI.Short(text) } };
                item.Click += async delegate
                {
                    var value = new TextBlock { Classes = { Words.Raw }, MaxWidth = 480, Text = text, TextWrapping = TextWrapping.Wrap };
                    bool yes = await Ask.Box(this, LocalUI.Own, new ScrollViewer { MaxHeight = 440, Content = value }, "Да", "Нет", null);
                    if (exchange.Decide(view, option, yes)) { SaveList(); SyncBase(); Rebuild(); }
                };
                menu.Items.Add(item);
            }
            menu.Open(takeLocal);
        }
    }
}
