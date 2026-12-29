// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    // Изменяем копию. Владелец заменяет рабочий экземпляр только после успешной записи.
    internal sealed class LocalBook
    {
        internal const int Limit = 4194304, Rows = 4096, People = 40, Adds = 16, AuthorRows = 512;
        const int Changes = 5120, WaitingPerAuthor = 64, MaxWaiting = People * Adds;
        const int BansPerAuthor = 1200;
        internal const int MessageMs = 5000;
        internal object Revision { get; private set; }
        readonly HashSet<string> blocked, declined;
        readonly VerificationCache cache;
        readonly string ownName;
        readonly Dictionary<string, string> names;
        // Последний путь от своего ПК нужен только для показа после потери связи.
        readonly Dictionary<string, string[]> routes = new Dictionary<string, string[]>();
        readonly List<XElement> waiting;
        internal readonly Local State;
        readonly LocalKey key;
        readonly string file;
        readonly Dictionary<string, string> keys;
        readonly Dictionary<string, XElement> changes, notes;

        internal LocalBook(LocalKey own, string name, string dir)
        {
            CheckName(name);
            key = own;
            ownName = name;
            names = new Dictionary<string, string> { { key.Id, name } };
            waiting = new List<XElement>();
            blocked = new HashSet<string>();
            declined = new HashSet<string>();
            cache = new VerificationCache();
            file = Path.Combine(dir, "signed.xml");
            State = new Local(key.Id, name, key.Id);
            keys = new Dictionary<string, string> { { key.Id, key.Public } };
            changes = new Dictionary<string, XElement>();
            notes = new Dictionary<string, XElement>();
            if (!File.Exists(file)) return;
            if (new FileInfo(file).Length > Limit * 6) throw new InvalidDataException("Состояние слишком велико");
            var doc = Parse(File.ReadAllBytes(file), "state");
            if (!LocalKey.Verify(key.Public, Canonical(doc), Attr(doc, "sig")))
                throw new InvalidDataException("Неверная подпись состояния");
            foreach (var pin in doc.Elements("pin"))
            {
                string modulus = Attr(pin, "key"), id = LocalKey.Pin(modulus);
                keys.Add(id, modulus);
                names.Add(id, Attr(pin, "name"));
                if (pin.Attribute("via") != null) routes[id] = Attr(pin, "via").Split(' ');
                if (pin.Attribute("declined") != null) declined.Add(id);
            }
            foreach (var e in doc.Elements("wait"))
            {
                var item = new XElement(Attr(e, "type"), e.Attributes().Where(a => a.Name != "type"));
                if (item.Name == "keep" && item.Attribute("human") == null) continue;
                if (item.Name != "proof") ChangeKey(item);
                waiting.Add(item);
            }
            Merge(new XElement("batch", doc.Elements().Where(e => e.Name != "no" && e.Name != "pin" &&
                e.Name != "wait" && (e.Name != "keep" || e.Attribute("human") != null))), true);
            State.ReadPrivate(doc);
        }

        internal LocalBook(LocalBook other)
        {
            Revision = other.Revision;
            key = other.key;
            ownName = other.ownName;
            names = new Dictionary<string, string>(other.names);
            routes = new Dictionary<string, string[]>(other.routes);
            waiting = new List<XElement>(other.waiting);
            blocked = new HashSet<string>(other.blocked);
            declined = new HashSet<string>(other.declined);
            cache = other.cache;
            file = other.file;
            State = other.State.Copy();
            keys = new Dictionary<string, string>(other.keys);
            changes = new Dictionary<string, XElement>(other.changes);
            notes = new Dictionary<string, XElement>(other.notes);
        }

        internal static XElement Parse(byte[] data, string root)
        {
            bool disk = root == "state";
            int max = disk ? Limit * 6 : Limit;
            if (data.Length > max) throw new InvalidDataException("Размер XML");
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = max, IgnoreWhitespace = true };
            var timer = disk ? null : Stopwatch.StartNew();
            XElement doc = null;
            int count = 0;
            using (var reader = XmlReader.Create(new StringReader(LocalKey.Utf8.GetString(data).TrimStart('\uFEFF')), settings))
            {
                while (reader.Read())
                {
                    Deadline(timer);
                    if (reader.NodeType == XmlNodeType.EndElement) continue;
                    if (reader.NodeType == XmlNodeType.XmlDeclaration && disk) continue;
                    if (reader.NodeType != XmlNodeType.Element || reader.Depth > 1 || reader.AttributeCount > 12 ||
                        reader.NamespaceURI != "" || ++count > 1 + Changes + People * (Adds + 1) + Rows * (disk ? 7 : 1))
                        throw new InvalidDataException("Структура XML");
                    var item = new XElement(reader.Name);
                    while (reader.MoveToNextAttribute())
                    {
                        if (reader.NamespaceURI != "" || reader.Value.Length > 4096)
                            throw new InvalidDataException("Поле XML");
                        item.Add(new XAttribute(reader.Name, reader.Value));
                    }
                    if (doc == null) doc = item;
                    else doc.Add(item);
                }
            }
            if (doc == null || doc.Name != root || !disk && doc.HasAttributes)
                throw new InvalidDataException("Сообщение XML");
            return doc;
        }

        internal static byte[] Encode(XElement doc)
        {
            var bytes = LocalKey.Utf8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
            if (bytes.Length > Limit) throw new InvalidDataException("Размер набора");
            return bytes;
        }

        static string Attr(XElement e, string name) { return (string)e.Attribute(name); }

        static void Fields(XElement e, string allowed)
        {
            string[] names = allowed.Split(' ');
            if (e.Attributes().Any(a => !names.Contains(a.Name.ToString())))
                throw new InvalidDataException("Лишнее поле");
        }

        internal static void CheckName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 64 || name.Any(Char.IsControl))
                throw new InvalidDataException("Имя ПК");
            XmlConvert.VerifyXmlChars(name);
        }

        static string Id(XElement e, string field)
        {
            string id = Attr(e, field);
            if (id == null || id.Length != 64 || id.Any(c => !"0123456789ABCDEF".Contains(c)))
                throw new InvalidDataException("Отпечаток");
            return id;
        }

        static string Index(XElement e)
        {
            string mac = Attr(e, "mac");
            if (String.IsNullOrEmpty(mac) || Local.Key(mac) != mac || (long)e.Attribute("version") <= 0)
                throw new InvalidDataException("MAC или версия");
            return Id(e, "author") + mac;
        }

        static string ValidateNote(XElement e)
        {
            Fields(e, "author mac version deleted CustomName Place What Brand Model Comment sig");
            string index = Index(e);
            if (e.Attributes().Any(a => a.Value.Length > (a.Name == "Comment" ? 4096 : 512) ||
                a.Value != a.Value.Trim())) throw new InvalidDataException("Поле подписи");
            Local.Note.Read(e);
            return index;
        }

        // Имя элемента, число атрибутов и пары имя-значение. BinaryWriter пишет длину UTF-8.
        static byte[] Canonical(XElement root, bool includeSignature = false)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, LocalKey.Utf8))
            {
                writer.Write("KDG Local 1");
                foreach (var e in root.DescendantsAndSelf())
                {
                    writer.Write(e.Name.ToString());
                    var attrs = e.Attributes().Where(a => includeSignature || e != root || a.Name != "sig")
                        .OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).ToList();
                    writer.Write(attrs.Count);
                    foreach (var a in attrs) { writer.Write(a.Name.ToString()); writer.Write(a.Value); }
                }
                return stream.ToArray();
            }
        }

        void Sign(XElement e) { e.SetAttributeValue("sig", key.Sign(Canonical(e))); }

        static void Deadline(Stopwatch timer)
        {
            if (timer != null && timer.ElapsedMilliseconds >= MessageMs)
                throw new TimeoutException("Время проверки сообщения");
        }

        // Копии одной книги разделяют результаты, включая отрицательные.
        // В хеш входят тип, все поля (в том числе автор) и сама подпись.
        sealed class VerificationCache
        {
            readonly Dictionary<string, bool> results = new Dictionary<string, bool>();
            readonly Queue<string> order = new Queue<string>();
#if LOCAL_TEST
            internal int Checks;
            internal Action BeforeCheck;
#endif
            internal bool Valid(XElement e, string modulus, string hash)
            {
                lock (results)
                {
                    bool ok;
                    if (results.TryGetValue(hash, out ok)) return ok;
#if LOCAL_TEST
                    Checks++;
                    if (BeforeCheck != null) BeforeCheck();
#endif
                    ok = LocalKey.Verify(modulus, Canonical(e), Attr(e, "sig"));
                    if (order.Count >= 16384) results.Remove(order.Dequeue());
                    results.Add(hash, ok);
                    order.Enqueue(hash);
                    return ok;
                }
            }
        }

        static string Digest(XElement e)
        {
            return Convert.ToBase64String(LocalKey.Hash(Canonical(e, true)));
        }

