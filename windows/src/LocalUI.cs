// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace KdgNetScanner
{
    // Окна можно закрывать и открывать. Срок жизни обмена задаёт главное окно.
    sealed class LocalUI : IDisposable
    {
        internal const string Title = "Обмен в моей сети";
        internal const string Switch = "Обмениваться названиями с моими компьютерами в этой сети";
        internal const string About = "Только ваши названия, место и указанная вами модель. Для совпадения нужен MAC. В интернет ничего не уходит.";
        internal const string Also = "Передавать также комментарии";
        internal const string Portable = "Переносная версия только подключается сама. Начните соединение с этого ПК.";
        internal const string Add = "Добавить компьютер";
        internal const string Manual = "IP вручную";
        internal const string Connect = "Подключиться";
        internal const string Compare = "Сравните цифры на двух экранах. Если они совпадают, нажмите Разрешить на обоих ПК. Вы добавите всю группу этого компьютера.";
        internal const string Allow = "Разрешить", Decline = "Отказаться";
        internal const string Own = "Сделать своим";
        internal const string Retry = "Начать заново";
        internal const string Leave = "Выйти из группы и начать заново";
        internal const string ResetPrompt = "Заменить ключ и забыть всю группу на этом ПК? Для обмена понадобится новое знакомство.";
        internal const string Keep = "Оставить в группе. Все ПК без галочки будут исключены навсегда.";
        internal const string Partial = "Забыть незавершённое знакомство с {0}?";
        internal const string Public = "К этому ПК другие подключиться не могут: сеть отмечена в Windows как общественная. Этот ПК сам подключается к остальным. Чтобы и к нему подключались, сделайте сеть частной: Параметры - Сеть и Интернет - свойства подключения - Частная.";
        internal const string Unknown = "Не удалось узнать категорию сети Windows.";
        internal const string Forget = "Забыть {0} во всей группе? Вернуть этот ключ нельзя.";
        const string Missing = "Второй компьютер не найден. Проверьте, что на нём открыт сканер. Проверьте брандмауэр и изоляцию Wi-Fi.";
        const string Failed = "Сопряжение прервано. Нажмите Добавить компьютер на обоих ПК и повторите.";
        const string Storage = "Проверьте доступ к профилю и списку устройств. Закройте вторую копию сканера.";
        const string Network = "Проверьте подключение к частной сети и брандмауэр (TCP и UDP 48138).";
        const string Ready = "Нажмите Добавить компьютер и на втором ПК. На подключение есть 90 секунд.";
        internal string Status = "", Code = "", Peer = "";
        internal bool On, Comments, Starting, Adding, Busy;
        internal readonly Dictionary<IPAddress, string> Found = new Dictionary<IPAddress, string>();
        internal event Action Render, ShowCode;
        readonly Action<Action> post;
        readonly Action<string> notice;
        readonly Action refresh;
        readonly Func<Adapter> selected;
        internal bool Running { get { return net != null && !Starting; } }
        internal bool CanRetry { get { return Adding || Running && !Busy && Status == Failed; } }
        internal bool CanConnect { get { return Running && !Busy && (Adding || Group.Any()); } }
        readonly List<Device> memory;
        readonly HashSet<Device> found = new HashSet<Device>();
        readonly Dictionary<string, DateTime> times = new Dictionary<string, DateTime>();
        string ticket, file;
        LocalNet net;
        int attempt, generation;
        bool disposed;

        internal LocalUI(List<Device> all, Action<Action> ui, Action<string> hint, Action rebuild, Func<Adapter> adapter)
        {
            memory = all;
            post = ui;
            notice = hint;
            refresh = rebuild;
            selected = adapter;
        }

        internal void Load()
        {
            try
            {
                file = Path.Combine(LocalKey.DirectoryName, "local-ui.xml");
                if (!File.Exists(file)) return;
                var doc = XElement.Load(file);
                if ((string)doc.Attribute("list") != Store.FileName) return;
                foreach (var e in doc.Elements("pc")) times[(string)e.Attribute("id")] = (DateTime)e.Attribute("time");
                Comments = (bool)doc.Attribute("comments");
                if ((bool)doc.Attribute("on")) Start(true);
            }
            catch (Exception)
            {
                Comments = false;
                Status = Storage;
            }
        }

        void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Local.WriteFile(file, new XElement("ui", new XAttribute("list", Store.FileName),
                new XAttribute("on", On), new XAttribute("comments", Comments),
                times.Select(t => new XElement("pc", new XAttribute("id", t.Key), new XAttribute("time", t.Value)))));
        }

        internal IEnumerable<Local.Member> Group
        {
            get { return net == null ? new Local.Member[0] : net.Members.Where(m => m.Id != net.Id && !m.Deleted); }
        }

        internal string AdapterId { get { var a = selected(); return a == null ? null : a.Id; } }

        internal static string Fingerprint(string id)
        {
            return string.Join("-", Enumerable.Range(0, 4).Select(i => id.Substring(4 * i, 4)));
        }

        internal Roster ReadGroup()
        {
            Local.Member[] members;
            LocalBook.Invitation[] invitations;
            string[] excluded;
            net.ReadGroup(out members, out invitations, out excluded);
            return new Roster(net.Id, net.Name, members, invitations, excluded);
        }

        internal sealed class Roster
        {
            internal const string Warning = "В группе уже есть компьютер с таким именем. Сверьте отпечаток";
            internal const string Duplicate = "Имя совпадает";
            internal readonly Local.Member[] Members;
            internal readonly LocalBook.Invitation[] Invitations;
            internal readonly string Self;
            readonly HashSet<string> duplicates;

            internal Roster(string id, string name, Local.Member[] members, LocalBook.Invitation[] invitations, string[] excluded = null)
            {
                Members = members;
                Invitations = invitations;
                var names = members.Select(m => m.Name).Concat(invitations.Select(q => q.Name)).Concat(new[] { name });
                duplicates = new HashSet<string>(names.GroupBy(PlainName, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
                duplicates.UnionWith((excluded ?? new string[0]).Concat(invitations.Select(q => q.Removed)).Select(PlainName));
                Self = Lang.F("Отпечаток этого ПК - {0}", Fingerprint(id)) + Mark(name);
                if (members.Any(m => duplicates.Contains(PlainName(m.Name)))) Self += "\n" + Lang.T(Warning);
            }

            static string PlainName(string name)
            {
                return new string(Story.Plain(name).Where(c => Char.GetUnicodeCategory(c) !=
                    System.Globalization.UnicodeCategory.Format).ToArray()).Trim().Normalize();
            }

            string Mark(string name)
            {
                return duplicates.Contains(PlainName(name)) ? "  [" + Lang.T(Duplicate) + "]" : "";
            }

            internal string Identity(Local.Member member)
            {
                return PlainName(member.Name) + "  [" + Fingerprint(member.Id) + "]" + Mark(member.Name);
            }

            internal string Question(LocalBook.Invitation q)
            {
                string name = PlainName(q.Name);
                var via = q.Via.Select(PlainName).ToArray();
                string route = via.Length == 0 ? Lang.T("Кто добавил этот ПК, неизвестно. Сверьте отпечаток.") :
                    via.Length == 1 ? Lang.F("Добавлен {0}.", via[0]) :
                    Lang.F("Добавлен {0} через {1}.", via[0], string.Join(Lang.Comma, via.Skip(1)));
                return Lang.F("Отпечаток ключа отправителя - {0}", Fingerprint(q.By)) + "\n" + route + "\n" +
                    (duplicates.Contains(name) ? Lang.T(Warning) + "\n" : "") +
                    Lang.F("Имя компьютер выбирает себе сам. Сверьте отпечаток на экране {0}. Не совпадает или сверить нельзя - нажмите \"Нет\"", name) + "\n" +
                    Lang.F("{0} исключил {1} и оставляет вас. Оставаться в группе с {0}?", name, PlainName(q.Removed));
            }

            internal string Exclusion(Local.Member target, string[] keep)
            {
                var others = Members.Where(m => m.Id != target.Id && !keep.Contains(m.Id)).Select(Identity).ToArray();
                return others.Length == 0 ? Lang.F("Будет исключён только {0}. Продолжить?", Identity(target)) :
                    Lang.F("Кроме {0} будут исключены: {1}. Продолжить?", Identity(target), "\n" + string.Join(",\n", others));
            }
        }

        internal void Answer(LocalBook.Invitation q, bool yes)
        {
            if (!Running) return;
            try { net.Answer(q, yes); Status = ""; }
            catch (Exception) { Status = Storage; }
            Apply();
            Update();
        }

        internal bool Half(string id) { return net != null && net.Half(id); }

        internal string Description(Roster roster, Local.Member m)
        {
            var who = net.AddedBy(m.Id);
            var by = net.Members.FirstOrDefault(x => x.Id == m.AddedBy);
            string author = who.Length > 0 ? Lang.F("Добавил - {0}", string.Join(", ", who.Select(Story.Plain))) :
                Lang.F("Подтвердил - {0}", Story.Plain(by == null ? "-" : by.Name));
            return roster.Identity(m) + "  " + author + "  " + Last(m.Id);
        }

        internal string Last(string id)
        {
            DateTime stamp;
            if (id == null) stamp = times.Values.DefaultIfEmpty().Max();
            else times.TryGetValue(id, out stamp);
            return stamp == DateTime.MinValue ? "-" : Dates.Full(stamp.ToLocalTime());
        }

        internal static string Short(string text)
        {
            if (text.Length <= 80) return text;
            return text.Substring(0, Char.IsHighSurrogate(text[58]) ? 58 : 59) + "... " + text.Substring(Char.IsLowSurrogate(text[text.Length - 16]) ? text.Length - 15 : text.Length - 16);
        }

        internal string Message { get { return string.Join("\n", Status.Split('\n').Select(Lang.T)); } }

        internal string Summary
        {
            get { return Lang.F("Получено названий - {0}. Последний обмен - {1}", net == null ? 0 : net.ReceivedNames, Last(null)); }
        }

        void Update()
        {
            if (Render != null) Render();
        }

        void Send(LocalNet source, Action callback)
        {
            post(delegate { if (!disposed && net == source) callback(); });
        }

        internal void Toggle(bool on)
        {
            if (on) { Start(false); return; }
            Stop();
            Status = "";
            try { Save(); } catch (Exception) { Status = Storage; }
            Apply();
            Update();
        }

        internal void Include(bool value)
        {
            if (!Running) return;
            Comments = value;
            Publish(true);
        }

        internal void NetworkChanged()
        {
            ClearScan();
            if (!On) return;
            Stop();
            Start(true);
        }

        async void Start(bool saved)
        {
            if (disposed || On || Starting) return;
            int current = ++generation;
            On = Starting = true;
            Status = "Проверяю...";
            Update();
            string error = Storage;
            try
            {
                if (!Store.Ready || file == null) throw new IOException();
                // Первичная подпись всей памяти может занять время. В рабочий поток идут только копии.
                var snapshot = memory.Select(d => new Device
                {
                    Mac = d.Mac, CustomName = d.CustomName, Place = d.Place, What = d.What,
                    Brand = d.Brand, Model = d.Model, Comment = Comments ? d.Comment : ""
                }).ToList();
                bool comments = Comments;
                var engine = await Task.Run(delegate
                {
                    var instance = new LocalNet(Environment.MachineName);
                    try { instance.Publish(snapshot, comments); return instance; }
                    catch { instance.Dispose(); throw; }
                });
                if (current != generation) { engine.Dispose(); return; }
                net = engine;
                engine.Changed += () => Send(engine, delegate { Apply(); Update(); });
                engine.Knock += ip => Send(engine, () => notice(Lang.F("Компьютер {0} хочет связаться, откройте Обмен в моей сети", ip)));
                engine.PairCode += (token, name, digits) => Send(engine, delegate
                {
                    if (!Adding || !engine.Pending(token)) { engine.Confirm(token, false); return; }
                    ticket = token;
                    Peer = Story.Plain(name) + "  " + engine.PairAddress;
                    Code = digits;
                    Status = "";
                    Busy = true;
                    Update();
                    if (ShowCode != null) ShowCode();
                });
                engine.PairFailed += () => Send(engine, delegate { if (Adding && !engine.PairOpen) Finish(Failed); });
                engine.Error += ex => Send(engine, delegate
                {
                    if (!Adding && !Busy && Status != Failed && Status != Missing)
                    {
                        Status = Missing;
                        Apply();
                        Update();
                    }
                });
                engine.Exchanged += (id, pair) => Send(engine, delegate
                {
                    times[id] = DateTime.UtcNow;
                    if (pair) Finish("");
                    else if (!Adding) Status = "";
                    try { Save(); } catch (Exception) { Status = Storage; }
                    Apply();
                    Update();
                });
                // Правки во время запуска тоже должны попасть в первый обмен.
                engine.Publish(memory, Comments);
                if (!saved) Save();
                saved = true;
                error = Network;
                var adapter = selected();
                await Task.Run(delegate
                {
                    var available = LocalNet.Available(adapter);
                    if (adapter == null) available = available.Where(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6).ToArray();
                    engine.Enable(available);
                });
                if (current != generation) return;
                Starting = false;
                Status = "";
                Apply();
                Update();
            }
            catch (Exception)
            {
                if (current != generation) return;
                Stop();
                On = saved;
                Status = error;
                Update();
            }
        }

        internal void Publish(bool preferences = false)
        {
            if (net == null) return;
            try
            {
                net.Publish(memory, Comments);
                if (preferences) Save();
                Apply();
            }
            catch (Exception)
            {
                Stop();
                Status = Storage;
                try { Save(); } catch (Exception) { }
                Apply();
                notice(Lang.T(Status));
            }
            Update();
        }

        internal void ClearScan()
        {
            foreach (var d in found) d.Received = null;
            found.Clear();
        }
        /// <summary>Частичный проход (повтор выбранных): сбрасываются только эти адреса, полученное от соседей у остальных остаётся (Джон 229 Р1).</summary>
        internal void ClearScan(ICollection<uint> ips)
        {
            foreach (var d in found.Where(x => ips.Contains(x.Ip)).ToList()) { d.Received = null; found.Remove(d); }
        }

        internal void Seen(Device d) { found.Add(d); }

        void Apply()
        {
            foreach (var d in found) d.Received = null;
            if (net != null)
                foreach (var item in net.Apply(found.Intersect(memory), memory))
                    item.Key.Received = item.Value;
            refresh();
        }

        internal void RetryPair()
        {
            Finish("");
            Begin();
        }

        internal async void Reset()
        {
            await Reset(() => LocalKey.Reset(LocalKey.DirectoryName, Environment.MachineName), Save, () => Start(true));
        }

        internal async Task Reset(Action replaceKey, Action save, Action restart)
        {
            if (Starting || disposed) return;
            bool resume = On;
            Stop();
            Apply();
            int current = generation;
            Starting = true;
            Status = "Проверяю...";
            Update();
            try
            {
                await Task.Run(replaceKey);
                if (current != generation) return;
                times.Clear();
                Comments = Starting = false;
                Status = "";
                On = resume;
                save();
                if (resume)
                {
                    On = false;
                    restart();
                }
                else Update();
            }
            catch (Exception)
            {
                if (current != generation) return;
                Starting = false;
                Status = Storage;
                Update();
            }
        }

        internal void Remove(string id, IEnumerable<string> keep, bool half, IEnumerable<string> shown = null)
        {
            if (net == null) return;
            try
            {
                net.Remove(id, keep, half, shown);
                foreach (var old in times.Keys.Where(x => !Group.Any(m => m.Id == x)).ToList()) times.Remove(old);
                Save();
            }
            catch (Exception) { Status = Storage; }
            Apply();
            Update();
        }

        internal async void Begin()
        {
            if (!Running || Adding || Busy) return;
            var engine = net;
            int current = ++attempt;
            try
            {
                engine.OpenPairing();
                Adding = true;
                Found.Clear();
                Status = Ready;
                Update();
                Expire(current);
                var list = await Task.Run(() => engine.Discover());
                if (current != attempt || Busy) return;
                foreach (var pair in list) Found[pair.Key] = Story.Plain(pair.Value);
                if (Found.Count == 0) Status = Ready + "\n" + Missing;
                Update();
            }
            catch (Exception)
            {
                if (current == attempt && !Busy)
                {
                    Status = Network;
                    if (!engine.PairOpen) Finish(Failed);
                    else Update();
                }
            }
        }

        async void Expire(int current)
        {
            await Task.Delay(90000);
            if (current == attempt) Finish(Failed);
        }

        internal async void ConnectTo(string address)
        {
            if (!CanConnect) return;
            IPAddress ip;
            if (!IPAddress.TryParse(address.Trim(), out ip) || !LocalLink.Private(ip))
            {
                Status = Network;
                Update();
                return;
            }
            var engine = net;
            int current = attempt;
            Busy = true;
            Status = "Проверяю...";
            Update();
            bool pair = Adding;
            try
            {
                if (pair) await Task.Run(() => engine.Pair(ip));
                else
                {
                    await Task.Run(() => engine.Sync(ip));
                    if (current == attempt) Finish("");
                }
            }
            catch (Exception) { if (current == attempt) Finish(pair ? Failed : Missing); }
        }

        internal void Confirm(bool yes)
        {
            if (!Adding) return;
            bool accepted = ticket != null && net.Confirm(ticket, yes);
            if (!yes || !accepted)
            {
                Finish(yes ? Failed : "");
                return;
            }
            ticket = null;
            Code = "";
            Status = "Проверяю...";
            Update();
        }

        void Finish(string status)
        {
            attempt++;
            if (net != null && Adding) net.CancelPairing();
            Adding = Busy = false;
            Found.Clear();
            Peer = Code = "";
            Status = status;
            ticket = null;
            Update();
        }

        void Stop()
        {
            generation++;
            On = Starting = false;
            if (net != null) net.Dispose();
            net = null;
            Finish("");
        }

        public void Dispose()
        {
            disposed = true;
            Stop();
            ClearScan();
        }

        internal static string Value(Device d, Local.Field field, string own)
        {
            var view = d.Received;
            return own == "" && view != null && view.used.ContainsKey(field) ? Story.Plain(view[field]) : own;
        }

        static readonly string[] Fields = { "Название", "Место", "Что это", "Марка", "Модель", "Комментарий" };

        internal static IEnumerable<Local.Option> Options(Local.View view)
        {
            return view.Options.Where(o => !view.used.ContainsKey(o.Field) || view.used[o.Field] == o);
        }

        internal static string[] Row(Local.Option o)
        {
            return new[] { Lang.T(Fields[(int)o.Field]), (o.Field == Local.Field.What ? Lang.T(Story.Plain(o.Value)) : Story.Plain(o.Value))
                + " - " + Lang.F("получено от {0}", Story.Plain(o.Computer)) };
        }

        internal bool Decide(Local.View view, Local.Option option, bool yes)
        {
            if (net == null || !memory.Contains(view.Device)) return false;
            var current = view.Device.Received;
            if (current == null) return false;
            if (current != view)
            {
                var same = current.Options.FirstOrDefault(o => o.Note == option.Note && o.Field == option.Field);
                if (same == null) return false;
                view = current;
                option = same;
            }
            try
            {
                if (yes)
                {
                    if (net.Choose(view, option)) return true;
                }
                else net.Reject(option, false);
            }
            catch (Exception) { notice(Lang.T(Storage)); }
            Apply();
            return false;
        }
    }
}
