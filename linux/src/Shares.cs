// Общие папки в главном окне Linux: кнопка "Показать папки", строки папок под устройством, открытие в файловом менеджере.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Avalonia.Controls;

namespace KdgNetScanner
{
    /// <summary>Строка папки под своим устройством. В список устройств и в файлы не попадает, живёт только в таблице.</summary>
    class Folder : Device { public Device Of; public string Share; public bool Closed { get { return Of.Locked.Contains(Share); } } }

    partial class MainWindow
    {
        Button dirs; int reading;
        static Device Own(Device d) { var f = d as Folder; return f == null ? d : f.Of; }
        List<Device> Chosen() { return table.Rows.Where(table.Picked.Contains).Select(Own).Distinct().ToList(); }

        /// <summary>Добавить под раскрытые устройства их папки. Прежние строки берём те же, чтобы выбор не терялся.</summary>
        List<Device> WithFolders(List<Device> l)
        {
            var was = table.Rows.OfType<Folder>().GroupBy(f => Tuple.Create(f.Of, f.Share)).ToDictionary(g => g.Key, g => g.First()); var r = new List<Device>();
            foreach (Device d in l)
            {
                r.Add(d); if (!d.Expanded) continue;
                foreach (string s in d.Shares) { Folder f; r.Add(was.TryGetValue(Tuple.Create(d, s), out f) ? f : new Folder { Of = d, Share = s }); }
            }
            dirs.Content = AnyOpen ? "Свернуть папки" : "Показать папки"; return r;
        }
        bool AnyOpen { get { return devices.Any(d => d.Expanded && d.Shares.Count > 0); } }

        /// <summary>Кнопка: первое нажатие читает и раскрывает, повторное сворачивает.</summary>
        void Folders() { if (AnyOpen) { foreach (Device d in devices) d.Expanded = false; Rebuild(); state.Text = "Папки свёрнуты"; } else ReadShares(devices); }

        void ReadShares(IEnumerable<Device> from)
        {
            List<Device> t = from.Where(d => d.Online && d.Ports.Contains(445) && d.ShareNote != Device.Reading).ToList();
            if (t.Count == 0) { state.Text = devices.Any(d => d.Online) ? "Устройств с общими папками (порт 445) не найдено" : "Сначала нажмите \"Сканировать\": пока неизвестно, кто в сети"; return; }
            dirs.IsEnabled = false; reading += t.Count; foreach (Device d in t) d.ShareNote = Device.Reading; Rebuild(); state.Text = "Читаю общие папки: " + string.Join(", ", t.Select(d => d.IpText));
            foreach (Device d in t)
            {
                Device x = d; uint ip = d.Ip;
                new Thread(() =>
                {
                    ShareResult r; try { r = Smb.Read(ip); } catch (Exception ex) { r = new ShareResult { Note = "(" + ex.Message + ")" }; }
                    Ui(() =>
                    {
                        if (x.Ip == ip) { x.Shares = r.Shares; x.Locked = r.Locked; x.ShareNote = r.Note; x.Expanded = r.Shares.Count > 0; } else if (x.ShareNote == Device.Reading) x.ShareNote = x.Ports.Contains(445) ? Device.Unread : "";
                        Rebuild(); if (--reading > 0) return; dirs.IsEnabled = true;
                        List<Device> no = t.Where(q => q.Shares.Count == 0).ToList(); int closed = t.Sum(q => q.Locked.Count);
                        state.Text = "Общие папки прочитаны, устройств: " + (t.Count - no.Count) + (closed > 0 ? ". Закрытых папок: " + closed : "") + string.Concat(no.Where(q => !q.NeedLogin).GroupBy(q => q.ShareNote.Trim('(', ')')).Select(g => ". " + Kind.Up(g.Key) + ": " + string.Join(", ", g.Select(q => q.IpText))))
                            + (no.Any(q => q.NeedLogin) ? ". Нужны имя и пароль: " + string.Join(", ", no.Where(q => q.NeedLogin).Select(q => q.IpText)) + ". Выберите такое устройство и нажмите Enter: откроется файловый менеджер и спросит их" : "");
                    });
                }) { IsBackground = true, Name = "shares" }.Start();
            }
        }

