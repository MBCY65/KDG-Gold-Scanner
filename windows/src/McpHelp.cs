// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно после включения "Доступ для ИИ": что включилось и как подключить Claude. Чужие файлы программа не трогает: человек копирует готовый текст
using System;
using System.Drawing;
using System.Windows.Forms;

namespace KdgNetScanner
{
    public class McpHelp : Form
    {
        internal const string Name1 = "kdg-gold-scanner";
        /// <summary>Содержимое claude_desktop_config.json для программы, лежащей по этому пути.</summary>
        internal static string Config(string exe)
        {
            return "{\r\n  \"mcpServers\": {\r\n    \"" + Name1 + "\": { \"command\": \"" + exe.Replace("\\", "\\\\") + "\", \"args\": [\"/mcp\"] }\r\n  }\r\n}";
        }
        /// <summary>Команда для Claude Code: одинаково работает в PowerShell и в командной строке. Путь с $ или ` PowerShell в двойных кавычках изменил бы, для него кавычки одинарные.</summary>
        internal static string Command(string exe) { return "claude mcp add --transport stdio --scope user " + Name1 + " -- " + (exe.IndexOfAny(new[] { '$', '`' }) < 0 ? "\"" + exe + "\"" : "'" + exe.Replace("'", "''") + "'") + " /mcp"; }

        const string AppSteps = "1. В Claude откройте Settings, затем Desktop app и Extensions (в других версиях - Developer) и нажмите Edit config: откроется папка с файлом claude_desktop_config.json. После этого полностью закройте Claude, в том числе значок у часов.\n2. Откройте файл Блокнотом. Файл пуст - вставьте весь текст из рамки. В нём уже есть записи - добавьте к ним раздел mcpServers, а если и он есть, только строку kdg-gold-scanner. Между соседними записями нужна запятая.\n3. Сохраните файл и снова запустите Claude.";
        const string CodeSteps = "Скопируйте команду, вставьте её в PowerShell или в командную строку и нажмите Enter. Потом откройте Claude Code заново.";

        readonly RadioButton app = new RadioButton { Name = "app", Text = "Приложение Claude", AutoSize = true, Checked = true }, code = new RadioButton { Name = "code", Text = "Claude Code", AutoSize = true };
        readonly Label steps = new Label { Name = "steps", UseMnemonic = false };
        readonly TextBox text = new TextBox { Name = "text", Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Текст для копирования", RightToLeft = RightToLeft.No };
        readonly Button copy = new Button { Name = "copy", Text = "Скопировать", AutoSize = true };
        /// <summary>Человек передумал и нажал "Выключить доступ".</summary>
        public bool Off;

        public McpHelp(string exe, Font font, float k)
        {
            Func<int, int> z = v => (int)(v * k);
            Font = font; Text = "Доступ для ИИ включён"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false; ClientSize = new Size(z(620), z(478));
            Action<string, string, int, int> put = (n, t, y, h) => Controls.Add(new Label { Name = n, Text = t, Left = z(14), Top = z(y), Width = z(592), Height = z(h), UseMnemonic = false });
            put("what", "Программа с ИИ на этом компьютере, например Claude, теперь может прочитать из сканера список устройств, порты и предупреждения. Изменить она ничего не может. В самом сканере ничего не поменяется.", 14, 52);
            put("cloud", "Клиент ИИ может отправить сведения о сети, названия, места и ответственных в облако.", 68, 36);
            Controls.Add(new Label { Name = "once", Text = "Осталось один раз подключить Claude:", Left = z(14), Top = z(110), AutoSize = true, Font = new Font(font, FontStyle.Bold), UseMnemonic = false });
            app.Location = new Point(z(14), z(134)); code.Location = new Point(z(240), z(134)); Controls.Add(app); Controls.Add(code);
            steps.SetBounds(z(14), z(162), z(592), z(112)); Controls.Add(steps);
            text.SetBounds(z(14), z(278), z(592), z(96)); Controls.Add(text);
            copy.Location = new Point(z(14), z(380)); Controls.Add(copy);
            put("try", "Проверка: сканер открыт, список устройств собран. Спросите Claude: \"Какие устройства у меня в сети?\"", 414, 34);
            var off = new Button { Name = "off", Text = "Выключить доступ", AutoSize = true, Left = z(14), Top = z(446) };
            var ok = new Button { Name = "ok", Text = "Закрыть", Left = z(506), Top = z(446), Width = z(100), Height = z(27), DialogResult = DialogResult.OK };
            off.Click += delegate { Off = true; DialogResult = DialogResult.OK; };
            Controls.Add(off); Controls.Add(ok); AcceptButton = CancelButton = ok;
            Action show = delegate { steps.Text = Lang.T(app.Checked ? AppSteps : CodeSteps); text.Text = app.Checked ? Config(exe) : Command(exe); copy.Text = Lang.T("Скопировать"); };
            app.CheckedChanged += delegate { show(); };
            copy.Click += delegate
            {
                try { Clipboard.SetDataObject(text.Text, true, 5, 100); copy.Text = Lang.T("Скопировано"); }
                catch (System.Runtime.InteropServices.ExternalException) { text.Focus(); text.SelectAll(); }      // буфер занят другой программой: текст выделен, Ctrl+C
            };
            Theme.Apply(this); show();
            Shown += delegate { copy.Focus(); };
        }
    }
}
