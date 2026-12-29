// SPDX-License-Identifier: Apache-2.0
// Опись сети: всё, что стоит за окном. Сами окна у Windows и Linux свои.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    internal sealed class RegisterDesk
    {
        internal const string Title = "Опись сети...", Name = "Опись сети", Company = "Организация", Purpose = "Назначение", Responsible = "Ответственный", Location = "Место", Allowed = "Разрешено",
            Write = "Записать", Make = "Проверить и сохранить PDF...", Stop = "Остановить", Saved = "Сохранённые описи", Print = "Сохранить PDF...", Sign = "Опись утверждена...", None = "Утверждённой описи этой сети нет.", BadDay = "Введите дату в формате YYYY-MM-DD.",
            Old = "Сканирование сделано в другой день. Службы не проверяются.", Yes = "Да", No = "Нет", Undecided = "Не решено";
        internal static readonly string[] Heads = { "Название", "IP", "MAC", Purpose, Responsible, Location, Allowed, "По описи" };
        internal static readonly int[] Widths = { 190, 110, 135, 190, 140, 130, 90, 130 };
        internal static readonly string[] SignFields = { "Кто утвердил (ФИО, должность)", "Дата утверждения (YYYY-MM-DD)" };

        internal sealed class Line
        {
            public Device Device; public Register.Entry Entry; public string State = ""; public bool Bad;
            public string[] Cells()
            {
                return new[] { ReportPdf.Called(Entry), Entry.Seen.IpText, Macs.Show(Entry.Seen.Mac), Entry.Purpose, Entry.Responsible, Entry.Place, Lang.T(Entry.Allowed == Permission.Yes ? Yes : Entry.Allowed == Permission.No ? No : Undecided), Lang.T(State) };
            }
        }

        readonly Adapter net; readonly Func<Shot> current; readonly Func<List<Device>> memory; readonly Func<List<Switch>> switches; readonly Action save;
        public List<Line> Lines = new List<Line>(); public List<Register> All = new List<Register>(); public Register Current; public string Info = "";
        /// <summary>Есть полное сканирование этой сети, из которого делать опись.</summary>
        public bool Ready { get { return Lines.Count > 0; } }

        public RegisterDesk(Adapter net, Func<Shot> current, Func<List<Device>> memory, Func<List<Switch>> switches, Action save) { this.net = net; this.current = current; this.memory = memory; this.switches = switches; this.save = save; Look(); }

        /// <summary>Прочитать всё заново: список, сохранённые описи и действующую.</summary>
        public void Look()
        {
            string broken = null; Current = null; All = Register.All(net);
            try { Current = Register.Current(net); } catch (InvalidDataException) { broken = Lang.T(Baseline.Broken); }
            Shot shot = Fit(); Lines = new List<Line>();
            if (shot != null)
            {
                List<Register.Issue> issues = Current == null ? new List<Register.Issue>() : Current.Review(shot);
                foreach (Register.Entry e in Register.Make(net, shot, memory(), switches()).Items)
                {
                    var line = new Line { Entry = e, Device = e.Source }; Register.Issue i = issues.FirstOrDefault(x => x.Now.Ip == e.Seen.Ip && x.Now.Mac == e.Seen.Mac && x.Now.Remote == e.Seen.Remote);
                    line.State = !e.Online ? "Не в сети" : Current == null ? "" : i == null ? "Есть в описи" : i.Kind == Register.Trouble.Stranger ? "Нет в описи" : i.Kind == Register.Trouble.Forbidden ? "Не разрешено" : Undecided;
                    line.Bad = i != null && e.Online && i.Kind != Register.Trouble.Undecided; Lines.Add(line);
                }
            }
            var say = new List<string>();
            say.Add(broken ?? (Current == null ? Lang.T(None) : Lang.F("Действующая опись № {0}. Утвердил {1}, {2}.", Current.Number, Current.By, Dates.Day(Current.On))));
            if (shot == null) say.Add(Lang.T(Baseline.Scan));
            else if (Current != null) say.Add(Lang.F("Сейчас в сети: нет в описи {0}, не разрешено {1}, не решено {2}.", Lines.Count(x => x.State == "Нет в описи"), Lines.Count(x => x.State == "Не разрешено"), Lines.Count(x => x.State == Undecided)));
            Info = string.Join("\n", say.ToArray());
        }

        Shot Fit() { Shot s = current(); return s != null && s.Network == NetworkData.Id(net) && s.Items.Count > 0 ? s : null; }

        /// <summary>Организация с последней описи этой сети, чтобы не вписывать каждый раз.</summary>
        public string LastCompany { get { Register r = All.FirstOrDefault(x => x.Company != ""); return r == null ? "" : r.Company; } }

        /// <summary>Общее значение отмеченных строк; null - у них разное.</summary>
        internal static string Same(IEnumerable<Line> picked, Func<Register.Entry, string> what) { var l = picked.Select(x => what(x.Entry)).Distinct().Take(2).ToArray(); return l.Length == 1 ? l[0] : null; }

        /// <summary>Записать отмеченным. null - это поле не трогали.</summary>
        public void Put(ICollection<Line> picked, string purpose, string responsible, string place, Permission? allowed)
        {
            var l = picked.Select(x => x.Device).Where(x => x != null).Distinct().ToList(); List<Device> all = memory(); if (l.Count == 0) return;
            if (purpose != null || allowed.HasValue) Inventory.Decide(all, l, purpose, allowed);
            if (responsible != null || place != null)
                foreach (Device d in l) { string[] v = Inventory.Form(d); if (responsible != null) v[5] = responsible.Trim(); if (place != null) v[7] = place.Trim(); Inventory.Apply(all, d, v); }
            save(); Look();
        }

        /// <summary>Кого ещё можно проверить: проверка этого дня есть, но не полная. Бытовую технику и платёжные терминалы не трогаем.</summary>
        internal List<Device> Unfinished(DateTime today)
        {
            Shot shot = Fit(); if (shot == null || shot.When.Date != today.Date) return new List<Device>();
            return Lines.Where(x => x.Entry.Online && x.Device != null && x.Entry.Checked == Register.Probe.Partly).Select(x => x.Device)
                .Where(d => !d.Remote && d.Mac != "" && !Kind.Gentle(d.Mac, d.HostName, d.Services) && !Kind.IsPayment(d.Mac)).Distinct().ToList();
        }
        public bool Late { get { Shot s = Fit(); return s != null && s.When.Date != DateTime.Now.Date; } }

        /// <summary>Лёгкая проверка служб: только то, чего не спросило сканирование. moved - компьютер ушёл в другую сеть.</summary>
        public async Task Check(Func<uint, string, ServiceCheck, ServiceCheck> ask, Func<bool> moved, Action<int, int> step)
        {
            List<Device> todo = Unfinished(DateTime.Now); int done = 0; step(0, todo.Count);
            using (var gate = new SemaphoreSlim(4))
                await Task.WhenAll(todo.Select(d => One(d, gate, ask, moved, () => step(Interlocked.Increment(ref done), todo.Count))).ToArray());
        }
        static async Task One(Device d, SemaphoreSlim gate, Func<uint, string, ServiceCheck, ServiceCheck> ask, Func<bool> moved, Action over)
        {
            uint ip = d.Ip; string mac = d.Mac; ServiceCheck was = d.Check, now = null; await gate.WaitAsync();
            try { if (!moved()) now = await Task.Run(() => ask(ip, mac, was)); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            finally { gate.Release(); }
            if (now != null && !moved() && d.Check == was && d.Ip == ip && d.Mac == mac) d.Check = now;      // за это время строку мог сменить другой проход
            over();
        }

        /// <summary>Опись по нынешнему списку, ещё не записанная. null - нет полного сканирования.</summary>
        public Register Draft(string company)
        {
            Shot shot = Fit(); if (shot == null) return null;
            Register r = Register.Make(net, shot, memory(), switches()); r.Company = Store.Clean(company ?? "").Trim(); return r;
        }

        internal static string FileName(Register r) { return Lang.T(Name) + " " + r.Number.Replace(" / ", " ") + ".pdf"; }
        internal static string Label(Register r)
        {
            return Lang.F("№ {0}", r.Number) + ", " + Lang.T("Устройств") + " " + r.Items.Count + " - " + (r.Approved ? Lang.F("утвердил {0}, {1}", r.By, Dates.Day(r.On)) : Lang.T("не утверждена"));
        }

        /// <summary>Что спросить перед утверждением.</summary>
        internal string Question(Register r)
        {
            int open = r.Count(Permission.Undecided); bool had; try { had = Baseline.Load(net) != null; } catch (InvalidDataException) { had = true; }
            return Lang.F("Опись № {0} станет эталоном этой сети.", r.Number) + (had ? "\n" + Lang.T("Прежний эталон будет заменён.") : "") + (open > 0 ? "\n" + Lang.F("По {0} {0|устройству|устройствам|устройствам} решение не принято.", open) : "") + "\n\n" + Lang.T("Утвердить?");
        }
        /// <summary>null - годится, иначе что исправить.</summary>
        internal static string Fault(Register r, string[] v)
        {
            DateTime day; if (v[0].Trim() == "") return Register.NoName;
            return !Inventory.Date(v[1].Trim(), out day) ? BadDay : day.Date < r.When.Date || day.Date > DateTime.Now.Date ? Register.WrongDay : null;
        }
        internal static string Today { get { return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); } }
        /// <summary>Опись для повторной печати - с диска: её могли утвердить в другой копии программы или утверждение оборвалось на эталоне.</summary>
        public Register Reread(Register r) { return Register.All(net).FirstOrDefault(x => x.Number == r.Number) ?? r; }
        public string Approve(Register r, string[] v) { DateTime day; Inventory.Date(v[1].Trim(), out day); string bad = r.Approve(net, v[0], day, DateTime.Now); if (bad == null) Look(); return bad; }
    }
}