        /// <summary>Имя папки прислало чужое устройство: оно уходит только внутрь адреса smb:// и только закодированным.</summary>
        void OpenShare(Device d, string share)
        {
            string url = "smb://" + d.IpText + "/" + Uri.EscapeDataString(share); state.Text = "Открываю " + d.IpText + (share == "" ? "" : ", папка " + share) + "...";
            new Thread(() =>
            {
                // Общий для Linux способ попросить файловый менеджер; в адресе после кодирования кавычек не бывает
                bool ok = Run("gdbus", "call", "--session", "--timeout", "20", "--dest", "org.freedesktop.FileManager1", "--object-path", "/org/freedesktop/FileManager1", "--method", "org.freedesktop.FileManager1.ShowFolders", "['" + url.Replace("'", "%27") + "']", "") || Run("xdg-open", url);
                Ui(() => { state.Text = ok ? "Открыто в файловом менеджере: " + d.IpText : "Файловый менеджер не открылся. Адрес папки: " + url; });
            }) { IsBackground = true, Name = "open" }.Start();
        }
        static bool Run(string what, params string[] args)
        {
            try
            {
                var i = new ProcessStartInfo(Tool.Find(what)) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }; foreach (string a in args) i.ArgumentList.Add(a);
                using (Process p = Process.Start(i)) return !p.WaitForExit(25000) || p.ExitCode == 0;
            }
            catch (Win32Exception) { return false; }
        }
        async void OpenWeb(string url) { if (!await Tool.Open(url)) state.Text = "Браузер не открылся. Адрес страницы:\n" + url; }

        static List<string> Pages(Device d)
        {
            var l = new List<string>(); string ip = d.IpText;
            foreach (int p in new[] { 5001, 443, 80, 5000, 8080 }) if (d.Ports.Contains(p)) l.Add((p == 5001 || p == 443 ? "https://" : "http://") + ip + (p == 443 || p == 80 ? "" : ":" + p)); return l;
        }
        /// <summary>Enter и двойной щелчок: папка, страница устройства или его общие папки.</summary>
        void OpenIt()
        {
            if (table.Current == null) return; var f = table.Current as Folder; if (f != null) { OpenShare(f.Of, f.Share); return; } Device d = table.Current; List<string> w = Pages(d);
            if (w.Count > 0 && !(d.NeedLogin && d.Ports.Contains(445))) OpenWeb(w[0]); else if (d.Ports.Contains(445)) OpenShare(d, ""); else state.Text = d.IpText + ": нечего открыть (нет веб-страницы, общих папок и RDP)";
        }
        void OpenMenu(ItemsControl m, Device row)
        {
            Device d = Own(row); var f = row as Folder; if (f != null) { m.Items.Add(Item("Открыть папку " + f.Share.Replace("_", "__"), () => OpenShare(d, f.Share))); m.Items.Add(new Separator()); }
            List<string> w = Pages(d); if (w.Count > 0) { var web = Item("Открыть в браузере", null); foreach (string u in w) { string x = u; web.Items.Add(Item(x, () => OpenWeb(x))); } m.Items.Add(web); }
            if (!d.Ports.Contains(445)) return; var s = Item("Общие папки", null); var read = Item("Показать папки", () => ReadShares(new[] { d })); read.IsEnabled = dirs.IsEnabled && d.Online; s.Items.Add(read); s.Items.Add(Item("Открыть в файловом менеджере", () => OpenShare(d, "")));
            if (d.Shares.Count > 0) s.Items.Add(new Separator()); foreach (string q in d.Shares) { string x = q; s.Items.Add(Item(x.Replace("_", "__") + (d.Locked.Contains(x) ? " (закрыта)" : ""), () => OpenShare(d, x))); } m.Items.Add(s);
        }
    }
}
