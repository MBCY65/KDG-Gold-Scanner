// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KdgNetScanner
{
    internal sealed class McpSnapshot
    {
        public readonly DateTime At = DateTime.UtcNow;
        public Adapter Network;
        public bool Running, Range;
        public string Result, BaselineError;
        public DateTime Finished;
        public Shot Last, BaselineShot;
        public List<Device> Rows;
        public List<Switch> Switches;

        // Сканер заменяет списки портов и служб, MacView и ServiceCheck целиком.
        // Остальные изменяемые коллекции строки (папки, история и т.д.) не читаем.
        public void Capture(List<Device> devices, List<Switch> recent)
        {
            Rows = devices.ConvertAll(d => d.McpCopy());
            if (recent != null)
                Switches = recent.ConvertAll(s => new Switch { Ip = s.Ip, Mac = s.Mac, When = s.When, DefaultSnmpPort = s.DefaultSnmpPort });
        }
    }

    public partial class MainForm
    {
        McpPipe mcp;
        ToolStripMenuItem mcpItem, mcpHow;
        DateTime mcpFinished;
        bool mcpStopped, mcpRange;
        Shot mcpLast;
        Task<Shot> mcpBaseline;

        void AddMcp(ToolStripMenuItem scan)
        {
            mcpItem = Item(Lang.T("Доступ для ИИ на этом компьютере (только чтение)"), delegate
            {
                if (mcp != null) { StopMcp(); set.McpRead = false; }
                else EnableMcp();
                SaveSettings();
                if (mcp != null) HelpMcp();      // включил человек, а не запуск программы: сам пункт ничего не показывает (Тим 29.12)
            });
            mcpHow = Item(Lang.T("Как подключить Claude..."), delegate { HelpMcp(); }); mcpHow.Enabled = false;
            mcpItem.ToolTipText = Lang.T("Клиент ИИ может отправить сведения о сети, названия, места и ответственных в облако.");
            scan.DropDownItems.Add(mcpItem); scan.DropDownItems.Add(mcpHow);
        }

        void HelpMcp()
        {
            using (var f = new McpHelp(Setup.Me, Font, k)) { f.ShowDialog(this); if (f.Off && mcp != null) { StopMcp(); set.McpRead = false; SaveSettings(); } }
        }

        void StartMcp()
        {
            shotPane.BaselineChanged += McpReadBaseline;
            if (set.McpRead) EnableMcp();
        }

        void EnableMcp()
        {
            try
            {
                mcp = new McpPipe(McpPipe.Name(Place.Dir), McpCapture);
                set.McpRead = mcpItem.Checked = mcpHow.Enabled = true;
                Text = App.Title + " - " + Lang.T("Доступ для ИИ включён (только чтение)");
                McpReadBaseline();
            }
            catch (Exception)
            {
                StopMcp(); set.McpRead = false;
                Warn(Lang.T("Доступ для ИИ выключен. Не удалось открыть локальный канал. Проверьте, не занято ли имя другой программой."));
            }
        }

        void StopMcp()
        {
            if (mcp != null) mcp.Dispose();
            mcp = null; mcpBaseline = null;
            mcpItem.Checked = mcpHow.Enabled = false;
            Text = App.Title;
        }

        void ResetMcpScan()
        {
            mcpLast = null; mcpBaseline = null; mcpFinished = DateTime.MinValue;
        }

        void McpFinished(bool stopped)
        {
            mcpFinished = DateTime.UtcNow; mcpStopped = stopped; mcpRange = rangeScan;
        }

        void McpCompleted(Shot shot)
        {
            mcpLast = shot;      // null - последний скан для сравнения не годится
            McpReadBaseline();
        }

        // Загрузка по событиям окна, никогда по запросу инструмента.
        void McpReadBaseline()
        {
            var net = cbNet.SelectedItem as Adapter;
            mcpBaseline = mcp == null || mcpLast == null || net == null ? null : Task.Run(() => Baseline.Load(net));
        }

        McpSnapshot McpCapture(string tool, CancellationToken token)
        {
            var ready = new TaskCompletionSource<McpSnapshot>();
            Task<Shot> baseline = null;
            BeginInvoke(new Action(delegate
            {
                if (token.IsCancellationRequested) return;
                try
                {
                    var s = new McpSnapshot { Network = cbNet.SelectedItem as Adapter, Running = scanner != null,
                        Finished = mcpFinished, Range = mcpRange, Result = mcpStopped ? "stopped" : "completed", Last = mcpLast };
                    if (tool == "baseline_diff") baseline = mcpBaseline;
                    else if (tool != "scanner_status") s.Capture(devices, tool == "security_findings" ? Recent() : null);
                    ready.SetResult(s);
                }
                catch (Exception ex) { ready.SetException(ex); }
            }));
            ready.Task.Wait(token);
            McpSnapshot result = ready.Task.Result;
            if (baseline != null)
            {
                try { baseline.Wait(token); result.BaselineShot = baseline.Result; }
                catch (AggregateException) { result.BaselineError = Baseline.Broken; }
            }
            return result;
        }
    }
}
