// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Язык окон. Программа написана по-русски; перевод (общий Lang.cs и те же словари, что в версии для Windows) подставляется там, где текст попадает на экран.
// В Avalonia любая надпись - это TextBlock: кнопки, меню, списки и подсказки создают его внутри себя. Поэтому хватает одного места.
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;

namespace KdgNetScanner
{
    static class Words
    {
        public const string Raw = "raw";      // чужое имя, например сети Wi-Fi: не переводится
        public static void Start(Application app)
        {
            if (Lang.Code == "ru") return;
            TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((t, e) => { string s = e.NewValue as string; if (Russian(s) && !t.Classes.Contains(Raw)) t.SetCurrentValue(TextBlock.TextProperty, Lang.T(s)); });
            Run.TextProperty.Changed.AddClassHandler<Run>((t, e) => { string s = e.NewValue as string; if (Russian(s)) t.SetCurrentValue(Run.TextProperty, Lang.T(s)); });
            Window.TitleProperty.Changed.AddClassHandler<Window>((t, e) => { string s = e.NewValue as string; if (Russian(s)) t.SetCurrentValue(Window.TitleProperty, Lang.T(s)); });
            // Иврит: окна справа налево целиком; таблицы, карта и адреса остаются слева направо (Left)
            if (Lang.Rtl) app.Styles.Add(new Style(x => x.Is<Window>()) { Setters = { new Setter(Visual.FlowDirectionProperty, FlowDirection.RightToLeft) } });
        }
        static bool Russian(string s) { if (s != null) foreach (char c in s) if (c >= '\u0400' && c <= '\u04FF') return true; return false; }
        /// <summary>Строка на иврите, которую рисуем сами: порядок знаков справа налево, место на экране считается как обычно.</summary>
        public static string Turned(string s) { return Lang.Right(s) ? string.Join("\n", s.Split('\n').Select(x => "\u202B" + x + "\u202C")) : s; }
        /// <summary>Длинный текст: каждая строка отдельно.</summary>
        public static string Each(string s) { return string.Join("\n", s.Split('\n').Select(x => Lang.T(x))); }
        public static T Left<T>(this T v) where T : Visual { v.FlowDirection = FlowDirection.LeftToRight; return v; }
    }
}
