// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    internal static class NetworkData
    {
        // Имя Wi-Fi не попадает ни в имя файла, ни в передаваемый снимок.
        internal static string Id(Adapter net)
        {
            if (net == null) return "";
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(net.NetKey))).Replace("-", "");
        }

        /// <summary>Глубокая проверка одного адреса ответила за ту же строку списка? Когда MAC не видно с одной из сторон, верим адресу только в той сети, где строку видели.</summary>
        internal static bool Answers(Device d, uint ip, HostResult r, Adapter net)
        {
            if (r == null || d.Ip != ip) return false;
            if (d.Mac != "" && !string.IsNullOrEmpty(r.Mac)) return d.Mac == r.Mac;
            string id = Id(net); return id != "" && (d.LastNetwork == "" || d.LastNetwork == id);
        }

        /// <summary>Устройство видели после последней смены сети. Не ответившее на проверку годится, только если строка из этой же сети.</summary>
        internal static bool Here(Device d, Adapter net) { return d.Online || d.Checked && (d.LastNetwork == "" || d.LastNetwork == Id(net)); }

        internal static string Label(Adapter net)
        {
            return net + (string.IsNullOrEmpty(net.Wifi) ? "" : " - " + net.Wifi);
        }

        internal static string FileFor(Adapter net, string folder)
        {
            if (net == null) throw new ArgumentNullException("net");
            return Path.Combine(Place.Dir, folder, Id(net) + ".xml");
        }
    }

    internal sealed class Baseline
    {
        public const string Set = "Сделать эталоном", Compare = "Сравнить с эталоном", Remove = "Снять эталон";
        public const string Title = "Эталон сети", Missing = "У этой сети нет эталона.", Select = "Отметьте один снимок.";
        public const string NoNet = "Выберите сеть.", Wrong = "Снимок другой сети.", Scan = "Сначала выполните полное сканирование.";
        public const string Legacy = "В снимке нет ключа сети. Привязать его к выбранной сети?";
        public const string Replace = "Заменить эталон?", Broken = "Не удалось прочитать данные сети.";
        const string Folder = "Baselines";

        public static Shot Load(Adapter net)
        {
            string path = NetworkData.FileFor(net, Folder);
            var doc = Store.Good(path, "scan");
            if (doc == null && !File.Exists(path) && !File.Exists(path + ".bak")) return null;
            Shot shot = doc == null ? null : Shot.Read(doc.Root, path);
            if (shot == null || shot.Network != NetworkData.Id(net) || shot.Items.Count == 0) throw new InvalidDataException(Lang.T(Broken));
            return shot;
        }

        const string Loses = "Этот эталон - утверждённая опись № {0}. Отметка об утверждении будет снята.";
        static string Signed(Shot old) { return old == null || old.Register == "" ? "" : "\n" + Lang.F(Loses, old.Register); }

        static bool Fits(Adapter net, Shot shot)
        {
            return shot.Network == "" ? net.Contains(shot.From) && net.Contains(shot.To) : shot.Network == NetworkData.Id(net);
        }

        public static void Save(Adapter net, Shot shot)
        {
            if (shot.Items.Count == 0 || !Fits(net, shot)) throw new InvalidDataException(Lang.T(Wrong));
            Store.Change(NetworkData.FileFor(net, Folder), "scan", old => shot.Document(NetworkData.Id(net)));
        }

        public static void Clear(Adapter net)
        {
            string path = NetworkData.FileFor(net, Folder);
            File.Delete(path + ".bak");
            File.Delete(path);
        }

        // Для будущей полосы. Смена диапазона сама по себе не означает появления устройств.
        public static string Warning(Adapter net, Shot now, List<Seen> who = null)
        {
            if (net == null || now == null || now.Network != NetworkData.Id(net)) return "";
            Shot was = Load(net);
            if (was == null) return "";
            bool same = was.From == now.From && was.To == now.To && was.Scope == now.Scope;      // при других границах о новых судить нельзя, о запрещённых можно
            Func<IEnumerable<Seen>, int> count = l => l.Select(x => x.Mac == "" ? x.IpText : x.Mac).Distinct().Count();
            // У утверждённой описи и окно, и предупреждение судят одинаково: чужой телефон с тем же именем для неё посторонний
            List<Register.Issue> issues = null;
            if (was.Register != "") try { Register r = Register.Current(net); if (r != null) issues = r.Review(now); } catch (System.IO.InvalidDataException) { }      // опись не прочиталась - о новых всё равно сказать
            Seen[] fresh = !same ? new Seen[0] : (issues != null ? issues.Where(x => x.Kind == Register.Trouble.Stranger).Select(x => x.Now) : Diff.Find(was, now).Where(d => d.Kind == Change.New).Select(d => d.Now)).ToArray();
            Seen[] wrong = issues == null ? new Seen[0] : issues.Where(x => x.Kind == Register.Trouble.Forbidden).Select(x => x.Now).ToArray();
            int n = count(fresh), bad = count(wrong); if (who != null) who.AddRange(wrong.Concat(fresh));
            string text = n == 0 ? "" : Lang.F("Со времени эталона {0|появилось|появились|появилось} {0} {0|устройство|устройства|устройств}.", n);
            return bad == 0 ? text : (text == "" ? "" : text + " ") + Lang.F("По описи не разрешено, но сейчас в сети: {0}.", bad);
        }

        readonly Func<Adapter> selected;
        readonly Func<Shot> current;
        public Shot Was, Now;

        public Baseline(Func<Adapter> selected, Func<Shot> current)
        {
            this.selected = selected;
            this.current = current;
        }

        public void Reset() { Was = Now = null; }

        // Оба окна используют одни и те же подтверждения. null означает отмену.
        public async Task<string> Run(string command, List<Shot> picked, Func<string, Task<bool>> confirm)
        {
            Adapter net = selected();
            if (net == null) return NoNet;
            try
            {
                Shot old = Load(net);
                if (command == Set)
                {
                    if (picked.Count != 1) return Select;
                    Shot shot = picked[0];
                    if (!Fits(net, shot)) return Wrong;
                    string ask = (shot.Network == "" ? Lang.T(Legacy) + "\n" : "") +
                        (old == null ? Lang.T(Set) + "?" : Lang.T(Replace)) + Signed(old) + "\n" + NetworkData.Label(net) + "\n" + Lang.T(shot.Title);
                    if (!await confirm(ask)) return null;
                    if (NetworkData.Id(selected()) != NetworkData.Id(net)) return NoNet;
                    Save(net, shot);
                    Reset();
                    return Lang.T(Title) + " - " + Dates.Exact(shot.When);
                }
                if (old == null) return Missing;
                if (command == Remove)
                {
                    if (!await confirm(Lang.T(Remove) + "?" + Signed(old) + "\n" + NetworkData.Label(net) + "\n" + Lang.T(old.Title))) return null;
                    if (NetworkData.Id(selected()) != NetworkData.Id(net)) return NoNet;
                    Clear(net);
                    Reset();
                    return Missing;
                }
                Shot now = current();
                if (now == null || now.Network != NetworkData.Id(net)) return Scan;
                picked.Clear();
                Was = old;
                Now = now;
                return "";
            }
            catch (Exception ex) { return Lang.T("Ошибка") + "\n" + ex.Message; }
        }
    }
}
