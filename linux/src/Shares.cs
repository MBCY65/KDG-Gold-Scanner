// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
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
        void ShareLook() { dirs.IsEnabled = reading == 0 && tabs.Current < TabBlue; }      // на вкладках Bluetooth и снимков не видно, у кого просим папки
        static Device Own(Device d) { var f = d as Folder; return f == null ? d : f.Of; }
        List<Device> Chosen() { return tabs.Current >= TabBlue ? new List<Device>() : table.Rows.Where(table.Picked.Contains).Select(Own).Distinct().ToList(); }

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
        void Folders() { if (AnyOpen) { foreach (Device d in devices) d.Expanded = false; Rebuild(); state.Text = "Папки свёрнуты"; } else ReadShares(table.Rows.Select(Own).Distinct().ToList()); }

        void ReadShares(IEnumerable<Device> from)
        {
            List<Device> t = from.Where(d => d.Online && d.Ports.Contains(445) && d.ShareNote != Device.Reading).ToList();
            if (t.Count == 0) { state.Text = devices.Any(d => d.Online) ? "Устройств с общими папками (порт 445) не найдено" : "Сначала нажмите \"Сканировать\": пока неизвестно, кто в сети"; return; }
            reading += t.Count; ShareLook(); int left = t.Count, net = era; var half = new List<string>(); int[] run = t.Select(d => { d.ShareNote = Device.Reading; return ++d.ShareRun; }).ToArray(); uint[] ip = t.Select(d => d.Ip).ToArray(); string[] mac = t.Select(d => d.Mac).ToArray(); Rebuild(); state.Text = "Читаю общие папки: " + string.Join(", ", t.Select(d => d.IpText));
            ShareResult.AskAll(t, n => net == era && t[n].ShareRun == run[n], (n, r) => Ui(() =>
                    {
                        Device x = t[n]; bool mine = x.ShareRun == run[n];      // начат более новый запрос - его состояние не трогаем
                        if (mine && (r == null || net != era || !x.Online || x.Ip != ip[n] || x.Mac != mac[n])) x.DropShares();      // пока спрашивали, строка могла стать другим устройством
                        else if (mine) { if (r.Half) half.Add(x.IpText); x.Shares = r.Shares; x.Locked = r.Locked; x.Unsure = r.Unsure; x.ShareNote = r.Note; x.Expanded = r.Shares.Count > 0; }
                        reading--; ShareLook(); Rebuild(); if (--left > 0) return;
                        List<Device> no = t.Where(q => q.Shares.Count == 0).ToList(); int closed = t.Sum(q => q.Locked.Count);
                        state.Text = "Общие папки прочитаны, устройств: " + (t.Count - no.Count) + (closed > 0 ? ". Закрытых папок: " + closed : "") + (half.Count > 0 ? ". Проверены не все папки: " + string.Join(", ", half) : "") + (t.Any(q => q.Shares.Count > 0 && q.ShareNote != "") ? ". Показаны не все папки: " + string.Join(", ", t.Where(q => q.Shares.Count > 0 && q.ShareNote != "").Select(q => q.IpText)) : "") + string.Concat(no.Where(q => !q.NeedLogin).GroupBy(q => q.ShareNote.Trim('(', ')')).Select(g => ". " + Kind.Up(g.Key) + ": " + string.Join(", ", g.Select(q => q.IpText))))
                            + (no.Any(q => q.NeedLogin) ? ". Нужны имя и пароль: " + string.Join(", ", no.Where(q => q.NeedLogin).Select(q => q.IpText)) + ". Выберите такое устройство и нажмите Enter: откроется файловый менеджер и спросит их" : "");
                    }));
        }

        /// <summary>Имя папки прислало чужое устройство: оно уходит только внутрь адреса smb:// и только закодированным.</summary>
        void OpenShare(Device d, string share)
        {
            uint ip = d.Ip; int at = turn; string mac = d.Mac, url = "smb://" + d.IpText + "/" + Uri.EscapeDataString(share); state.Text = "Открываю " + d.IpText + (share == "" ? "" : ", папка " + share) + "...";
            new Thread(() =>
            {
                string bad; try { bad = ShareResult.Bad(ip, mac); } catch (Exception ex) { bad = ex.Message; }
                if (at != turn) { Ui(() => { state.Text = "Папка не открыта: сеть сменилась"; }); return; }
                if (bad != null) { Ui(() => { state.Text = "Папка не открыта: " + Net.ToText(ip) + " " + bad; }); return; }
                // Общий для Linux способ попросить файловый менеджер; в адресе после кодирования кавычек не бывает
                bool ok = Run("gdbus", "call", "--session", "--timeout", "20", "--dest", "org.freedesktop.FileManager1", "--object-path", "/org/freedesktop/FileManager1", "--method", "org.freedesktop.FileManager1.ShowFolders", "['" + url.Replace("'", "%27") + "']", "") || Run("xdg-open", url);
                Ui(() => { state.Text = ok ? "Открыто в файловом менеджере: " + Net.ToText(ip) : "Файловый менеджер не открылся. Адрес папки: " + url; });
            }) { IsBackground = true, Name = "open" }.Start();
        }
        static bool Run(string what, params string[] args)
        {
            try
            {
                var i = new ProcessStartInfo(Tool.Find(what)) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }; foreach (string a in args) i.ArgumentList.Add(a);
                i.RedirectStandardOutput = i.RedirectStandardError = false;
                using (Process p = Process.Start(i)) { if (p.WaitForExit(25000)) return p.ExitCode == 0; if (what == "xdg-open") return true; try { p.Kill(true); } catch (InvalidOperationException) { } return false; }      // xdg-open может работать, пока открыта сама программа
            }
            catch (Win32Exception) { return false; }
        }
        async void OpenWeb(string url) { if (!await Tool.Open(url)) state.Text = "Браузер не открылся. Адрес страницы:\n" + url; }

        static List<string> Pages(Device d)
        {
            var l = new List<string>(); string ip = d.IpText;
            foreach (int p in new[] { 5001, 443, 80, 5000, 8080 }) if (d.Ports.Contains(p)) l.Add((p == 5001 || p == 443 ? "https://" : "http://") + ip + (p == 443 || p == 80 ? "" : ":" + p)); return l;
        }
        async void Remote(Device d)
        {
            if (!await Tool.Open("rdp://" + d.IpText)) Say("Не удалось открыть RDP. Проверьте, установлен ли клиент удалённого рабочего стола.");
        }
        void OpenIt()
        {
            if (table.Current == null || tabs.Current >= TabBlue) return; var f = table.Current as Folder; if (f != null) { OpenShare(f.Of, f.Share); return; } Device d = table.Current; List<string> w = Pages(d);
            if (w.Count > 0 && !(d.NeedLogin && d.Ports.Contains(445))) OpenWeb(w[0]); else if (d.Ports.Contains(445)) OpenShare(d, ""); else if (d.Ports.Contains(3389)) Remote(d); else state.Text = d.IpText + ": нечего открыть (нет веб-страницы, общих папок и RDP)";
        }
        void OpenMenu(ItemsControl m, Device row, List<Device> selected)
        {
            Device d = Own(row); var f = row as Folder; if (f != null) { m.Items.Add(Item("Открыть папку " + f.Share.Replace("_", "__"), () => OpenShare(d, f.Share))); m.Items.Add(new Separator()); }
            List<string> w = Pages(d); if (w.Count == 0) { w.Add("http://" + d.IpText); w.Add("https://" + d.IpText); }
            { var web = Item("Открыть в браузере", null); foreach (string u in w) { string x = u; web.Items.Add(Item(x, () => OpenWeb(x))); } m.Items.Add(web); }
            var s = Item("Общие папки", null); var read = Item("Показать папки", () => ReadShares(selected)); read.IsEnabled = dirs.IsEnabled && selected.Any(x => x.Online && x.Ports.Contains(445)); s.Items.Add(read); s.Items.Add(Item("Открыть в файловом менеджере", () => OpenShare(d, "")));
            if (d.Shares.Count > 0) s.Items.Add(new Separator()); foreach (string q in d.Shares) { string x = q; s.Items.Add(Item(d.ShareName(x).Replace("_", "__"), () => OpenShare(d, x))); }
            s.Items.Add(new Separator()); s.Items.Add(Item("Диск C: (администратор, C$)", () => OpenShare(d, "C$"))); m.Items.Add(s);
        }
    }
}