#if LOCAL_TEST
        internal Action BeforeCheck { set { cache.BeforeCheck = value; } }
        internal int Checks { get { return cache.Checks; } }
        internal int Waiting { get { return waiting.Count; } }
#endif
        internal bool Known(string id) { return Active(id) || blocked.Contains(id); }
        internal bool Active(string id) { return State.Accepts(id, id); }

        internal bool Publish(IEnumerable<Device> memory, bool comments)
        {
            bool dirty = false;
            foreach (var e in State.Offer(memory, comments).Elements("note").Where(n => Attr(n, "author") == key.Id))
            {
                string index = ValidateNote(e);
                XElement old;
                if (notes.TryGetValue(index, out old) && (long)old.Attribute("version") == (long)e.Attribute("version")) continue;
                Sign(e);
                notes[index] = new XElement(e);
                dirty = true;
            }
            if (dirty) TrimNotes();
            return dirty;
        }

        internal XElement Edge(string type, string modulus, string name, string after = null)
        {
            var e = new XElement(type, new XAttribute("by", key.Id), new XAttribute("id", LocalKey.Pin(modulus)),
                new XAttribute("name", name), new XAttribute("key", modulus));
            if (after != null) e.Add(new XAttribute("after", after), new XAttribute("human", 1));
            Sign(e);
            return e;
        }

        internal void Pair(string modulus, string name)
        {
            string id = LocalKey.Pin(modulus);
            if (Known(id) || !Active(key.Id)) throw new InvalidOperationException("Ключ уже известен");
            if (changes.Values.Count(e => e.Name == "add" && Attr(e, "by") == key.Id) >= Adds)
                throw new InvalidOperationException("Предел добавлений");
            if (State.Members.Count(m => !m.Deleted) >= People)
                throw new InvalidOperationException("Предел участников");
            CheckName(name);
            var edge = Edge("add", modulus, name);
            changes.Add(ChangeKey(edge), edge);
            keys[id] = modulus;
            names[id] = name;
            Rebuild();
            if (!Active(id)) throw new InvalidDataException("Сопряжение");
        }

        internal string[] AddedBy(string id)
        {
            return changes.Values.Where(e => e.Name == "add" && Active(Attr(e, "by")) && Attr(e, "id") == id)
                .Select(e => names[Attr(e, "by")]).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        internal bool Half(string id)
        {
            return changes.ContainsKey("add" + key.Id + id) &&
                !changes.Values.Any(e => Attr(e, "by") == id) &&
                !changes.ContainsKey("keep" + key.Id + id) &&
                !changes.Values.Any(e => e.Name != "drop" && Attr(e, "id") == id && Attr(e, "by") != key.Id);
        }

        internal void Forget(string id)
        {
            if (!Half(id)) throw new InvalidOperationException();
            changes.Remove("add" + key.Id + id);
            keys.Remove(id);
            names.Remove(id);
            routes.Remove(id);
            waiting.RemoveAll(e => Attr(e, "by") == id);
            Rebuild();
        }

        internal XElement Drop(string id)
        {
            var e = new XElement("drop", new XAttribute("by", key.Id), new XAttribute("id", id));
            Sign(e);
            return e;
        }

        internal void Remove(string id, IEnumerable<string> keep = null)
        {
            if (id == key.Id || !Active(id)) throw new InvalidOperationException("Участник недоступен");
            var retained = new HashSet<string>(keep ?? new string[0]);
            Ban(id);
            foreach (var m in State.Members.Where(m => !m.Deleted && m.Id != key.Id && m.Id != id))
            {
                if (!retained.Contains(m.Id)) Ban(m.Id);
                else changes["keep" + key.Id + m.Id] = Edge("keep", keys[m.Id], m.Name, id);
            }
            Rebuild();
        }

        void Ban(string id)
        {
            blocked.Add(id);
            changes["drop" + key.Id + id] = Drop(id);
        }

        internal sealed class Invitation
        {
            internal readonly string By, After, Name, Removed;
            internal readonly string[] Via;
            internal Invitation(string by, string after, string name, string removed, string[] via)
            {
                By = by;
                After = after;
                Name = name;
                Removed = removed;
                Via = via;
            }
        }

        internal IEnumerable<string> ExcludedNames()
        {
            return State.Members.Where(m => m.Deleted && names.ContainsKey(m.Id)).Select(m => names[m.Id]);
        }

        internal IEnumerable<Invitation> Invitations()
        {
            if (!Active(key.Id)) yield break;
            foreach (var e in changes.Values.Where(x => x.Name == "keep" && Attr(x, "id") == key.Id))
            {
                string by = Attr(e, "by"), after = Attr(e, "after"), removed;
                if (Known(by) || declined.Contains(by) || !changes.ContainsKey("drop" + by + after)) continue;
                string[] route;
                var via = routes.TryGetValue(by, out route)
                    ? route.Select(id => names.ContainsKey(id) ? names[id] : id.Substring(0, 16)).ToArray()
                    : new string[0];
                yield return new Invitation(by, after, names[by], names.TryGetValue(after, out removed) ? removed : after.Substring(0, 8), via);
            }
        }

        internal void Answer(Invitation question, bool yes)
        {
            string id = question.By;
            if (!Invitations().Any(q => q.By == id && q.After == question.After))
                throw new InvalidOperationException("Состав группы изменился");
            if (!yes) { declined.Add(id); return; }
            if (State.Members.Count(m => !m.Deleted) >= People) throw new InvalidOperationException("Предел участников");
            changes["stay" + key.Id + id] = Edge("stay", keys[id], names[id]);
            Rebuild();
        }

        internal XElement Have()
        {
            return new XElement("have", notes.Values.Select(n => new XElement("v",
                n.Attribute("author"), n.Attribute("mac"), n.Attribute("version"))));
        }

        static int Bytes(XElement e)
        {
            return LocalKey.Utf8.GetByteCount(e.ToString(SaveOptions.DisableFormatting));
        }

        internal XElement Offer(XElement have, bool includeGroup = true)
        {
            var versions = new Dictionary<string, long>();
            foreach (var v in have.Elements())
            {
                if (v.Name != "v" || versions.Count >= Rows) throw new InvalidDataException("Версии");
                Fields(v, "author mac version");
                versions.Add(Index(v), (long)v.Attribute("version"));
            }
            var batch = includeGroup ? Group() : new XElement("batch");
            int budget = Limit - Bytes(batch) - 16;
            foreach (var item in notes.OrderByDescending(n => Attr(n.Value, "author") == key.Id))
            {
                long version;
                if (versions.TryGetValue(item.Key, out version) && version >= (long)item.Value.Attribute("version")) continue;
                int bytes = Bytes(item.Value);
                if (bytes > budget) break;
                batch.Add(item.Value);
                budget -= bytes;
            }
            return batch;
        }

        static string ChangeKey(XElement e)
        {
            string id = Id(e, "id"), by = Id(e, "by");
            if (e.Name == "drop")
            {
                Fields(e, "by id sig");
                return "drop" + by + id;
            }
            if (e.Name != "add" && e.Name != "keep" && e.Name != "stay") throw new InvalidDataException("Изменение группы");
            if (e.Name == "keep")
            {
                Fields(e, "by id key name after human sig");
                if (Attr(e, "human") != "1") throw new InvalidDataException("Старое подтверждение");
                string after = Id(e, "after");
                if (after == id || after == by) throw new InvalidDataException("Подтверждение");
            }
            else Fields(e, "by id key name sig");
            CheckName(Attr(e, "name"));
            if (id == by || Attr(e, "key") == null || LocalKey.Pin(Attr(e, "key")) != id)
                throw new InvalidDataException("Ключ участника");
            return e.Name.LocalName + by + id;
        }

        internal XElement Group()
        {
            var batch = new XElement("batch");
            foreach (var e in changes.Values)
                if (e.Name == "drop" || Active(Attr(e, "by")) && Active(Attr(e, "id"))) batch.Add(e);
            // Открытый ключ нужен только для проверки исходной подписи запрета.
            foreach (var by in changes.Values.Where(e => e.Name == "drop").Select(e => Attr(e, "by")).Distinct())
                batch.Add(new XElement("proof", new XAttribute("key", keys[by])));
            return batch;
        }

        HashSet<string> Reachable(HashSet<string> denied)
        {
            var seen = new HashSet<string>();
            if (denied.Contains(key.Id)) return seen;
            var edges = changes.Values.Where(e => e.Name != "drop").ToLookup(e => Attr(e, "by"), e => Attr(e, "id"));
            var queue = new Queue<string>();
            seen.Add(key.Id);
            queue.Enqueue(key.Id);
            while (queue.Count != 0)
            {
                string by = queue.Dequeue();
                foreach (string id in edges[by].OrderBy(x => x, StringComparer.Ordinal))
                {
                    if (denied.Contains(id) || !seen.Add(id)) continue;
                    if (seen.Count > People) throw new InvalidDataException("Предел участников");
                    routes[id] = by == key.Id ? new[] { by } : new[] { by }.Concat(routes[by]).ToArray();
                    queue.Enqueue(id);
                }
            }
            return seen;
        }

        void Rebuild()
        {
            Revision = new object();
            var live = Reachable(blocked);
            foreach (var id in routes.Keys.Where(blocked.Contains).ToList()) routes.Remove(id);
            var members = new List<Local.Member>();
            var needed = new HashSet<string>(live) { key.Id };
            var authors = new Dictionary<string, string>();
            foreach (var item in changes.ToArray())
            {
                var e = item.Value;
                string by = Attr(e, "by"), id = Attr(e, "id");
                if (e.Name == "drop")
                {
                    needed.Add(by);
                    authors[id] = by;
                    continue;
                }
                if (blocked.Contains(by) || blocked.Contains(id))
                {
                    changes.Remove(item.Key);
                    continue;
                }
                needed.Add(by);
                needed.Add(id);
                if (e.Name == "keep") needed.Add(Attr(e, "after"));
            }
            foreach (var d in authors)
                members.Add(new Local.Member(d.Key, d.Key, d.Key, d.Value, true));
            var edges = changes.Values.Where(e => e.Name != "drop" && live.Contains(Attr(e, "by")))
                .OrderBy(e => e.Name != "add").ThenBy(e => Attr(e, "by"), StringComparer.Ordinal)
                .ToLookup(e => Attr(e, "id"));
            foreach (var id in live)
            {
                var added = edges[id].FirstOrDefault();
                string name = id == key.Id ? ownName : Attr(added, "name");
                names[id] = name;
                members.Add(new Local.Member(id, name, id, added == null ? id : Attr(added, "by"), false));
            }
            State.SetMembers(members);
            foreach (var index in notes.Keys.Where(i => !live.Contains(Attr(notes[i], "author"))).ToList()) notes.Remove(index);
            // Если запрет пришёл раньше приглашения, нужен прежний ключ автора.
            // Этот запас не занимает места в составе группы.
            foreach (var id in keys.Keys.Where(i => !needed.Contains(i)).Reverse().Take(MaxWaiting))
                needed.Add(id);
            foreach (var id in keys.Keys.Where(i => !needed.Contains(i)).ToList())
            {
                keys.Remove(id);
                names.Remove(id);
                routes.Remove(id);
                declined.Remove(id);
            }
        }

        // Сначала группируем по источнику. Каждый доступный источник обрабатывается
        // один раз, даже если его ключ пришёл в конце пакета.
        bool MergeGroup(List<XElement> incoming, bool loading, Stopwatch timer)
        {
            if (incoming.Count == 0 && waiting.Count == 0 && !loading) return false;
            var proofs = new Dictionary<string, string>();
            var unique = new Dictionary<string, XElement>();
            foreach (var e in incoming.Concat(waiting))
            {
                Deadline(timer);
                if (e.Name == "proof")
                {
                    Fields(e, "key");
                    string modulus = Attr(e, "key");
                    proofs[LocalKey.Pin(modulus)] = modulus;
                    continue;
                }
                string index = ChangeKey(e), by = Attr(e, "by");
                XElement old;
                if ((!loading && by == key.Id) || (Attr(e, "sig") ?? "").Length != 344 ||
                    changes.TryGetValue(index, out old) && (e.Name != "keep" || Attr(e, "sig") == Attr(old, "sig"))) continue;
                unique[Digest(e)] = e;
            }
            var pending = unique.ToLookup(p => Attr(p.Value, "by"));
            var queue = new Queue<string>(pending.Select(g => g.Key).Where(by => keys.ContainsKey(by) ||
                blocked.Contains(by) && proofs.ContainsKey(by)));
            var done = new HashSet<string>();
            var deferred = new List<XElement>();
            bool dirty = false;
            int people = State.Members.Count(m => !m.Deleted);
            var counts = changes.Values.Where(e => e.Name == "add").GroupBy(e => Attr(e, "by"))
                .ToDictionary(g => g.Key, g => g.Count());
            while (queue.Count > 0)
            {
                string by = queue.Dequeue();
                if (!done.Add(by)) continue;
                string modulus;
                if (!keys.TryGetValue(by, out modulus)) modulus = proofs[by];
                int adds;
                counts.TryGetValue(by, out adds);
                foreach (var pair in pending[by].OrderBy(p => p.Value.Name != "drop")
                    .ThenBy(p => Attr(p.Value, "id"), StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal))
                {
                    Deadline(timer);
                    var e = pair.Value;
                    string id = Attr(e, "id"), index = e.Name.LocalName + by + id;
                    XElement prior;
                    if (changes.TryGetValue(index, out prior) && (e.Name != "keep" ||
                        String.CompareOrdinal(Attr(prior, "sig"), Attr(e, "sig")) <= 0)) continue;
                    if (!cache.Valid(e, modulus, pair.Key)) continue;
                    if (e.Name == "drop")
                    {
                        if (!keys.ContainsKey(by))
                        {
                            keys[by] = modulus;
                            names[by] = by.Substring(0, 8);
                        }
                        blocked.Add(id);
                        if (proofs.ContainsKey(id) && pending.Contains(id)) queue.Enqueue(id);
                    }
                    else
                    {
                        if (blocked.Contains(by) || blocked.Contains(id)) continue;
                        if (e.Name == "keep" && !changes.ContainsKey("drop" + by + Attr(e, "after")))
                        {
                            deferred.Add(e);
                            continue;
                        }
                        if (e.Name == "add" && adds >= Adds) continue;
                        if (!keys.ContainsKey(id))
                        {
                            if (!loading && people >= People) continue;
                            people++;
                            keys[id] = Attr(e, "key");
                            names[id] = Attr(e, "name");
                            if (pending.Contains(id)) queue.Enqueue(id);
                        }
                        if (e.Name == "add") adds++;
                    }
                    changes[index] = new XElement(e);
                    dirty = true;
                }
            }
            var next = deferred.Concat(pending.Where(g => !done.Contains(g.Key)).SelectMany(g => g.Select(p => p.Value)))
                .Where(e => e.Name == "drop" || !blocked.Contains(Attr(e, "id")) && !blocked.Contains(Attr(e, "by")))
                .GroupBy(e => Attr(e, "by")).SelectMany(g => g.Take(WaitingPerAuthor)).Take(MaxWaiting).ToList();
            // Указатель на ключ отдельно от запрета не даёт ему полномочий.
            // Сохраняем его в очереди до получения запрета самого автора.
            foreach (var proof in proofs.Where(p => !keys.ContainsKey(p.Key)).Take(MaxWaiting - next.Count))
                next.Add(new XElement("proof", new XAttribute("key", proof.Value)));
            if (!waiting.Select(Digest).SequenceEqual(next.Select(Digest)))
            {
                waiting.Clear();
                waiting.AddRange(next.Select(e => new XElement(e)));
                dirty = true;
            }
            if (loading || dirty)
            {
                Rebuild();
                // При переполнении отклоняем весь приём до выдачи данных.
                // Оставляем запас на локальное исключение со всеми галочками.
                if (!loading)
                {
                    var group = Group();
                    if (group.Elements("drop").Where(e => Attr(e, "by") != key.Id)
                        .GroupBy(e => Attr(e, "by")).Any(g => g.Count() > BansPerAuthor))
                        throw new InvalidDataException("Слишком много запретов одного автора");
                    if (group.Elements().Count() > Changes - People * 2 || Bytes(group) > Limit - 128 * 1024)
                        throw new InvalidDataException("Размер истории группы");
                }
            }
            Deadline(timer);
            return dirty;
        }

        // Лимит чужого автора не расходует место собственных подписей.
        // Включаем в бюджет и экранирование длинных комментариев в XML.
        void TrimNotes()
        {
            int left = Rows, bytes = Limit * 2;
            foreach (var author in notes.GroupBy(n => Attr(n.Value, "author"))
                .OrderByDescending(g => g.Key == key.Id).ThenBy(g => g.Key, StringComparer.Ordinal).ToList())
            {
                bool own = author.Key == key.Id;
                int count = own ? Rows : AuthorRows, space = own ? Limit : Limit / 4;
                foreach (var n in author.OrderByDescending(x => (long)x.Value.Attribute("version")).ThenBy(x => x.Key, StringComparer.Ordinal))
                {
                    int size = Bytes(n.Value);
                    if (left > 0 && count > 0 && size <= space && size <= bytes)
                    {
                        left--;
                        count--;
                        space -= size;
                        bytes -= size;
                        continue;
                    }
                    if (own) throw new InvalidDataException("Число или размер своих подписей");
                    notes.Remove(n.Key);
                    State.ForgetNote(author.Key, Attr(n.Value, "mac"));
                }
            }
        }

        internal bool Merge(XElement batch, bool loading = false, Stopwatch elapsed = null)
        {
            var pending = batch.Elements().Where(e => e.Name != "note").ToList();
            if ((!loading && pending.Count > Changes) || batch.Elements("note").Count() > Rows)
                throw new InvalidDataException("Число записей");
            var timer = loading ? null : elapsed ?? Stopwatch.StartNew();
            bool dirty = MergeGroup(pending, loading, timer);
            var verified = new XElement("local", new XAttribute("format", 1));
            foreach (var n in batch.Elements("note"))
            {
                Deadline(timer);
                string index = ValidateNote(n), author = Attr(n, "author");
                XElement old;
                if (!loading && author == key.Id || !Active(author) ||
                    notes.TryGetValue(index, out old) && (long)old.Attribute("version") >= (long)n.Attribute("version") ||
                    !cache.Valid(n, keys[author], Digest(n))) continue;
                notes[index] = new XElement(n);
                verified.Add(n);
                dirty = true;
            }
            State.Merge(verified, loading);
            if (dirty || loading) TrimNotes();
            Deadline(timer);
            return dirty;
        }

        internal void Save(Action<Action> commit = null)
        {
            var doc = new XElement("state", changes.Values, notes.Values);
            foreach (var item in keys.Where(k => k.Key != key.Id))
                doc.Add(new XElement("pin", new XAttribute("key", item.Value), new XAttribute("name", names[item.Key]),
                    routes.ContainsKey(item.Key) && !Active(item.Key) ? new XAttribute("via", string.Join(" ", routes[item.Key])) : null,
                    declined.Contains(item.Key) ? new XAttribute("declined", true) : null));
            foreach (var e in waiting)
                doc.Add(new XElement("wait", new XAttribute("type", e.Name.LocalName), e.Attributes()));
            State.WritePrivate(doc);
            if (doc.Elements().Count() > Changes + People * (Adds + 1) + Rows * 7 || Bytes(doc) > Limit * 5)
                throw new InvalidDataException("Состояние слишком велико");
            Sign(doc);
            Local.WriteFile(file, doc, commit);
        }
    }
}
