// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using Avalonia;
using Avalonia.Media;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace KdgNetScanner
{
    static class Program
    {
        public const string WmName = "kdg-gold-scanner";      // по нему оболочка Linux находит значок программы
        [STAThread]
        static int Main(string[] args)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); try { Settings settings = Settings.Load(); People.Off = !settings.BaseOn; People.At = settings.ShareUrl; Lang.Use(settings.Lang); } catch (Exception) { Lang.Use(""); }      // до первого окна
            if (args.Length > 0 && args[0] == "/scan") return Console_(args);
            if (args.Length > 0 && args[0] == "/shares") return Smb.Child(args);
            if (args.Length > 0 && args[0] == "/wifi") return Wifi_();
            // Шрифт - обычный шрифт системы без засечек; сам Avalonia при некоторых языках выбирает шрифт с засечками
            string font = Tool.Run("fc-match", "-f %{family} sans-serif", 1500).Split(',')[0].Trim(); var app = AppBuilder.Configure<ScannerApp>().UsePlatformDetect(); if (font != "") app = app.With(new FontManagerOptions { DefaultFamilyName = font });
            return app.With(new X11PlatformOptions { WmClass = WmName }).StartWithClassicDesktopLifetime(args);
        }

        /// <summary>Эфир без окна: KDG_Gold_Scanner /wifi</summary>
        static int Wifi_()
        {
            string on, err; WifiLink w = Air.Linked(); List<Bss> l = Air.Listen(out on, out err); if (err != "") Out(err); if (w != null) Console.WriteLine("connected: " + w.Ssid + ", " + (w.Quality < 0 ? "?" : w.Quality + "") + "%, down " + w.Down + ", up " + w.Up + " Mbit/s");
            if (l != null) { foreach (Bss b in Bss.Sorted(l, "", -1, false)) Console.WriteLine(string.Join(" | ", Enumerable.Range(0, Bss.Heads.Length).Select(c => b.Cell(c))));      // имя сети - чужой текст, не переводится
 Out(Air.Advise(l, on)); }
            return 0;
        }

        /// <summary>Сканирование без окна: KDG_Gold_Scanner /scan [от до]</summary>
        static void Out(string s) { Console.WriteLine(Words.Each(s)); }
        static int Console_(string[] args)
        {
            Adapter a = Net.Adapters().FirstOrDefault(x => x.HasGateway); if (a == null) { Console.Error.WriteLine("Network not found"); return 1; }
            uint from = a.First, to = a.Last; if (args.Length > 2 && (!Net.TryParse(args[1], out from) || !Net.TryParse(args[2], out to))) { Console.Error.WriteLine("Use addresses like 192.168.1.1"); return 1; }
            if (to < from || to - from > 4095) { Console.Error.WriteLine("Use a range of up to 4096 addresses"); return 1; }
            Out(a + " " + Net.ToText(from) + " - " + Net.ToText(to));
            var ips = new List<uint>(); for (uint i = 0; i <= to - from; i++) ips.Add(from + i);
            var done = new ManualResetEvent(false); var l = new List<HostResult>(); var settings = Settings.Load(); var sc = new Scanner(settings) { Plan = ScanPlan.ForRange(ips, a, Net.Adapters(), null, settings) }; Kind.Refresh(); var w = System.Diagnostics.Stopwatch.StartNew();
            sc.Detailed += r => { lock (l) l.Add(r); }; sc.Finished += s => done.Set(); sc.Start(ips); done.WaitOne();
            bool air; long mine = Pace.Mine(a.Ip, out air);
            var rows = l.OrderBy(x => x.Ip).Select(r =>
            {
                var d = new Device { Ip = r.Ip, Mac = r.Mac, HostName = r.HostName ?? "", Says = r.Says, SaysModel = r.SaysModel, SaysFrom = r.SaysFrom, SaysAlso = r.SaysAlso, Services = r.Services, Ports = r.Ports ?? new List<int>(), TvPorts = r.TvPorts, Lag = r.Lag, Web = r.Web, Ttl = r.Ttl, AppleHint = r.AppleHint, WsdPc = r.WsdPc, Online = true };
                sc.Plan.Mark(d, a); return new { r, d };
            }).ToList();
            Base.Own(rows.Select(x => x.d));      // спор MAC и самая свежая модель - по всем строкам прохода до вывода (Джон 200 C39)
            foreach (var x in rows)
            {
                HostResult r = x.r; Device d = x.d;
                Out(string.Join(" | ", d.IpText, d.Mac, d.HostName, Kind.Guess(d), Kind.VendorOf(d.Mac), (d.Says ?? "").Replace("|", "/"), r.Ping + " ms", d.Remote || !a.Contains(r.Ip) ? "" : r.Ip == a.Ip ? mine > 0 ? Advice.Rate(mine) : "" : SpeedWhy.PingCell(Pace.Limited(Pace.Measure(r.Ip, () => false), mine)), string.Join(",", d.Ports)));
            }
            Out("devices " + l.Count + ", seconds " + (int)w.Elapsed.TotalSeconds); return 0;
        }
    }
}
