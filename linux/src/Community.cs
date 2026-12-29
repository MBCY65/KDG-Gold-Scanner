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
        bool Proving => !proved || peopleBusy && !thanked;
        bool thanked;      // базу качаем в благодарность за ответ: огонёк в это время говорит об ответе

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
            if (People.Off == BaseOn) { People.Off = !BaseOn; if (!closing) Rebuild(); }
            lamp.IsVisible = BaseOn;
            SendLight light = Out.Light; bool blinks = Proving || light.Blinks;
            if (!BaseOn || !blinks) lampBlink.Stop();
            if (!BaseOn) return;
            if (light.Failed && !light.Blinks && Out.Count == 0) light.Failed = false;      // неотправленного не осталось
            if (blinks && !lampBlink.IsEnabled) { lampTicks = 0; lampBlink.Start(); }
            bool helper = Gets;
            int s = People.State(helper), hue = light.Blinks || !Proving ? light.Hue(s) : 1;
            Color color = hue == 0 ? Color.FromRgb(0, 225, 60) : hue == 1 ? Color.FromRgb(255, 200, 0) : Color.FromRgb(245, 30, 30);
            if (set.Glow == 2) color = Look.Mix(color, Colors.Black, .4);
            if (blinks && (light.Blinks ? light.Dark : lampTicks % 2 == 1) && set.Glow != 3) color = Look.Mix(color, Colors.Black, .85);
            bulb.Fill = new RadialGradientBrush
            {
                GradientOrigin = new RelativePoint(.32, .25, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Look.Mix(color, Colors.White, .6), 0), new GradientStop(color, .5), new GradientStop(Look.Mix(color, Colors.Black, .45), 1) }
            };
            string day = s == 2 ? "" : Dates.Day(People.Date), t = s == 0 && helper ? Lang.F("База устройств проверена {0}, новее нет. Нажмите, чтобы проверить сейчас.", Dates.Day(People.Seen)) : s == 0 ? Lang.F("База устройств от {0}, обновлённая. Нажмите, чтобы узнать больше.", day) : s == 1 && Helps && !helper ? Lang.F("База устройств от {0}. Ответьте \"Да\" или \"Нет\" о модели или назовите устройство, и обновлённая будет приходить каждый день.", day) : s == 1 ? Lang.F("База устройств от {0}. Участники сообщества получают обновлённую каждый день. Нажмите, чтобы узнать больше.", day) : Lang.T("Обновлённой базы устройств пока нет, сканер попробует получить её ещё раз. Нажмите, чтобы узнать больше.");
            string holds = Library.Holds(); if (holds != "") t += "\n\n" + holds;
            if (light.Sending) t = Lang.T("Отправляю ответ в общую базу...");
            else if (light.Failed && Out.Count > 0) t = Lang.T(Outbox.Saved);
            else if (light.Accepted && s != 0 && !Proving) t = Lang.T("Спасибо! Ваш ответ учтён в общей базе.");
            else if (Proving) t = Lang.T("Проверяю, есть ли обновлённая база устройств...");
            ToolTip.SetTip(lamp, t);
        }

        async void AskBase()
        {
            if (!BaseOn) return; if (Helps && !People.HasPass) await Ask.Say(this, Lang.T("Вы участвуете в сообществе, спасибо.") + "\n\n" + Lang.T("Достаточно одного ответа, дальше обновлённая база приходит каждый день сама, пока вы участвуете.") + "\n\n" + Lang.T("Как ответить: правая кнопка мыши на устройстве. Пока ответа нет, приходит обычный выпуск."));
            if (Helps || await AskVote(this, false)) Fresh(true, true);
            else Fresh(true);
        }

        // Ручная проверка не теряется, если в это время загружается обычный выпуск.
        async void Fresh(bool now = false, bool manual = false)
        {
            Lamp();
            if (!BaseOn) return;
            if (peopleBusy) { peopleAsked |= manual; peopleLater |= now && !manual; return; }
            bool helper = Gets;
            if (!manual && ((!now && People.Resting) || !People.Due(helper))) return;
            if (!Settings.MayFetch())
            {
                if (manual) state.Text = "Настройки сейчас заняты другой программой. Повторите через минуту.";
                return;
            }
            peopleBusy = true; if (!thanked) Out.Light.Accepted = false; Lamp();
            if (manual) state.Text = "Скачиваю общую базу устройств...";
            string err = null;
            try { await Task.Run(() => People.Update(helper)); }
            catch (System.Net.WebException ex) { err = ex.Message; ex.Response?.Close(); }
            catch (Exception ex) { err = ex.Message; }
            peopleBusy = thanked = false;
            if (!BaseOn) return;
            Kind.Refresh(); Rebuild(); Lamp();
            if (manual)
            {
                state.Text = err == null ? "Общая база устройств обновлена: " + Dates.Day(People.Date) + ", устройств " + People.Count : "Общая база устройств не обновлена";
                if (err != null) Say("Общая база устройств не обновлена:\n" + err + "\n\nПрежняя база цела и работает. Проверьте интернет и не закрыт ли программе выход в файрволе: нужен адрес feedback.kdggold.eu, порт 443.");
            }
            if (peopleAsked || peopleLater)
            {
                bool asked = peopleAsked; peopleAsked = peopleLater = false;
                Fresh(true, asked);
            }
        }

        void HelpBase(MenuItem help)
        {
            var participate = Item("Пользоваться общей базой устройств", () =>
            {
                set.Participate(!BaseOn);
                SaveSettings(); SyncNear(); KdgNetScanner.Near.Forget(); DropUnsent();
                peopleLater = peopleAsked = false;
                Fresh(true);
            });
            participate.ToggleType = MenuItemToggleType.CheckBox;
            ToolTip.SetTip(participate, Lang.T("Без этой галочки отключены и загрузка базы, и отправка ответов."));
            help.Items.Add(participate);
            var get = Item("Обновить общую базу устройств", AskBase);
            var give = Item("Участвовать в общей базе устройств", async () =>
            {
                if (Helps) { set.Refuse(); SaveSettings(); SyncNear(); KdgNetScanner.Near.Forget(); DropUnsent(); Rebuild(); Fresh(true); }
                else await AskVote(this);
            });
            give.ToggleType = MenuItemToggleType.CheckBox;
            ToolTip.SetTip(give, Lang.T("Ваши \"да\" и \"нет\" о моделях из общей базы уходят сразу, без окна, а обновлённая база скачивается раз в день") + ". " + Lang.T("Достаточно одного ответа, дальше обновлённая база приходит каждый день сама, пока вы участвуете."));
            var again = Item(Outbox.Menu, () => Out.Again());
            help.SubmenuOpened += delegate { again.IsVisible = Out.Count > 0; again.IsEnabled = !Sending; participate.IsChecked = BaseOn; get.IsEnabled = give.IsEnabled = BaseOn; give.IsChecked = Helps; };
            help.Items.Add(get); help.Items.Add(give); help.Items.Add(again);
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
            p.Children.Add(Paragraph("Ответ сам попадает в общую базу, когда так же ответят люди из нескольких разных сетей. Участники сообщества получают её обновлённой каждый день: меню Справка, \"Участвовать в общей базе устройств\"."));
            p.Children.Add(Paragraph(near ? Lang.F("Уйдёт то, что в таблице, и отпечаток роутера для обмена в вашей сети. Получатель: {0}", to) : Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to)));
            p.Children.Add(Sends(r));
            p.Children.Add(Paragraph(NeverSent));
            return Question(owner, "Поделиться с другими?", p, "Отправить", "Не отправлять");
        }

        string VoteTo { get { Uri u; return Uri.TryCreate(set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, UriKind.Absolute, out u) ? u.AbsoluteUri : "?"; } }      // полный адрес: другой порт или путь - другой получатель
        bool Helps { get { return BaseOn && set.Vote == "yes " + VoteTo && Settings.Helps(VoteTo); } }

        /// <summary>Ежедневную базу сервер отдаёт по талону, а талон даёт за ответ.</summary>
        bool Gets { get { return People.HasPass && Helps; } }
        void Thanks() { if (!Gets) return; state.Text = Lang.T(state.Text) + " " + Lang.T("Теперь обновлённая база приходит каждый день."); thanked = true; Fresh(true); if (!peopleBusy) thanked = false; }

        async Task<bool> AskVote(Window owner, bool fetch = true)
        {
            if (!BaseOn || !owner.IsVisible) return false;
            string recipient = VoteTo; set.Renew();
            string have = People.Date == DateTime.MinValue ? "" : Lang.F("У вас база от {0}.", Dates.Day(People.Date)) + " ";
            string message = "Участвовать в общей базе устройств?\n\nЭтот сканер бесплатный и без рекламы.\n\nЭту базу устройств сообщество собирает вместе. Участники получают обновлённую базу каждый день. Чтобы участвовать, анонимно поделитесь информацией о марках и моделях устройств своей сети. Вместе с ней передаются технические признаки, по которым сканер узнаёт такие же устройства. Ваше имя и ваши названия устройств никуда не передаются.\n\nВы назвали модель, которой нет в базе, и её узнают сканеры других людей. Они назвали свою, и её узнает ваш. Чем больше участников, тем больше устройств определяется у вас.\n\n" + have + Lang.T("Остальные получают обычный выпуск базы, он выходит реже.") + " " + Lang.T("Достаточно одного ответа, дальше обновлённая база приходит каждый день сама, пока вы участвуете.")
                + "\n\nВаши \"да\" и \"нет\" уходят сразу, а с ними вид, производитель и модель устройства, первая половина его MAC-адреса, порты и службы, версия программы. О новой модели сначала покажем, что уйдёт. Адреса, имена и список вашей сети не уходят. Если сканер узнал в вашей сети всё, он сообщит базе только это и версию программы.\n" + Lang.T(NearText) + "\nСервер, как любой сайт, видит ваш адрес в интернете, и хостинг ведёт технический журнал запросов. С ответом сохраняется не адрес, а только отметка, что из этой сети о модели уже отвечали.\nПолучатель: " + VoteTo + "\n\nПередумать можно в любой момент: меню Справка.";
            bool yes = await Question(owner, App.Title, Paragraph(message), "Участвовать", "Не сейчас");
            if (!BaseOn || recipient != VoteTo) return false;
            if (yes) set.Vote = "yes " + recipient; else set.Refuse(); set.NearTold = true;
            SaveSettings(); SyncNear(); if (!yes) { KdgNetScanner.Near.Forget(); DropUnsent(); } Lamp(); if (fetch) Fresh(true); Settled();
            return yes && set.Vote != "no";
        }

        // ---------- обмен названиями в одной сети (как в версии для Windows) ----------
        const string NearText = "При следующем обмене второй компьютер этой же сети сможет предложить названия, которые вы дали здесь, и наоборот, ещё до подтверждения другими людьми. Для этого с ответом и с вопросом сканер передаёт серверу отпечаток MAC-адреса роутера (сам MAC не передаётся), а о неузнанных устройствах спрашивает только первой половиной их MAC. Сервер 90 дней хранит с моделью отметку, составленную из вашего адреса в интернете и отпечатка роутера: ни адреса, ни отпечатка в ней нет. Такие названия может увидеть каждый, кто за тем же роутером, поэтому они только предлагаются вопросом \"Да или нет\".";
        bool nearBusy, nearAsking; string routerNet = "";
        /// <summary>Обмен включён только у помощника, который о нём знает.</summary>
        void SyncNear() { KdgNetScanner.Near.Sweep(); bool on = KdgNetScanner.Near.Enabled && Gets && BaseOn && set.NearTold; KdgNetScanner.Share.Near = KdgNetScanner.Near.Enabled && Helps && set.NearTold; if (KdgNetScanner.Near.On != on) { KdgNetScanner.Near.On = on; Library.Forget(); } }
        /// <summary>После сканирования: спросить сервер, что назвали на других компьютерах этой сети. Не чаще раза в 20 минут.</summary>
        async void AskNear()
        {
            if (!KdgNetScanner.Near.Enabled || !Gets || !BaseOn || nearBusy || nearAsking || closing || !Settings.MayFetch()) { SyncNear(); return; }      // обмен через сервер выключен (Тим 22.12)
            if (scanner != null || KdgNetScanner.Near.Checking) return;      // ждём и конца сканирования, и проверки роутера
            if (!set.NearTold)      // кто согласился помогать до этой версии, об обмене ещё не знает: один раз спросить
            {
                if (!IsVisible || WindowState == WindowState.Minimized || Sending) return;
                nearAsking = true; bool keep;
                try { keep = await Question(this, App.Title, Paragraph(Lang.T("Новое в общей базе") + "\n\n" + Lang.T(NearText) + "\n\n" + Lang.T("Если не хотите, можно перестать участвовать: тогда и это не работает.")), "Участвовать дальше", "Не участвовать"); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return; }
                finally { nearAsking = false; }
                if (closing || !Helps) return;      // пока человек читал, окно закрыли или помощь выключили
                set.NearTold = true; if (!keep) set.Refuse(); SaveSettings();      // после ответа: закрыли программу на вопросе - спросим снова
                if (!keep) { SyncNear(); KdgNetScanner.Near.Forget(); DropUnsent(); Lamp(); Rebuild(); return; }
            }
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
        bool whole, dropped, settling;
        DateTime settled;

        async void Settled()
        {
            ShowOffer();
            if (!whole || settling || Sending || scanner != null || !BaseOn || People.HasPass) return;
            TimeSpan ago = DateTime.UtcNow - settled; if (ago >= TimeSpan.Zero && ago < TimeSpan.FromHours(1)) return;
            List<Device> here = devices.Where(d => d.Online).ToList(); if (here.Count == 0 || here.Any(d => d.Doubt || Kind.What(d) == "") || !Helps) return;
            settling = true; settled = DateTime.UtcNow; string url = set.ShareUrl != "" ? set.ShareUrl : App.ShareTo;
            string to = VoteTo; int refused = set.Refused;
            Reply r; try { r = await Task.Run(() => KdgNetScanner.Share.Send(url, KdgNetScanner.Share.AllKnown(), "", () => Settings.Consent(to, true, refused))); } catch (Exception ex) { r = new Reply { Error = ex.Message }; }
            settling = false;
            if (!closing && r.Error == "" && !r.Denied && Gets) { state.Text = "Теперь обновлённая база приходит каждый день."; Fresh(true); }
        }

        Outbox outbox;
        /// <summary>Отправка ответов: порядок, согласие и повтор - в Outbox, здесь только окно.</summary>
        Outbox Out => outbox ??= new Outbox
        {
            Ui = a => Ui(() => { if (!closing) a(); }), Rows = () => memory.Concat(devices), Url = () => set.ShareUrl != "" ? set.ShareUrl : App.ShareTo, On = () => BaseOn, Joined = () => set.Vote == "yes " + VoteTo,
            Shine = Lamp, Say = s => state.Text = s, Save = () => SaveList(), Thanks = Thanks, Ended = Settled, Denied = () => { SaveSettings(); SyncNear(); },
            Ask = async next => { if (set.Vote == "") { asking++; try { await AskVote(this); } finally { asking--; } } if (!closing) next(); }
        };

        // was - запись общей базы, вместо которой человек назвал свою модель: "нет" о ней уходит только после новой модели, а не рядом с ней.
        async Task OfferShare(Window owner, Device d, string[] was = null, string start = null)      // start - метка на момент, когда человек начал исправлять
        {
            if (!d.CanShare || !BaseOn) return;
            if (was != null && (!d.Answered || People.Same(was, d.Brand, d.Model))) was = null;
            string tag = start ?? KdgNetScanner.Near.TagFor(d);      // метку фиксируем до окна: что показали, то и уйдёт, и "нет" о прежней модели - с той же
            var parts = new List<Part>(); List<string[]> r = KdgNetScanner.Share.Record(d); string body = r == null ? "" : KdgNetScanner.Share.Body(r), url = Out.Url();
            if (r != null && body != d.Shared && KdgNetScanner.Share.Allowed(url))
            {
                string[] row = Inventory.Had(d); bool near = KdgNetScanner.Share.WithTag(r, tag), agreed; asking++;
                try { agreed = await ShareQuestion(owner, r, new Uri(url).Host, near); } finally { asking--; }
                if (closing) return;
                if (agreed) parts.Add(new Part { D = d, Row = row, Url = url, Body = body, Tag = near ? tag : "", Refused = Settings.Stamp(set.Refused) });
                else { set.OfferSkip = Offer.Skip(set.OfferSkip, r); Out.Drop(new[] { Offer.Sent(body) }); SaveSettings(); }
            }
            if (was != null) await Told(owner, d, was, null, tag, parts); else if (parts.Count > 0) Out.Send(parts); else Settled();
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
        async Task Told(Window owner, Device d, string[] was, string[] now, string tag = null, List<Part> first = null)      // tag - метка, зафиксированная в начале исправления
        {
            int refused = Settings.Stamp(set.Refused);      // до записи списка: ответ дан сейчас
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
                if (closing) return; refused = Settings.Stamp(set.Refused);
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
            MenuItem no = Item(row == null && other.Count == 0 ? "Нет, это другое..." : "Нет, это другое", null); no.Icon = new TextBlock { Text = "✕", Foreground = new SolidColorBrush(Look.Stop) }; m.Items.Add(no);
            if (row == null && other.Count == 0) { no.Click += async (s, e) => { await Answer(this, d); }; return; }
            foreach (string[] x in other) { string[] pick = x; no.Items.Add(Item(Base.Shown(pick), async () => { if (still()) await Told(this, d, row, pick); })); }
            no.Items.Add(Item("Впишу сам...", async () => { await Answer(this, d, still() ? row : null); }));
            if (row != null) no.Items.Add(Item("Точно не это, а что это, не знаю", async () => { if (still()) await Told(this, d, row, null); }));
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
