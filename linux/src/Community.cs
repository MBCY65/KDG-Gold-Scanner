// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    partial class MainWindow
    {
        readonly Button lamp = new Button { Padding = new Thickness(6, 1), Background = Brushes.Transparent };
        readonly Avalonia.Controls.Shapes.Ellipse bulb = new Avalonia.Controls.Shapes.Ellipse { Width = 16, Height = 16, Stroke = Brushes.Gray, StrokeThickness = 2 };
        readonly DispatcherTimer lampBlink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        bool peopleBusy, peopleLater, peopleAsked, proved, closing;
        int lampTicks;
        bool BaseOn => set.BaseOn && !closing;
        bool Proving => !proved || peopleBusy || askBusy;

        void BaseButton()
        {
            lamp.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { bulb, Word("База") } };
            lamp.Click += delegate { AskBase(); };
            menuEnd.Children.Add(lamp);
            lampBlink.Tick += delegate
            {
                Out.Light.Tick(); if (++lampTicks == 6 && !proved) Fresh(); if (lampTicks >= SendLight.Wake) proved = true;
                Lamp();
            };
            lamp.IsVisible = set.BaseOn;
        }

        void Lamp()
        {
            ShowUpdate();      // извещение о версии приходит с базой
            People.At = set.ShareUrl; if (People.Off == BaseOn) { People.Off = !BaseOn; if (!closing) Rebuild(); }
            lamp.IsVisible = BaseOn;
            SendLight light = Out.Light; bool blinks = Proving || light.Blinks;
            if (!BaseOn || !blinks) lampBlink.Stop();
            if (!BaseOn) return;
            if (light.Failed && !light.Blinks && Out.Count == 0) light.Failed = false;      // неотправленного не осталось
            if (blinks && !lampBlink.IsEnabled) { lampTicks = 0; lampBlink.Start(); }
            bool asks = Asks;
            int s = asks && Answers.Trouble ? 2 : People.State(asks && !Answers.MembersOnly), hue = light.Blinks || !Proving ? light.Hue(s) : 1;
            Color color = hue == 0 ? Color.FromRgb(0, 225, 60) : hue == 1 ? Color.FromRgb(255, 200, 0) : Color.FromRgb(245, 30, 30);
            if (set.Glow == 2) color = Look.Mix(color, Colors.Black, .4);
            if (blinks && (light.Blinks ? light.Dark : lampTicks % 2 == 1) && set.Glow != 3) color = Look.Mix(color, Colors.Black, .85);
            bulb.Fill = new RadialGradientBrush
            {
                GradientOrigin = new RelativePoint(.32, .25, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Look.Mix(color, Colors.White, .6), 0), new GradientStop(color, .5), new GradientStop(Look.Mix(color, Colors.Black, .45), 1) }
            };
            string t = s == 0 ? Lang.F("Общая база KDG подключена, проверена {0}. Нажмите, чтобы спросить её сейчас.", Dates.Day(People.Seen)) : s == 2 ? Lang.T("Нет связи с общей базой KDG, сканер попробует ещё раз. Встроенные списки работают.") : asks ? Lang.T(Answers.MembersText) : Lang.T("Общая база KDG не подключена, работают встроенные списки. Нажмите, чтобы узнать больше.");
            if (s == 0 && Answers.Rest > 0) t += "\n\n" + Lang.T(Answers.RestText);
            string holds = Library.Holds(); if (holds != "") t += "\n\n" + holds;
            if (light.Sending) t = Lang.T("Отправляю ответ в общую базу...");
            else if (light.Failed && Out.Count > 0) t = Lang.T(Outbox.Saved);
            else if (light.Accepted && s != 0 && !Proving) t = Lang.T("Спасибо! Ваш ответ учтён в общей базе.");
            else if (Proving) t = Lang.T("Связываюсь с общей базой KDG...");
            ToolTip.SetTip(lamp, t);
        }

        async void AskBase()
        {
            if (!BaseOn) return; if (!Asks) await AskVote(this, false);
            Fresh(true, Asks);
        }

        // Ручная проверка не теряется, если в это время загружается обычный выпуск.
        async void Fresh(bool now = false, bool manual = false)
        {
            Lamp();
            if (!BaseOn) return;
            if (peopleBusy) { peopleAsked |= manual; peopleLater |= now && !manual; return; }
            if (!manual && ((!now && People.Resting) || !People.Due)) return;
            if (!Settings.MayFetch())
            {
                if (manual) state.Text = "Настройки сейчас заняты другой программой. Повторите через минуту.";
                return;
            }
            peopleBusy = true; Out.Light.Accepted = false; Lamp();
            if (manual) state.Text = "Связываюсь с общей базой KDG...";
            string err = null;
            try { await Task.Run(() => People.Update()); }
            catch (System.Net.WebException ex) { err = ex.Message; ex.Response?.Close(); }
            catch (Exception ex) { err = ex.Message; }
            peopleBusy = false;
            if (!BaseOn) return;
            Kind.Refresh(); Rebuild(); Lamp();
            if (manual)
            {
                if (err != null) { state.Text = "Общая база KDG не ответила, сканер попробует ещё раз."; Say("Нет связи с общей базой KDG:\n" + err + "\n\nВстроенные списки и прежние ответы работают. Проверьте интернет и не закрыт ли программе выход в файрволе: нужен адрес feedback.kdggold.eu, порт 443."); }
                else { state.Text = "Общая база KDG на связи."; AskServer(true); }
            }
            if (peopleAsked || peopleLater)
            {
                bool asked = peopleAsked; peopleAsked = peopleLater = false;
                Fresh(true, asked);
            }
            else if (!manual) Settled();
        }

        void Leave() { set.Refuse(); SaveSettings(); SyncNear(); KdgNetScanner.Near.Forget(); DropUnsent(); Rebuild(); Fresh(true); }
        void HelpBase(MenuItem help)
        {
            var participate = Item("Обращаться к серверу общей базы", () =>
            {
                set.Participate(!BaseOn);
                SaveSettings(); SyncNear(); KdgNetScanner.Near.Forget(); DropUnsent();
                peopleLater = peopleAsked = false;
                Fresh(true);
            });
            participate.ToggleType = MenuItemToggleType.CheckBox;
            ToolTip.SetTip(participate, Lang.T("Без этой галочки сканер не обращается к серверу общей базы: ни вопросов, ни ответов."));
            help.Items.Add(participate);
            var get = Item("Спросить общую базу сейчас", AskBase);
            var give = Item("Подключить общую базу KDG", async () =>
            {
                if (Asks) Leave();
                else await AskVote(this);
            });
            var stop = Item("Больше не отправлять мои ответы", Leave);      // только прежнему участнику (до 1.42), который общую базу не подключил
            give.ToggleType = MenuItemToggleType.CheckBox;
            ToolTip.SetTip(give, Lang.T("Сканер спросит сервер KDG об устройствах, которых нет во встроенных списках. Сначала покажем, что уходит."));
            var again = Item(Outbox.Menu, () => Out.Again());
            help.SubmenuOpened += delegate { again.IsVisible = Out.Count > 0; again.IsEnabled = !Sending; participate.IsChecked = BaseOn; get.IsEnabled = give.IsEnabled = BaseOn; give.IsChecked = Asks; stop.IsVisible = !Asks && Helps; };
            help.Items.Add(get); help.Items.Add(give); help.Items.Add(stop); help.Items.Add(again);
        }

        static TextBlock Paragraph(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        static Task<bool> Question(Window owner, string title, Control contents, string yes, string no)
        {
            var scroll = new ScrollViewer { Width = 560, MaxHeight = Math.Clamp(owner.ClientSize.Height - 120, 300, 590), Content = contents };
            return Ask.Box(owner, title, scroll, yes, no, null, true);
        }

        const string NeverSent = "Не отправляется: полный MAC-адрес, адреса в вашей сети, имя устройства, ваши названия и комментарии, папки. Проверьте, что в марке и модели нет серийного номера и личных данных.\nСервер, как любой сайт, видит ваш адрес в интернете, и хостинг ведёт технический журнал запросов. С ответом сохраняется не адрес, а только отметка, что из этой сети о модели уже отвечали.";
        /// <summary>Таблица всего, что уйдёт.</summary>
        static Grid Sends(List<string[]> r)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*") };
            void Add(string name, string value, bool header)
            {
                int row = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (int col = 0; col < 2; col++)
                {
                    var text = new TextBlock { Classes = { Words.Raw }, Text = col == 0 ? name : value, TextWrapping = TextWrapping.Wrap, FontWeight = header ? FontWeight.Bold : FontWeight.Normal };
                    var cell = new Border { Child = text, BorderThickness = new Thickness(.5), BorderBrush = new SolidColorBrush(Look.Line), Padding = new Thickness(5, 3) };
                    Grid.SetRow(cell, row); Grid.SetColumn(cell, col); grid.Children.Add(cell);
                }
            }
            Add(Lang.T("Что"), Lang.T("Значение"), true);
            foreach (string[] x in r) Add(Lang.T(x[1]), x[2] == "" ? Lang.T("(ничего)") : x[0] == "what" ? Lang.T(x[2]) : x[2], false);
            return grid;
        }

        static Task<bool> ShareQuestion(Window owner, List<string[]> r, string to, bool near)
        {
            var p = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 15, 0) };
            p.Children.Add(Paragraph("Ваш ответ поможет сканеру узнавать такие же устройства у других людей."));
            p.Children.Add(Paragraph("Ответ сам попадает в общую базу, когда так же ответят люди из нескольких разных сетей. Участники сообщества пользуются обновлённой базой каждый день: меню Справка, \"Подключить общую базу KDG\"."));
            p.Children.Add(Paragraph(near ? Lang.F("Уйдёт то, что в таблице, и отпечаток роутера для обмена в вашей сети. Получатель: {0}", to) : Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to)));
            p.Children.Add(Sends(r));
            p.Children.Add(Paragraph(NeverSent));
            return Question(owner, "Поделиться с другими?", p, "Отправить", "Не отправлять");
        }

        string VoteTo { get { Uri u; return Uri.TryCreate(set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, UriKind.Absolute, out u) ? u.AbsoluteUri : "?"; } }      // полный адрес: другой порт или путь - другой получатель
        /// <summary>Согласие на "да" и "нет": общая база подключена или прежнее участие (до 1.42).</summary>
        bool Helps { get { return BaseOn && Settings.Yes(set.Vote, VoteTo) && Settings.Helps(VoteTo); } }
        /// <summary>Общая база подключена: сканер спрашивает сервер о неузнанных устройствах. Прежнее участие сюда не входит: о вопросах тогда не говорили.</summary>
        bool Asks { get { return BaseOn && set.Vote == "yes2 " + VoteTo; } }
        void Thanks() { if (Answers.MembersOnly && People.HasPass) AskServer(true); }      // сервер отвечал только участникам, а ответ только что приняли

        /// <summary>Единственный путь к согласию: сначала объяснение, по умолчанию "Не сейчас". Прежний участник, который отказался от вопросов, остаётся прежним участником.</summary>
        async Task<bool> AskVote(Window owner, bool ask = true)
        {
            if (!BaseOn || !owner.IsVisible) return false;
            if (set.Owes) { SaveSettings(); if (set.Owes) return false; }
            set.Renew(); if (Asks) { Lamp(); return true; }      // её только что подключили в другом окне программы
            string recipient = VoteTo; bool was = Settings.Yes(set.Vote, recipient); int known = set.Refused;
            string message = Lang.T(Answers.AskText) + (was ? "\n\n" + Lang.T(Answers.WasText) : "") + "\n\n" + Lang.F("Получатель: {0}", recipient) + "\n\n" + Lang.T("Передумать можно в любой момент: меню Справка.");
            bool yes = await Question(owner, App.Title, new Border { Child = Paragraph(message), Padding = new Thickness(0, 0, 15, 0) }, "Подключить", "Не сейчас");
            if (!BaseOn || recipient != VoteTo) return false;
            if (yes) set.Agree(recipient, known); else if (was) set.Stay(recipient, known); else set.Refuse(); set.AskTold = true;
            SaveSettings(); SyncNear(); if (!yes && !was) { KdgNetScanner.Near.Forget(); DropUnsent(); } Lamp(); if (ask) { Fresh(true); AskServer(true); }
            return Settings.Yes(set.Vote, VoteTo) && (yes || was);
        }

        // ---------- обмен названиями в одной сети (как в версии для Windows) ----------
        bool nearBusy; string routerNet = "";
        /// <summary>Обмен включён только у помощника, который о нём знает.</summary>
        void SyncNear() { KdgNetScanner.Near.Sweep(); bool on = KdgNetScanner.Near.Enabled && Asks && People.HasPass && set.NearTold; KdgNetScanner.Share.Near = KdgNetScanner.Near.Enabled && Helps && set.NearTold; if (KdgNetScanner.Near.On != on) { KdgNetScanner.Near.On = on; Library.Forget(); } }
        /// <summary>После сканирования: спросить сервер, что назвали на других компьютерах этой сети. Не чаще раза в 20 минут.</summary>
        async void AskNear()
        {
            if (!KdgNetScanner.Near.Enabled || !Asks || !People.HasPass || !set.NearTold || nearBusy || closing || !Settings.MayFetch()) { SyncNear(); return; }      // обмен через сервер выключен (Тим 22.12)
            SyncNear(); if (scanner != null || KdgNetScanner.Near.Checking || KdgNetScanner.Near.Tag == "" || !KdgNetScanner.Near.Due) return;      // ждём и конца сканирования, и проверки роутера
            int gen = KdgNetScanner.Near.Turn; string body = KdgNetScanner.Near.Question(Routes.NearCandidates(scanNet, devices)), pass = People.Pass, url = KdgNetScanner.Near.Url(set.ShareUrl != "" ? set.ShareUrl : App.ShareTo); if (body == null) return;
            nearBusy = true; bool ok = false;
            try { ok = await Task.Run(() => KdgNetScanner.Near.Ask(url, body, pass, gen)); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            nearBusy = false; if (closing) return; if (ok) Rebuild(); if (gen != KdgNetScanner.Near.Turn && scanner == null) AskNear();      // ответ отброшен из-за смены роутера - спросить уже о новой сети
        }
        /// <summary>Роутер сети для обмена: при каждом сканировании (из Run, уже с новым era) дважды MAC шлюза. Пока ответа нет, обмен стоит (Near.Checking).</summary>
        async void CheckRouter(Adapter net, bool full)
        {
            string key = net == null ? "" : net.Sign;
            if (key != routerNet) { routerNet = key; KdgNetScanner.Near.Reset(); }
            if (net == null || net.Vpn || !net.HasGateway || !net.Contains(net.Gateway)) return;
            int n = KdgNetScanner.Near.Begin(), at = era; uint gw = net.Gateway; string mac = null; var mine = new HashSet<string>();
            try
            {
                mac = await Task.Run(() =>
                {
                    foreach (var c in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()) { byte[] b = c.GetPhysicalAddress().GetAddressBytes(); if (b.Length == 6) mine.Add(BitConverter.ToString(b)); }
                    int slow; if (int.TryParse(Environment.GetEnvironmentVariable("KDG_TEST_ARP_DELAY_MS"), out slow) && slow > 0 && slow <= 300000) System.Threading.Thread.Sleep(slow);      // только для испытаний: роутер отвечает позже конца сканирования
                    string a = Scanner.Arp(gw, net); System.Threading.Thread.Sleep(300); string b2 = Scanner.Arp(gw, net);
                    return a != null && a == b2 ? a : null;      // два ответа должны совпасть
                });
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            if (closing) return;
            bool done = KdgNetScanner.Near.Done(n, at == era ? mac : null, mine, net, devices); Rebuild();
            if (done && scanner == null) AskNear();      // спрашиваем только после итоговой проверки законченного прохода
        }

        int asking; bool Sending => asking > 0 || Out.Busy;
        bool whole, dropped, askBusy;
        /// <summary>Сканирование или отправка закончились: предложить поделиться и спросить общую базу о неузнанных.</summary>
        void Settled() { ShowOffer(); AskServer(false); }

        /// <summary>Спросить общую базу об устройствах, которых нет во встроенных списках: только если человек её подключил. byHand - он сам попросил: тогда говорим о любом исходе.</summary>
        async void AskServer(bool byHand)
        {
            if (!Asks || askBusy || Sending || scanner != null) return;
            if (!Settings.MayFetch()) { if (byHand) state.Text = "Настройки сейчас заняты другой программой. Повторите через минуту."; return; }
            List<Answers.Note> l = Answers.Due(devices, byHand);
            if (l.Count == 0) { if (byHand) state.Text = Answers.Rest > 0 ? Answers.RestText : "Новых вопросов к общей базе KDG нет."; return; }
            askBusy = true; Lamp(); if (byHand) state.Text = "Спрашиваю общую базу KDG...";
            var got = Answers.Got.Failed; try { got = await Task.Run(() => Answers.Ask(l, false)); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            askBusy = false; if (closing) return; Rebuild(); Lamp(); ShowOffer(); if (got == Answers.Got.Nothing) return;
            var asked = new HashSet<string>(l.Select(q => q.Key)); int n = devices.Count(d => d.Online && FromPeople(d, Kind.What(d)) != null && Answers.About(d) != null && asked.Contains(Answers.About(d).Key));
            string said = n > 0 ? Lang.F("Общая база KDG подсказала {0} {0|модель|модели|моделей}.", n) : got == Answers.Got.Members ? Lang.T(Answers.MembersText) : got == Answers.Got.Failed ? Lang.T("Общая база KDG не ответила, сканер попробует ещё раз.") : got == Answers.Got.Later ? Lang.T(Answers.RestText) : Lang.T("Общая база KDG ничего нового об этих устройствах не подсказала.");
            if (byHand) state.Text = said; else if (n > 0 && scanner == null) state.Text = Lang.T(state.Text) + " " + said;
            if (got == Answers.Got.Ok && l.Count >= 50) AskServer(false);      // устройств больше, чем входит в один вопрос
        }

        Outbox outbox;
        /// <summary>Отправка ответов: порядок, согласие и повтор - в Outbox, здесь только окно.</summary>
        Outbox Out => outbox ??= new Outbox
        {
            Ui = a => Ui(() => { if (!closing) a(); }), Rows = () => memory.Concat(devices), Url = () => set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, On = () => BaseOn, Joined = () => Settings.Yes(set.Vote, VoteTo),
            Shine = Lamp, Say = s => state.Text = s, Save = () => SaveList(), Thanks = Thanks, Ended = Settled, Denied = () => { SaveSettings(); SyncNear(); },
            Ask = async next => { if (set.Vote == "") { asking++; try { await AskVote(this); } finally { asking--; } } if (!closing) next(); }
        };

        // was - запись общей базы, вместо которой человек назвал свою модель: "нет" о ней уходит только после новой модели, а не рядом с ней.
        async Task OfferShare(Window owner, Device d, string[] was = null, string start = null, int? stamp = null)      // start - метка на момент, когда человек начал исправлять
        {
            if (!d.CanShare || !BaseOn) return;
            if (was != null && (!d.Answered || People.Same(was, d.Brand, d.Model))) was = null;
            int refused = stamp ?? Settings.Stamp(set.Refused); string tag = start ?? KdgNetScanner.Near.TagFor(d);      // метку фиксируем до окна: что показали, то и уйдёт, и "нет" о прежней модели - с той же
            var parts = new List<Part>(); List<string[]> r = KdgNetScanner.Share.Record(d); string body = r == null ? "" : KdgNetScanner.Share.Body(r), url = Out.Url();
            if (r != null && body != d.Shared && KdgNetScanner.Share.Allowed(url))
            {
                string[] row = Inventory.Had(d); bool near = KdgNetScanner.Share.WithTag(r, tag), agreed; asking++;
                try { agreed = await ShareQuestion(owner, r, new Uri(url).AbsoluteUri, near); } finally { asking--; }
                if (closing) return;
                if (agreed) parts.Add(new Part { D = d, Row = row, Url = url, Body = body, Tag = near ? tag : "", Refused = refused });
                else { set.OfferSkip = Offer.Skip(set.OfferSkip, r); Out.Drop(new[] { Offer.Sent(body) }); SaveSettings(); }
            }
            if (was != null) await Told(owner, d, was, null, tag, parts, refused); else if (parts.Count > 0) Out.Send(parts); else Settled();
        }

        /// <summary>Перестал участвовать: всё, что не ушло, стираем. Вызывать после сохранения настроек.</summary>
        void DropUnsent() { Out.Clear(); }

        /// <summary>Запись общей базы, из которой взято показанное название; null - название не оттуда.</summary>
        static string[] FromPeople(Device d, string shown)
        {
            if (d.Answered) return null;
            Hit h = Library.Find(d); return h != null && h.Row != null && h.Text == shown ? h.Row : null;
        }

        // first - что уйдёт раньше: новая модель, которую человек вписал сам
        async Task Told(Window owner, Device d, string[] was, string[] now, string tag = null, List<Part> first = null, int? stamp = null)      // tag - метка, зафиксированная в начале исправления
        {
            int refused = stamp ?? Settings.Stamp(set.Refused);      // до записи списка: ответ дан сейчас, а с новой моделью - до её окна
            bool no = was != null && !ReferenceEquals(was, now); string[] had = Inventory.Had(d); List<Part> parts = first ?? new List<Part>();
            foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac))
            {
                if (no) x.Not = People.Deny(x.Not, was[1], was[2]);
                if (now != null && Inventory.Takes(x, d, had)) { x.What = now[0]; x.Brand = now[1]; x.Model = now[2]; }      // ответ другой строки MAC не заменяем (Джон 1389)
            }
            d.IsNew = false; SaveList(); SyncBase();
            string url = Out.Url(); if (!BaseOn || !d.CanShare || !KdgNetScanner.Share.Allowed(url)) return;
            if (parts.Count == 0 && (set.Vote == "" || set.Vote.StartsWith("yes") && !Out.Joined()))      // перед новой моделью не спрашиваем: спросим, когда она дойдёт
            {
                asking++; try { await AskVote(owner.IsVisible ? owner : this); } finally { asking--; }
                if (closing) return;      // номер отказа - на момент ответа: отказались, пока решали об участии, - ответ не уйдёт
            }
            if (parts.Count == 0 && !Out.Joined()) { state.Text = "Ответ записан на этом компьютере."; return; }
            tag ??= KdgNetScanner.Near.TagFor(d);
            if (now != null) parts.Add(new Part { D = d, Vote = true, Row = now, Url = url, Body = KdgNetScanner.Share.Vote(now, true), Tag = tag, Refused = refused });      // сначала верная модель: если дойдёт только половина, она не навредит
            if (no) parts.Add(new Part { D = d, Vote = true, No = true, Row = was, Url = url, Body = KdgNetScanner.Share.Vote(was, false), Tag = tag, Refused = refused });
            Out.Send(parts);
        }

        void AddYesNo(ItemsControl m, Device d)
        {
            string shown = Kind.What(d); uint ip = d.Ip; string mac = d.Mac;      // что человек видел, когда открыл меню
            Func<bool> still = () => Kind.What(d) == shown && d.Ip == ip && d.Mac == mac && devices.Contains(d);
            string[] row = FromPeople(d, shown); List<string[]> other = People.Others(d, 5); if (row != null) other.RemoveAll(x => People.Same(row, x[1], x[2]));
            MenuItem yes = Item("Да, это " + Kind.Up(shown), async () => { if (!still()) await Answer(this, d); else if (row != null) await Told(this, d, row, row); else await Confirm(d); }); yes.Icon = new TextBlock { Text = "✓", Foreground = new SolidColorBrush(Look.Play) }; m.Items.Add(yes);
            Answers.Note more = Asks ? Answers.Wants(d) : null; bool bare = row == null && other.Count == 0 && more == null;      // more - варианты есть у сервера, их ещё не спрашивали
            MenuItem no = Item(bare ? "Нет, это другое..." : "Нет, это другое", null); no.Icon = new TextBlock { Text = "✕", Foreground = new SolidColorBrush(Look.Stop) }; m.Items.Add(no);
            if (bare) { no.Click += async (s, e) => { await Answer(this, d); }; return; }
            void Fill()
            {
                no.Items.Clear();
                foreach (string[] x in other) { string[] pick = x; no.Items.Add(Item(People.Shown(d, pick), async () => { if (still()) await Told(this, d, row, pick); })); }
                if (more != null) { MenuItem wait = Item("Спрашиваю общую базу KDG...", null); wait.IsEnabled = false; no.Items.Add(wait); }
                no.Items.Add(Item("Впишу сам...", async () => { await Answer(this, d, still() ? row : null); }));
                if (row != null) no.Items.Add(Item("Точно не это, а что это, не знаю", async () => { if (still()) await Told(this, d, row, null); }));
            }
            Fill(); if (more == null) return; bool sent = false;
            no.SubmenuOpened += async delegate      // спрашиваем, только когда человек открыл варианты
            {
                if (sent) return; sent = true;
                try { await Task.Run(() => Answers.Ask(new List<Answers.Note> { more }, true)); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                if (closing) return; more = null; other = People.Others(d, 5); if (row != null) other.RemoveAll(x => People.Same(row, x[1], x[2])); Fill();
            };
        }

        async Task Confirm(Device d)
        {
            string what, brand, model;
            if (!QuickAnswer(d, out what, out brand, out model)) { await Answer(this, d); return; }
            string[] had = Inventory.Had(d); foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac).ToList()) if (Inventory.Takes(x, d, had)) { x.What = what; x.Brand = brand; x.Model = model; }
            d.IsNew = false;
            SaveList(); SyncBase(); await OfferShare(this, d);
        }

        /// <summary>Ответ ровно из того, что человек видит в строке. Нельзя однозначно (два вида через "или", вид не из списка,
        /// марка или модель, которых в строке нет) - false, и откроется обычное окно</summary>
        static bool QuickAnswer(Device d, out string what, out string brand, out string model)
        {
            what = brand = model = "";
            string g = Kind.Guess(d), shown = Kind.What(d);
            if (shown == "" || System.Text.RegularExpressions.Regex.IsMatch(shown, @"\bили\b|/|^похоже|^возможно|^есть |^техника ")) return false;
            Hit h = Library.Find(d);
            bool lib = h != null && !h.Weak && h.Text != "" && shown == h.Text && Library.Better(d, g) == h.Text;      // строку уточнила открытая база: вид, марка и модель - из неё
            what = shown == Kind.Provider ? "Роутер провайдера" : Base.KindOf(lib ? h.Kind : g);
            if (what == "" || what == "Другое") return false;
            if (lib && h.Caught) return false;      // модель из текста устройства человек впишет сам, в окне
            if (lib) { brand = h.Brand; model = h.Model; }
            bool apple = System.Text.RegularExpressions.Regex.IsMatch(shown, @"\biP(hone|ad)\b");      // iPhone и iPad - всегда Apple, даже если слова Apple в строке нет
            if (!lib) { string b = apple ? "Apple" : Base.BrandOf(d.Vendor); if (b != "" && (apple || shown.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0)) brand = b; }
            if (brand != "" && !(apple && brand == "Apple") && shown.IndexOf(brand, StringComparison.OrdinalIgnoreCase) < 0) brand = model = "";
            if (model != "" && (shown.IndexOf(model, StringComparison.OrdinalIgnoreCase) < 0 || Base.Check(model, brand, d) != "")) return false;
            return true;
        }

        readonly object baseGate = new object();
        async void SyncBase()
        {
            Base.Own(memory); Base.Stale = false; Kind.Refresh(); Rebuild(); map?.Fresh();
            string dir = set.BaseDir;
            string err;
            try { err = await Task.Run(() => { lock (baseGate) return Base.Sync(dir); }); }
            catch (Exception ex) { err = "Общая папка базы: " + ex.Message; }
            if (!BaseOn) return;
            Kind.Refresh(); Rebuild(); if (err != "") state.Text = err;
        }
    }
}
