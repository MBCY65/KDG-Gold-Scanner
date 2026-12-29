// SPDX-License-Identifier: Apache-2.0
// Качество связи до одного устройства: потери, задержка и джиттер по ping. Это отклик, а не скорость.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace KdgNetScanner
{
    /// <summary>Ответы одного адреса по порядку отправки. Пишут несколько потоков, каждый в свою ячейку.</summary>
    sealed class QualitySeries
    {
        const double None = -2, Miss = -1;      // ещё не отправляли или пропустили сами; ответа нет
        readonly double[] cells;
        public readonly uint Ip;

        public QualitySeries(uint ip, int count) { Ip = ip; cells = Enumerable.Repeat(None, count).ToArray(); }

        /// <summary>null - ответа нет.</summary>
        public void Set(int i, double? ms) { Volatile.Write(ref cells[i], ms.HasValue ? Math.Max(0, ms.Value) : Miss); }
        public int Size { get { return cells.Length; } }
        public double[] Copy() { var c = new double[cells.Length]; for (int i = 0; i < c.Length; i++) c[i] = Volatile.Read(ref cells[i]); return c; }

        internal static bool Sent(double v) { return v != None; }
        internal static bool Lost(double v) { return v == Miss; }
        internal static bool Reply(double v) { return v >= 0; }
    }

    /// <summary>Числа по снимку ответов. Чистый расчёт.</summary>
    sealed class QualityNumbers
    {
        // Советы Microsoft для звонков Teams от компьютера до их сети: туда и обратно меньше 100 мс, потери меньше 1 %, джиттер меньше 30 мс.
        // https://learn.microsoft.com/training/modules/plan-optimize-network-performance-for-teams-phone-system/2-understand-teams-network-requirements
        public const double MaxDelay = 100, MaxLoss = 1, MaxJitter = 30;
        public const int Enough = 100;      // при меньшем числе проб один случайный пропуск уже больше 1 %

        public const int Pairs = 50;        // и столько соседних ответов нужно, чтобы судить о джиттере

        public readonly int Sent, Lost, Steps;
        readonly bool longer;      // отправлен и запрос после двадцатой секунды
        /// <summary>Мс, NaN - посчитать не из чего. Delay - среднее, Jitter - средняя разница соседних ответов.</summary>
        public readonly double Delay = double.NaN, Worst = double.NaN, Jitter = double.NaN;

        public QualityNumbers(double[] cells)
        {
            double sum = 0, steps = 0; int n = 0, pairs = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                double v = cells[i];
                if (!QualitySeries.Sent(v)) continue;
                Sent++; if (i >= Enough) longer = true;
                if (QualitySeries.Lost(v)) { Lost++; continue; }
                sum += v; n++;
                if (n == 1 || v > Worst) Worst = v;
                // Через пропуск разницу не берём: между ответами прошло больше одного шага
                if (i > 0 && QualitySeries.Reply(cells[i - 1])) { steps += Math.Abs(v - cells[i - 1]); pairs++; }
            }
            if (n > 0) Delay = sum / n;
            if (pairs > 0) Jitter = steps / pairs;
            Steps = pairs;
        }

        public bool Heard { get { return Sent > Lost; } }
        public double Loss { get { return Sent == 0 ? double.NaN : 100.0 * Lost / Sent; } }
        public bool Full { get { return Sent >= Enough && longer; } }
        // Хорошо и плохо - не противоположности: когда джиттер мерить не по чему, не известно ни то, ни другое
        public bool Bad { get { return Heard && (Loss >= MaxLoss || Delay >= MaxDelay || Steps >= Pairs && Jitter >= MaxJitter); } }
        public bool Good { get { return Heard && !Bad && Steps >= Pairs; } }
    }

    static class Quality
    {
        public const string Title = "Качество связи", Menu = "Качество связи...";
        public const string Halt = "Остановить", Again = "Проверить снова";
        public const string About = "Это ответы на ping, а не скорость. Пять запросов в секунду. Пределы для звонков и видео - по советам Microsoft для Teams: задержка меньше 100 мс, потери меньше 1 %, джиттер меньше 30 мс.";
        const string Few = "Данных мало. Для вывода нужно не меньше 20 секунд.";
        const string Silent = "Устройство не отвечает на ping. Связь оценить нельзя: ответы на ping могут быть выключены.";
        const string Fine = "Для звонков и видео эта связь подходит.";
        const string Both = "Звонкам и видео эта связь может мешать. До роутера тоже есть задержки или потери: проверьте кабель или Wi-Fi этого компьютера.";
        const string Far = "Звонкам и видео эта связь может мешать. До роутера таких задержек и потерь не обнаружено.";
        const string Gaps = "Компьютер не успел отправить часть запросов, данных для вывода мало. Проверьте снова.";
        const string Alone = "Звонкам и видео эта связь может мешать.";
        const string Sleep = "Телефоны и другие устройства на Wi-Fi засыпают и пропускают ping. Разбудите устройство и проверьте снова.";

        internal const string Mixed = "Во время замера шло сканирование сети, числа могут быть хуже обычных.";
        internal const string Unsent = "Часть запросов этот компьютер не смог отправить, в счёт они не идут.";
        internal const string Slept = "Компьютер засыпал или зависал во время замера, результат недействителен. Проверьте снова.";
        internal const string Moved = "Подключение к сети прервалось или сменилось, результат недействителен. Закройте окно и выберите устройство снова.";
        /// <summary>Замер уже закончен, а сеть сменилась потом: его результат в силе, но повторить нельзя.</summary>
        internal const string Changed = "Подключение к сети сменилось. Закройте окно и выберите устройство снова.";
        public const string Legend = "Столбик - задержка одного ответа. Красный во всю высоту - ответа нет.";
        public const string Half = "30 секунд", Minute = "60 секунд";
        public static readonly string[] Heads = { "До устройства", "До роутера" };

        public const int Step = 200, Lanes = 5, Timeout = 900;
        public static int Probes(int seconds) { return seconds * 1000 / Step; }

        /// <summary>Роутер для сравнения. Для устройства другой сети его нет: каким путём туда идут запросы, мы не знаем.</summary>
        public static uint Gate(Device d, Adapter a) { return a == null || !a.HasGateway || d.Remote || !a.Contains(d.Ip) || !a.Contains(a.Gateway) || !LinkWatch.Through(d.Ip, a) || !LinkWatch.Through(a.Gateway, a) ? 0 : a.Gateway; }

        /// <summary>Какой дорогой идёт замер: роутер для сравнения и имя Wi-Fi. null - имя узнать не удалось. Не из потока окна.</summary>
        public static string[] Road(Device d, Adapter a)
        {
            WifiLink w = a == null || a.Wired ? null : Air.Linked(a.Id);
            return new[] { a == null ? "" : Gate(d, a) + " " + LinkWatch.Through(d.Ip, a), a == null || a.Wired ? "" : w == null ? null : w.Ssid };
        }

        /// <summary>Вывод словами. router == null - роутера нет, или проверяли его самого.</summary>
        public static string[] Verdict(QualityNumbers device, QualityNumbers router)
        {
            if (!device.Full) return new[] { Few };
            if (!device.Heard) return new[] { Silent };
            if (device.Good) return new[] { Fine };
            if (!device.Bad) return new[] { Gaps };
            bool known = router != null && router.Heard && router.Full;
            string main = known && router.Good ? Far : known && router.Bad ? Both : Alone;
            return device.Loss >= QualityNumbers.MaxLoss ? new[] { main, Sleep } : new[] { main };
        }

        /// <summary>Число ниже предела и на экране остаётся ниже: 99,96 - это не "100", иначе вывод спорит с цифрой.</summary>
        static string Under(double v, string format, double limit)
        {
            Func<string, double> back = f => double.Parse(v.ToString(f, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
            if (v >= limit || back(format) < limit) return Lang.Num(v, format);
            return Lang.Num(Math.Floor(v * 10) / 10 < limit && limit > 1 ? Math.Floor(v * 10) / 10 : Math.Floor(v * 100) / 100, limit > 1 ? "0.0" : "0.00");
        }
        static string Ms(double v, double limit) { return double.IsNaN(v) ? "?" : Lang.F("{0} мс", Under(v, v < 10 ? "0.0" : "0", limit)); }
        public static string Loss(QualityNumbers n)
        {
            return double.IsNaN(n.Loss) ? "?" : Lang.F("{0} % (без ответа {1} из {2})", Under(n.Loss, n.Lost == 0 || n.Loss >= 10 ? "0" : "0.0", n.Loss < QualityNumbers.MaxLoss ? QualityNumbers.MaxLoss : 100), n.Lost, n.Sent);
        }
        /// <summary>Строки "название - значение". Полная тишина - не "потери 100 %": фильтр от обрыва не отличить.</summary>
        public static KeyValuePair<string, string>[] Rows(QualityNumbers n)
        {
            bool dumb = n.Sent > 0 && !n.Heard;
            return new[] {
                new KeyValuePair<string, string>(Lang.T("Потери"), dumb ? Lang.T("нет ответов на ping") : Loss(n)),
                new KeyValuePair<string, string>(Lang.T("Задержка"), Ms(n.Delay, QualityNumbers.MaxDelay)),
                new KeyValuePair<string, string>(Lang.T("Худшая задержка"), Ms(n.Worst, double.MaxValue)),
                new KeyValuePair<string, string>(Lang.T("Джиттер"), Ms(n.Jitter, QualityNumbers.MaxJitter)) };
        }

        /// <summary>Те же строки в одну: над графиком. Внутри показателя пробелы неразрывные: переносим только между ними.</summary>
        public static string Line(QualityNumbers n) { return string.Join("     ", Rows(n).Select(r => (r.Key + ": " + r.Value).Replace(' ', '\u00A0')).ToArray()); }

        /// <summary>Верх шкалы графика, мс. Общий для обоих графиков, иначе их не сравнить на глаз.</summary>
        public static int Top(params double[] worst)
        {
            double most = worst.Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max();
            foreach (int t in new[] { 5, 10, 20, 50, 100, 200, 500 }) if (most <= t) return t;
            return 1000;
        }
        public static string Scale(int top) { return Lang.F("{0} мс", top); }
        public static string Progress(QualityRun run) { return Lang.F("Проверяю: {0} из {1} с", run.Passed, run.Seconds); }

        /// <summary>Отрезки графика: доля ширины, где столбик начинается, его доля ширины и высоты; Lost - ответа нет.</summary>
        public struct Bar { public double X, Width, Height; public bool Lost; }
        public static IEnumerable<Bar> Bars(double[] cells, int top)
        {
            double w = 1.0 / Math.Max(1, cells.Length);
            for (int i = 0; i < cells.Length; i++)
            {
                double v = cells[i]; if (!QualitySeries.Sent(v)) continue;
                bool lost = QualitySeries.Lost(v);
                yield return new Bar { X = i * w, Width = w, Lost = lost, Height = lost ? 1 : Math.Min(1, Math.Max(0.02, v / top)) };      // и самый быстрый ответ виден
            }
        }

        public static string Text(string device, QualityRun run)
        {
            var l = new List<string> { App.Title + " - " + Lang.T(Title), Dates.Full(run.When), "" };
            Action<string, QualitySeries> add = (name, s) =>
            {
                l.Add(name + "  " + Net.ToText(s.Ip));
                l.AddRange(Rows(new QualityNumbers(s.Copy())).Select(r => "  " + r.Key + ": " + r.Value)); l.Add("");
            };
            if (run.Spoiled != null) l.Add(device + "  " + Net.ToText(run.Device.Ip));      // числа испорченного замера никому не нужны
            else { add(device, run.Device); if (run.Router != null) add(Lang.T("Роутер"), run.Router); }
            l.AddRange(run.Verdict().Select(Lang.T)); l.Add(""); l.Add(Lang.T(About));
            return string.Join(Environment.NewLine, l.ToArray());
        }
    }

    /// <summary>Один замер. Сеть и время вынесены, чтобы проверять без них.</summary>
    class QualityRun
    {
        public readonly DateTime When = DateTime.Now;
        public readonly QualitySeries Device, Router;
        readonly Stopwatch clock = new Stopwatch();

        public readonly int Seconds;
        /// <summary>Пока шёл замер, сканер опрашивал сеть.</summary>
        public volatile bool Mixed;
        /// <summary>Почему замеру нельзя верить: Quality.Slept или Quality.Moved. null - можно.</summary>
        public volatile string Spoiled;
        int failed;
        /// <summary>Сменилось ли подключение. Спрашивают рабочие потоки перед каждым запросом и после ответа: в другой сети под этим адресом чужое устройство.</summary>
        internal Func<bool> Elsewhere = () => false;
        /// <summary>Дорога до устройства (Quality.Road). Спрашиваем в начале и в конце: сеть Wi-Fi могла смениться без смены адресов, а VPN - забрать путь себе.</summary>
        internal Func<string[]> Road = () => new[] { "", "" };
        bool Left() { if (Spoiled == null && Elsewhere()) Spoiled = Quality.Moved; return Spoiled != null; }
        public int Passed { get { return (int)Math.Min(Seconds, Now / 1000); } }

        public QualityRun(uint ip, uint gateway, int seconds)
        {
            Seconds = seconds;
            int n = Quality.Probes(seconds);
            Device = new QualitySeries(ip, n);
            if (gateway != 0 && gateway != ip) Router = new QualitySeries(gateway, n);
        }

        public string[] Verdict()
        {
            if (Spoiled != null) return new[] { Spoiled };
            var l = Quality.Verdict(new QualityNumbers(Device.Copy()), Router == null ? null : new QualityNumbers(Router.Copy())).ToList();
            if (Volatile.Read(ref failed) > 0) l.Add(Quality.Unsent); if (Mixed) l.Add(Quality.Mixed);
            return l.ToArray();
        }

        /// <summary>Мс с долями; null - нет ответа, NaN - запрос не ушёл с этого компьютера. Windows сама меряет целыми, наш замер на занятом ПК завышен: больше её числа не берём (как Scanner.Lags).</summary>
        protected virtual double? Echo(uint ip)
        {
            var w = Stopwatch.StartNew(); long ms = Scanner.PingTry(ip, Quality.Timeout);
            return ms < -1 ? double.NaN : ms < 0 ? (double?)null : Math.Min(w.Elapsed.TotalMilliseconds, ms + 1.2);
        }
        protected virtual long Now { get { return clock.ElapsedMilliseconds; } }
        /// <summary>Настенное время. Часы замера в Linux во сне стоят, эти идут.</summary>
        protected virtual DateTime Wall { get { return DateTime.UtcNow; } }
        /// <summary>Время, которое от перевода часов не меняется.</summary>
        protected virtual long Steady { get { return steady.ElapsedMilliseconds; } }
        readonly Stopwatch steady = Stopwatch.StartNew();
        protected virtual void Wait(int ms, CancellationToken stop) { stop.WaitHandle.WaitOne(ms); }

        /// <summary>Не из главного потока. Возвращается по окончании или остановке, сделанное остаётся.</summary>
        public void Go(CancellationToken stop)
        {
            var all = new[] { Device, Router }.Where(s => s != null).ToArray();
            // Первый ответ бывает медленным: ARP и сон. В счёт он не идёт
            string[] road = Road(); DateTime was = Wall; long ran = Steady;
            // Уснувший компьютер портит весь замер: запросы, начатые до сна, возвращаются без ответа. Во сне настенные часы уходят вперёд, а при их переводе - расходятся с ровным ходом
            Action look = () =>
            {
                DateTime now = Wall; long at = Steady; double wall = (now - was).TotalMilliseconds;
                if ((Math.Abs(wall) > Gap || Math.Abs(wall - (at - ran)) > Gap) && Spoiled == null) Spoiled = Quality.Slept;
                was = now; ran = at;
            };
            foreach (QualitySeries s in all) for (int i = 0; i < 2 && !stop.IsCancellationRequested && !Left(); i++) { double? ms = Echo(s.Ip); look(); if (ms.HasValue && !double.IsNaN(ms.Value)) break; }
            clock.Start();
            // Запрос ждёт ответа почти секунду, а уходят они каждые 200 мс. Поэтому дорожек пять: пропавший ответ не задерживает следующие
            var threads = new List<Thread>();
            foreach (QualitySeries s in all)
                for (int lane = 0; lane < Quality.Lanes; lane++)
                {
                    QualitySeries to = s; int from = lane;
                    threads.Add(new Thread(() => Lane(to, from, stop)) { IsBackground = true, Name = "quality" });
                }
            foreach (Thread t in threads) t.Start();
            foreach (Thread t in threads) while (!t.Join(Quality.Step)) look();
            look(); LinkWatch.Look(); if (!Left()) { string[] now = Road(); if (now[0] != road[0] || now[1] != null && road[1] != null && now[1] != road[1]) Spoiled = Quality.Moved; }      // уведомление о смене сети могло ещё не прийти: сверяем сами
        }

        const int Gap = 3000;

        internal void Lane(QualitySeries s, int from, CancellationToken stop)
        {
            for (int i = from; i < s.Size; i += Quality.Lanes)
            {
                long at = (long)i * Quality.Step, wait = at - Now;
                if (wait > 0) Wait((int)wait, stop);
                if (stop.IsCancellationRequested || Left()) return;
                if (Now - at > Quality.Step) continue;      // ПК спал или занят: опоздавший запрос не потеря, его просто не было
                double? ms = Echo(s.Ip);
                if (stop.IsCancellationRequested || Left()) return;      // ответ после остановки не в счёт, каким бы он ни был: иначе остановка улучшает числа
                if (ms.HasValue && double.IsNaN(ms.Value)) { Interlocked.Increment(ref failed); continue; }
                s.Set(i, ms);
            }
        }
    }
}
