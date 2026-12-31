// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Ответы для общей базы (1.40): одна дорога отправки для Windows и Linux.
// Каждая часть ответа перед отправкой проверяется заново: человек всё ещё так считает и не отказался участвовать.
// Не дошло - помним до закрытия программы. Само ничего не повторяется и на диск не пишется: только по нажатию в меню Справка.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace KdgNetScanner
{
    /// <summary>Одно утверждение человека: "это она" (Vote - о записи базы, иначе новая модель) или "нет, не она".</summary>
    internal sealed class Part
    {
        public Device D; public string[] Row; public bool Vote, No; public string Url = "", Body = "", Tag = "";
        /// <summary>Сколько раз к этой минуте отказывались участвовать. Отказались после ответа - он уже не уйдёт, даже если потом снова согласились.</summary>
        public int Refused;

        /// <summary>Устройство ещё в списке, и человек говорит о нём то же самое. "Нет" в силе, пока он не назвал ту же модель сам.</summary>
        public bool Still(IEnumerable<Device> rows)
        {
            if (!rows.Contains(D)) return false;
            return No ? !(D.Answered && People.Same(Row, D.Brand, D.Model)) : D.What == Row[0] && D.Brand == Row[1] && D.Model == Row[2];
        }
        public bool Same(Part p) { return p.D == D && p.No == No && p.Row[0] == Row[0] && People.Same(p.Row, Row[1], Row[2]); }
    }

    /// <summary>Чем кончилась отправка. Denied - отказались участвовать, Reached - сервер ответил, связь есть.</summary>
    internal sealed class Reply { public string Error = ""; public bool Denied, Tagged, Reached; }

    /// <summary>Огонёк "База" во время отправки (Тим 28.12.2026): мигает жёлтым, пока ответ в пути, и не меньше трёх раз; принят - три раза мигает зелёным и горит зелёным;
    /// не принят или нет связи - три раза мигает красным и горит жёлтым, пока не дойдёт. Зелёный - только после ответа сервера.</summary>
    internal sealed class SendLight
    {
        public const int Least = 6;      // шаг 0,4 с: горит, погас - три раза
        public const int Wake = 12;      // при запуске шесть вспышек: две первые, пока окно только появляется, человек не замечает (Тим 29.12.2026)
        int phase, ticks, result;      // phase: 0 нет, 1 в пути, 2 принят, 3 не принят. result: 0 ждём, 1 принят, 2 не принят, 3 отправлять стало нечего
        public bool Accepted, Failed;
        public bool Blinks { get { return phase > 0; } }
        public bool Sending { get { return phase == 1; } }
        public bool Dark { get { return phase > 0 && ticks % 2 == 1; } }
        /// <summary>Цвет: 0 зелёный, 1 жёлтый, 2 красный, -1 - как обычно, по свежести базы.</summary>
        public int Hue(int usual) { return phase == 1 ? 1 : phase == 2 ? 0 : phase == 3 ? 2 : Failed && usual == 0 ? 1 : Accepted ? 0 : usual; }      // принят - зелёный до следующей проверки базы
        public void Begin() { result = 0; if (phase != 1) { phase = 1; ticks = 0; } }
        public void End(bool good, bool bad) { if (phase == 1) result = bad ? 2 : good ? 1 : 3; }
        public void Tick()
        {
            if (phase == 0) return; ticks++; if (ticks < Least || ticks % 2 == 1) return;
            if (phase > 1) { phase = 0; return; }
            if (result == 0) return;
            if (result < 3) { Accepted = result == 1; Failed = !Accepted; }
            phase = result < 3 ? result + 1 : 0; ticks = 0;
        }
    }

    /// <summary>Отправка ответов. Всё - из потока окна, кроме самой отправки.</summary>
    internal sealed class Outbox
    {
        public const string Menu = "Отправить неотправленные ответы";
        internal const string Saved = "Ответ сохранён до закрытия программы. Попробуйте позже: меню Справка, \"Отправить неотправленные ответы\".", Kept = "Ответ записан на этом компьютере.";

        /// <summary>Строка под шапкой после новой модели (Тим 31.12.2026): когда сервер её принял, одна на всю отправку, исчезает сама.</summary>
        internal const string Gratitude = "Спасибо за участие! Такие пользователи, как вы, помогают сообществу и самим себе в следующих сканированиях.";

        // Окно программы
        public Action<Action> Ui; public Func<IEnumerable<Device>> Rows; public Func<string> Url;
        public Func<bool> On, Joined;      // база включена; участвует. По памяти: файл настроек читает сама отправка, не в потоке окна
        public Action<string> Say; public Action Save, Denied, Ended;
        /// <summary>Новые модели, на которые человек согласился в окне, дошли все: спросить, участвовать ли дальше, и продолжить.</summary>
        public Action<Action> Ask;
        /// <summary>Что-то дошло: за это дают талон на ежедневную базу.</summary>
        public Action Thanks;
        /// <summary>Отправка закончилась, и новые модели приняты: поблагодарить один раз, сколько бы их ни было.</summary>
        public Action Grateful = () => { };
        public Func<Part, Reply> Post = p => Share.Send(p);      // не в потоке окна

        readonly List<List<Part>> kept = new List<List<Part>>(); readonly Queue<List<Part>> line = new Queue<List<Part>>();
        int turn, running; bool again, good, bad;
        /// <summary>Одна отправка (или одно "отправить ещё раз"): приняли ли в ней новую модель. Две отправки подряд - две благодарности.</summary>
        sealed class Batch { public bool Fresh; }
        Batch retry = new Batch();
        public readonly SendLight Light = new SendLight(); public Action Shine = () => { };      // Shine - перерисовать огонёк

        bool Live(Part p) { return On() && p.Url == Url() && (p.Vote || !dropped.Contains(Offer.Sent(p.Body))) && p.Still(Rows()); }
        /// <summary>Убираем то, чего человек уже не говорит. Участвует ли он, важно только для первой части: перед второй его ещё могут спросить.</summary>
        void Trim(List<Part> c) { c.RemoveAll(p => !Live(p)); while (c.Count > 0 && c[0].Vote && !Joined()) c.RemoveAt(0); }
        public bool Busy { get { return running > 0; } }
        /// <summary>Сколько ответов ждут нажатия. Те, что человек с тех пор изменил, забываем.</summary>
        public int Count { get { foreach (var c in kept) Trim(c); kept.RemoveAll(c => c.Count == 0); return kept.Count + line.Count; } }

        /// <summary>Человек ответил. Части уходят по порядку: сначала верная модель, потом "нет" о прежней.</summary>
        public void Send(IEnumerable<Part> answer)
        {
            var parts = answer.ToList(); foreach (Part p in parts) if (!p.Vote) dropped.Remove(Offer.Sent(p.Body));      // передумал и согласился
            var keys = new HashSet<string>(parts.Where(p => !p.Vote).Select(p => Offer.Sent(p.Body)).Where(x => x != ""));
            foreach (var c in kept) c.RemoveAll(p => parts.Any(p.Same) || !p.Vote && keys.Contains(Offer.Sent(p.Body)));      // то же самое второй раз не нужно
            Start(parts, null, new Batch());
        }

        /// <summary>Решил этими моделями не делиться: из ждущих тоже убираем.</summary>
        public void Drop(IEnumerable<string> keys) { dropped.UnionWith(keys); }
        readonly HashSet<string> dropped = new HashSet<string>();      // ключи Offer.Key; смотрим перед каждой отправкой, поэтому действует и на то, что уже в пути

        /// <summary>Нажал "отправить ещё раз": по одному, следующий - после ответа сервера. Нет связи - остальные ждут дальше.</summary>
        public void Again()
        {
            if (again || Count == 0) return;
            Save(); foreach (var c in kept) c.RemoveAll(p => !p.Vote && Rows().Any(d => Offer.Again(d, p.Body)));      // об этой модели уже отправила другая копия программы
            if (Count == 0) return;      // список могла исправить другая копия программы: запись забирает её правки к себе
            again = true; retry = new Batch(); foreach (var c in kept) line.Enqueue(c); kept.Clear(); Next(true);
        }
        void Next(bool link)
        {
            if (!link) { kept.AddRange(line); line.Clear(); }
            if (line.Count == 0) { again = false; return; }
            Start(line.Dequeue(), Next, retry);
        }

        /// <summary>Перестал участвовать: всё, что не ушло, забываем, начатое дальше не идёт.</summary>
        public void Clear() { turn++; kept.Clear(); line.Clear(); again = false; }

        /// <summary>Отказались в другой копии программы: ответы, данные до этого отказа, забываем. Данные позже - нет: их разрешили заново.</summary>
        void Forget(int refused) { kept.RemoveAll(c => c.Any(p => p.Refused <= refused)); var left = line.Where(c => c.All(p => p.Refused > refused)).ToList(); line.Clear(); foreach (var c in left) line.Enqueue(c); }

        void Start(List<Part> chain, Action<bool> next, Batch all) { running++; Step(chain, 0, turn, next, all); }
        void Step(List<Part> chain, int sent, int began, Action<bool> next, Batch all)
        {
            Trim(chain);
            if (chain.Count == 0 || turn != began) { End(sent, turn == began, true, next, all); return; }
            Part now = chain[0]; if (!now.Vote) Say(Lang.T("Отправляю ответ в общую базу..."));
            Light.Begin(); Shine();
            var work = new Thread(() =>
            {
                Reply r; try { r = Post(now); } catch (Exception ex) { r = new Reply { Error = ex.Message }; }
                Ui(() => Answered(chain, sent, began, next, all, now, r));
            }) { IsBackground = true, Name = "share" };
            work.Start();
        }

        void Answered(List<Part> chain, int sent, int began, Action<bool> next, Batch all, Part now, Reply r)
        {
            if (r.Denied) { bool ours = turn == began; if (ours) { Forget(now.Refused); Denied(); } Say(Lang.T(Kept)); End(sent, ours, true, next, all); return; }      // отказались в другом окне программы
            if (r.Error != "")
            {
                if (turn != began) { Say(Lang.T(Kept)); End(sent, false, true, next, all); return; }
                bad = true;
                string text = now.Vote ? Lang.T((sent > 0 ? "Ответ записан на этом компьютере, но отправлен не полностью. " : "Ответ записан на этом компьютере, но не отправлен. ") + r.Error) : Lang.T("Ответ не отправлен. " + r.Error);
                Trim(chain); if (chain.Count > 0) { kept.Add(chain); text += " " + Lang.T(Saved); }
                Say(text); End(sent, true, r.Reached, next, all); return;
            }
            chain.Remove(now); sent++; good = true;
            if (now.Vote && !now.No && now.Still(Rows()) && !Offer.Again(now.D, now.Body)) { now.D.Shared = now.Body; Save(); }      // "да" уже учтено: строка "Поделиться?" эту модель не предлагает
            if (now.Vote) { if (chain.Count == 0 && !all.Fresh) Say(Lang.T("Спасибо! Ваш ответ учтён в общей базе.") + Share.News); Step(chain, sent, began, next, all); return; }
            all.Fresh = true; Say(Lang.T(r.Tagged ? "Ответ принят. В вашей сети сканер сможет предложить эту модель при следующем обмене, ещё до подтверждения другими людьми." : "Ответ принят. Другим его покажут, когда так же ответят ещё несколько человек.") + Share.News);
            if (now.Still(Rows())) { now.D.Shared = now.Body; Save(); }
            if (turn == began && chain.All(p => p.Vote)) Ask(() => Step(chain, sent, began, next, all)); else Step(chain, sent, began, next, all);
        }

        void End(int sent, bool ours, bool link, Action<bool> next, Batch all)
        {
            running--; if (next != null && ours) next(link);
            if (sent > 0 && ours) Thanks();
            if (running == 0) { Light.End(good, bad); good = bad = false; }
            Ended();
            if (all.Fresh && (next == null || !again)) { all.Fresh = false; Grateful(); }      // и тогда, когда после ответа сервера человек отказался участвовать дальше: эту модель он уже дал
        }
    }
}
