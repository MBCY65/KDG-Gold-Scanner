// SPDX-License-Identifier: Apache-2.0
// Один экземпляр на ПК. Вызывается последовательно. Сеть и проверка подлинности - вне движка.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public sealed class Local
    {
        public enum Field { CustomName, Place, What, Brand, Model, Comment }
        static readonly Field[] Fields = (Field[])Enum.GetValues(typeof(Field));

        public sealed class Member
        {
            public readonly string Id, Name, Fingerprint, AddedBy;
            public readonly bool Deleted;

            internal Member(string id, string name, string fingerprint, string by, bool deleted)
            {
                Id = Required(id);
                Name = Required(name);
                Fingerprint = Required(fingerprint);
                AddedBy = Required(by);
                Deleted = deleted;
            }

            internal XElement Xml()
            {
                return new XElement("member", new XAttribute("id", Id), new XAttribute("name", Name),
                    new XAttribute("key", Fingerprint), new XAttribute("by", AddedBy), new XAttribute("deleted", Deleted));
            }
        }

        public sealed class Note
        {
            public readonly string Mac, Author;
            public readonly long Version;
            public readonly bool Deleted;
            readonly string[] values;
            public string this[Field field] { get { return values[(int)field]; } }

            internal Note(string mac, string author, long version, string[] data)
            {
                Mac = Required(Key(mac));
                Author = Required(author);
                if (version <= 0) throw new InvalidDataException("Версия");
                Version = version;
                values = data;
                Deleted = data.All(x => x == "");
            }

            internal XElement Xml()
            {
                var e = new XElement("note", new XAttribute("mac", Mac), new XAttribute("author", Author),
                    new XAttribute("version", Version), new XAttribute("deleted", Deleted));
                foreach (Field f in Fields)
                    if (this[f] != "") e.Add(new XAttribute(f.ToString(), this[f]));
                return e;
            }

            internal static Note Read(XElement e)
            {
                var values = Fields.Select(f => Clean((string)e.Attribute(f.ToString()))).ToArray();
                var n = new Note((string)e.Attribute("mac"), (string)e.Attribute("author"),
                    (long)e.Attribute("version"), values);
                if ((bool)e.Attribute("deleted") != n.Deleted ||
                    n[Field.What] == "" && (n[Field.Brand] != "" || n[Field.Model] != ""))
                    throw new InvalidDataException("Некорректная подпись");
                return n;
            }
        }

        public readonly string Id;
        readonly HashSet<string> denied = new HashSet<string>();
        readonly Dictionary<string, Member> group = new Dictionary<string, Member>();
        readonly Dictionary<Tuple<string, string>, Note> notes = new Dictionary<Tuple<string, string>, Note>();
        readonly Dictionary<Tuple<string, string, Field>, long> refused = new Dictionary<Tuple<string, string, Field>, long>();
        long sequence;

        public Local(string id, string name, string fingerprint, string addedBy = null)
        {
            var self = new Member(id, name, fingerprint, addedBy ?? id, false);
            Id = id;
            group.Add(id, self);
        }

        static string Required(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Пустой ключ или имя");
            return XmlConvert.VerifyXmlChars(value);
        }

        static string Clean(string value) { return XmlConvert.VerifyXmlChars((value ?? "").Trim()); }

        internal static string Key(string mac)
        {
            if (String.IsNullOrEmpty(mac) || mac.Length != 12 && mac.Length != 17) return "";
            for (int i = 0; i < mac.Length; i++)
            {
                if (mac.Length == 17 && i % 3 == 2)
                {
                    if (mac[i] != mac[2] || mac[i] != '-' && mac[i] != ':') return "";
                }
                else if (!Uri.IsHexDigit(mac[i])) return "";
            }
            byte[] bytes = Net.ParseMac(mac);
            if (bytes == null || (bytes[0] & 1) != 0 || bytes.All(b => b == 0)) return "";
            return BitConverter.ToString(bytes);
        }

        internal int ReceivedNames
        {
            get { return notes.Values.Count(n => n.Author != Id && Active(n.Author) && !n.Deleted && n[Field.CustomName] != ""); }
        }

        public IEnumerable<Member> Members { get { return group.Values.OrderBy(m => m.Id, StringComparer.Ordinal); } }

        bool Active(string id)
        {
            Member m;
            return group.TryGetValue(id, out m) && !m.Deleted &&
                !denied.Contains(m.Fingerprint);
        }

        public bool Accepts(string id, string fingerprint)
        {
            return Active(Id) && Active(id) && group[id].Fingerprint == fingerprint;
        }

        public bool Add(string id, string name, string fingerprint)
        {
            if (!Active(Id) || group.ContainsKey(id) || group.Values.Any(x => x.Fingerprint == fingerprint)) return false;
            group.Add(id, new Member(id, name, fingerprint, Id, false));
            return true;
        }

        public void Remove(string id)
        {
            Member m = group[id];
            denied.Add(m.Fingerprint);
            group[id] = new Member(id, m.Name, m.Fingerprint, m.AddedBy, true);
            Purge();
        }

        internal void SetMembers(IEnumerable<Member> members)
        {
            group.Clear();
            denied.Clear();
            foreach (var m in members)
            {
                group.Add(m.Id, m);
                if (m.Deleted) denied.Add(m.Fingerprint);
            }
            foreach (var index in notes.Keys.Where(k => !Active(k.Item1)).ToList()) notes.Remove(index);
            foreach (var index in refused.Keys.Where(k => !Active(k.Item1)).ToList()) refused.Remove(index);
        }

        internal void ForgetNote(string author, string mac)
        {
            notes.Remove(Tuple.Create(author, mac));
            foreach (Field f in Fields) refused.Remove(Tuple.Create(author, mac, f));
        }

        void Purge()
        {
            foreach (var key in notes.Keys.Where(k => group.ContainsKey(k.Item1) && !Active(k.Item1)).ToList())
                notes.Remove(key);
        }

        // Если при первом знакомстве оба уже записали себя, сохраняем имя пригласившего.
        static bool Prefer(Member a, Member b)
        {
            if (a.Deleted != b.Deleted) return a.Deleted;
            if ((a.Id == a.AddedBy) != (b.Id == b.AddedBy)) return a.Id != a.AddedBy;
            int order = String.CompareOrdinal(a.AddedBy, b.AddedBy);
            return order != 0 ? order > 0 : String.CompareOrdinal(a.Name, b.Name) > 0;
        }

        static bool Prefer(Note a, Note b)
        {
            if (a.Version != b.Version) return a.Version > b.Version;
            if (a.Deleted != b.Deleted) return a.Deleted;
            // Даже для двух разных снимков одной версии порядок один на всех ПК.
            foreach (Field f in Fields)
            {
                int order = String.CompareOrdinal(a[f], b[f]);
                if (order != 0) return order > 0;
            }
            return false;
        }

        public void Merge(XElement batch) { Merge(batch, false); }

        internal void Merge(XElement batch, bool loading)
        {
            if (batch.Name != "local" || (int?)batch.Attribute("format") != 1)
                throw new InvalidDataException("Формат обмена");
            var members = batch.Elements("member").Select(e => new Member((string)e.Attribute("id"),
                (string)e.Attribute("name"), (string)e.Attribute("key"), (string)e.Attribute("by"),
                (bool)e.Attribute("deleted"))).ToList();
            var incoming = batch.Elements("note").Select(Note.Read).ToList();
            foreach (var same in members.Concat(group.Values).GroupBy(m => m.Id))
                if (same.Select(m => m.Fingerprint).Distinct().Count() > 1)
                    throw new InvalidDataException("Смена ключа требует нового id");
            foreach (Member m in members)
            {
                if (m.Deleted) denied.Add(m.Fingerprint);
                Member old;
                if (!group.TryGetValue(m.Id, out old) || Prefer(m, old))
                    group[m.Id] = m;
            }
            foreach (Note n in incoming)
            {
                if (!loading && n.Author == Id) continue;
                var key = Tuple.Create(n.Author, n.Mac);
                Note old;
                if (!notes.TryGetValue(key, out old) || Prefer(n, old))
                    notes[key] = n;
                if (n.Author == Id) sequence = Math.Max(sequence, n.Version);
            }
            Purge();
        }

        static string[] Own(Device d, bool comments)
        {
            bool answered = d.Answered && !String.IsNullOrWhiteSpace(d.What);
            return new[] { Clean(d.CustomName), Clean(d.Place), answered ? Clean(d.What) : "",
                answered ? Clean(d.Brand) : "", answered ? Clean(d.Model) : "", comments ? Clean(d.Comment) : "" };
        }

        void Update(string mac, string[] values)
        {
            Note old;
            var key = Tuple.Create(Id, mac);
            if (notes.TryGetValue(key, out old) ? Fields.All(f => values[(int)f] == old[f]) : values.All(s => s == "")) return;
            notes[key] = new Note(mac, Id, checked(++sequence), values);
        }

        // Только полная своя память. Отсутствие в очередном проходе не означает удаления.
        public XElement Offer(IEnumerable<Device> memory, bool comments = false)
        {
            if (!Active(Id)) throw new InvalidOperationException("Этот ПК исключён из группы");
            var remaining = new HashSet<string>(notes.Values.Where(n => n.Author == Id && !n.Deleted).Select(n => n.Mac));
            foreach (var rows in memory.GroupBy(d => Key(d.Mac)).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                if (rows.Key == "") continue;
                remaining.Remove(rows.Key);
                var own = rows.Distinct().Select(d => Own(d, comments)).ToList();
                Update(rows.Key, own.All(a => a.SequenceEqual(own[0])) ? own[0] : Empty());
            }
            foreach (string mac in remaining.OrderBy(s => s, StringComparer.Ordinal))
                Update(mac, Empty());
            return Snapshot(false);
        }

        static string[] Empty() { return Fields.Select(f => "").ToArray(); }

        XElement Snapshot(bool disk)
        {
            return new XElement("local", new XAttribute("format", 1), Members.Select(m => m.Xml()),
                notes.Values.Where(n => disk || Active(n.Author)).OrderBy(n => n.Author, StringComparer.Ordinal)
                    .ThenBy(n => n.Mac, StringComparer.Ordinal).Select(n => n.Xml()));
        }

        public static string FileName { get { return Path.Combine(Place.Dir, "local.xml"); } }

        internal Local Copy()
        {
            Member self = group[Id];
            var copy = new Local(Id, self.Name, self.Fingerprint);
            foreach (var m in group) copy.group[m.Key] = m.Value;
            copy.denied.UnionWith(denied);
            foreach (var n in notes) copy.notes.Add(n.Key, n.Value);
            foreach (var r in refused) copy.refused.Add(r.Key, r.Value);
            copy.sequence = sequence;
            return copy;
        }

        internal void WritePrivate(XElement doc)
        {
            doc.SetAttributeValue("owner", Id);
            doc.SetAttributeValue("sequence", sequence);
            foreach (var r in refused)
                doc.Add(new XElement("no", new XAttribute("author", r.Key.Item1), new XAttribute("mac", r.Key.Item2),
                    new XAttribute("field", r.Key.Item3), new XAttribute("version", r.Value)));
        }

        public void Save()
        {
            var doc = Snapshot(true);
            WritePrivate(doc);
            Directory.CreateDirectory(Place.Dir);
            WriteFile(FileName, doc);
        }

        internal static void WriteFile(string path, XElement doc, Action<Action> commit = null)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    doc.Save(stream);
                    stream.Flush(true);
                }
                Action replace = delegate
                {
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                };
                if (commit == null) replace();
                else commit(replace);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static Local Load(string id, string name, string fingerprint)
        {
            var state = new Local(id, name, fingerprint);
            if (!File.Exists(FileName)) return state;
            XElement doc;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = XmlReader.Create(FileName, settings)) doc = XElement.Load(reader);
            if ((string)doc.Attribute("owner") != id) throw new InvalidDataException("Другой ПК");
            state.group.Clear();
            state.sequence = (long)doc.Attribute("sequence");
            state.Merge(doc, true);
            if (!state.group.ContainsKey(id) || state.group[id].Fingerprint != fingerprint)
                throw new InvalidDataException("Другой ключ ПК");
            state.ReadPrivate(doc);
            return state;
        }

        internal void ReadPrivate(XElement doc)
        {
            if ((string)doc.Attribute("owner") != Id || (long)doc.Attribute("sequence") < sequence)
                throw new InvalidDataException("Состояние ПК");
            sequence = (long)doc.Attribute("sequence");
            foreach (var e in doc.Elements("no"))
            {
                var field = (Field)Enum.Parse(typeof(Field), (string)e.Attribute("field"));
                refused.Add(Tuple.Create((string)e.Attribute("author"), (string)e.Attribute("mac"), field),
                    (long)e.Attribute("version"));
            }
        }

        static bool Different(string a, string b)
        {
            return !String.IsNullOrWhiteSpace(a) && !String.IsNullOrWhiteSpace(b) &&
                !String.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        static bool Twins(Device a, Device b)
        {
            return Different(a.HostName, b.HostName) || Different(a.SaysModel, b.SaysModel) ||
                Different(a.Says, b.Says) || a.Answered && b.Answered &&
                (Different(a.What, b.What) || Different(a.Brand, b.Brand) || Different(a.Model, b.Model));
        }

        bool Mismatch(Device d, Note n)
        {
            if (Refused(n, Field.What)) return false;
            return !Refused(n, Field.Model) && Different(d.SaysModel, n[Field.Model]) || d.Answered &&
                (Different(d.What, n[Field.What]) ||
                 !Refused(n, Field.Brand) && Different(d.Brand, n[Field.Brand]) ||
                 !Refused(n, Field.Model) && Different(d.Model, n[Field.Model]));
        }

        public sealed class Option
        {
            public readonly Field Field;
            public readonly Note Note;
            public readonly string From;
            internal readonly string Computer;
            public string Value { get { return Note[Field]; } }

            internal Option(Note note, Field field, Member member)
            {
                Note = note;
                Field = field;
                Computer = member.Name;
                From = "получено от " + member.Name;
            }
        }

        // Для карточки. В Device и Store автоматические подстановки не записываются.
        public sealed class View
        {
            internal readonly Device Device;
            internal readonly List<Option> options = new List<Option>();
            internal readonly Dictionary<Field, Option> used = new Dictionary<Field, Option>();
            internal readonly string[] values;
            public readonly bool Twin;
            public bool Ask { get { return options.Any(o => !used.ContainsKey(o.Field)); } }
            public IEnumerable<Option> Options { get { return options.AsReadOnly(); } }
            public string this[Field f] { get { return values[(int)f]; } }
            public string Source(Field f) { return used.ContainsKey(f) ? used[f].From : ""; }

            internal View(Device device, string[] own, bool twin)
            {
                Device = device;
                values = own;
                Twin = twin;
            }
        }

        bool Refused(Note n, Field f)
        {
            long version;
            return refused.TryGetValue(Tuple.Create(n.Author, n.Mac, f), out version) && n.Version <= version;
        }

        static bool Seen(Device d) { return d.Online && d.Checked && Key(d.Mac) != ""; }

        public Dictionary<Device, View> Apply(IEnumerable<Device> scanned, IEnumerable<Device> memory)
        {
            var result = new Dictionary<Device, View>();
            if (!Active(Id)) return result;
            var found = scanned.Where(Seen).Distinct().ToLookup(d => Key(d.Mac));
            var known = memory.ToLookup(d => Key(d.Mac));
            var received = notes.Values.Where(n => n.Author != Id && !n.Deleted && Active(n.Author))
                .OrderBy(n => n.Author, StringComparer.Ordinal).ToLookup(n => n.Mac);
            foreach (var rows in found)
            {
                string mac = rows.Key;
                var saved = known[mac].Distinct().ToList();
                var all = rows.Union(saved).ToList();
                var candidates = received[mac].ToList();
                if (candidates.Count == 0) continue;
                bool ambiguous = saved.Count > 1 || rows.Count() > 1 || saved.Count == 1 && Twins(saved[0], rows.First());
                bool twin = ambiguous ||
                    all.Any(d => candidates.Any(n => Mismatch(d, n)));
                foreach (Device d in rows)
                {
                    var values = Own(d, true);
                    if (saved.Count == 1 && !ambiguous)
                    {
                        var mine = Own(saved[0], true);
                        foreach (Field f in Fields)
                            if (values[(int)f] == "") values[(int)f] = mine[(int)f];
                    }
                    var view = new View(d, values, twin);
                    foreach (Field f in Fields)
                    {
                        if (values[(int)f] != "") continue;
                        var choices = candidates.Where(n => n[f] != "" && !Refused(n, f) &&
                            (f != Field.Brand && f != Field.Model || !Refused(n, Field.What)))
                            .Select(n => new Option(n, f, group[n.Author])).ToList();
                        if (choices.Count == 0) continue;
                        view.options.AddRange(choices);
                        if (twin || choices.Any(o => o.Value != choices[0].Value)) continue;
                        if ((f == Field.Brand || f == Field.Model) && values[(int)Field.What] == "") continue;
                        if (f == Field.Model && view.options.Any(o => o.Field == Field.Brand) &&
                            values[(int)Field.Brand] == "") continue;
                        view.used.Add(f, choices[0]);
                        values[(int)f] = choices[0].Value;
                    }
                    if (view.options.Count > 0) result.Add(d, view);
                }
            }
            return result;
        }

        public void Reject(Option option)
        {
            Note n = option.Note;
            if (!Refused(n, option.Field)) refused[Tuple.Create(n.Author, n.Mac, option.Field)] = n.Version;
        }

        public void Reject(Note note)
        {
            foreach (Field f in Fields)
                if (!Refused(note, f)) refused[Tuple.Create(note.Author, note.Mac, f)] = note.Version;
        }

        public bool Choose(View view, Option option)
        {
            Note n = option.Note, current;
            Device d = view.Device;
            Field f = option.Field;
            if (!view.options.Contains(option) || !Seen(d) || Key(d.Mac) != n.Mac ||
                !Active(Id) || !Active(n.Author) || Refused(n, f) ||
                !notes.TryGetValue(Tuple.Create(n.Author, n.Mac), out current) || current != n ||
                Own(d, true)[(int)f] != "") return false;
            if (f == Field.Brand || f == Field.Model)
            {
                if (Different(d.What, n[Field.What]) || Refused(n, Field.What)) return false;
                if (f == Field.Model && d.Answered && Different(d.Brand, n[Field.Brand])) return false;
            }
            if (f == Field.What || f == Field.Brand || f == Field.Model)
            {
                if (!d.Answered)
                {
                    d.Brand = d.Model = "";
                    d.What = n[Field.What];
                }
            }
            switch (f)
            {
                case Field.CustomName: d.CustomName = option.Value; break;
                case Field.Place: d.Place = option.Value; break;
                case Field.Brand: d.Brand = option.Value; break;
                case Field.Model: d.Model = option.Value; break;
                case Field.Comment: d.Comment = option.Value; break;
            }
            foreach (var other in view.options.Where(o => o.Field == f && o.Value != option.Value)) Reject(other);
            return true;
        }
    }
}
