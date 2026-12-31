// Launcher texts: one file per language in the "languages" folder (key = text).
// If a text is missing it is shown in English; the English file is also inside the .exe in case it is deleted.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace SfvExtraSettingsMod
{
    sealed class Language
    {
        public readonly string Code, Name, Family;   // Family: font for the languages that Segoe UI does not cover
        Language(string code, string name, string family) { Code = code; Name = name; Family = family; }

        public static readonly Language[] All =
        {
            new Language("es", "Español", null), new Language("en", "English", null), new Language("fr", "Français", null),
            new Language("de", "Deutsch", null), new Language("it", "Italiano", null), new Language("pt-BR", "Português (Brasil)", null),
            new Language("ru", "Русский", null), new Language("pl", "Polski", null), new Language("ja", "日本語", "Yu Gothic UI"),
            new Language("ko", "한국어", "Malgun Gothic"), new Language("zh-CN", "简体中文", "Microsoft YaHei UI"),
        };
        public static Language Current = All[1];
        static string folder;
        static Dictionary<string, string> texts = new Dictionary<string, string>(), english = new Dictionary<string, string>();

        // Windows language, or English if it is not in the list (Traditional Chinese is not).
        public static Language FromWindows(CultureInfo c)
        {
            if (c.TwoLetterISOLanguageName == "zh")
                return Find(Regex.IsMatch(c.Name, "Hant|TW|HK|MO") ? "en" : "zh-CN");
            return All.FirstOrDefault(l => l.Code.Split('-')[0] == c.TwoLetterISOLanguageName) ?? Find("en");
        }

        public static Language Find(string code) { return All.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase)); }

        public static void Use(Language l, string root)
        {
            folder = Path.Combine(root, "languages");
            Current = l;
            english = new Dictionary<string, string>();
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("en.txt"))
                    if (s != null) using (var r = new StreamReader(s, Encoding.UTF8)) Read(r.ReadToEnd(), english);
            }
            catch { }
            ReadFile("en", english);
            texts = new Dictionary<string, string>();
            ReadFile(l.Code, texts);
        }

        static void ReadFile(string code, Dictionary<string, string> into)
        {
            try { Read(File.ReadAllText(Path.Combine(folder, code + ".txt"), Encoding.UTF8), into); } catch { }
        }

        static void Read(string all, Dictionary<string, string> into)
        {
            foreach (string l in all.Split('\n'))
            {
                int i = l.IndexOf('=');
                if (i < 1 || l.TrimStart().StartsWith("#")) continue;
                string v = l.Substring(i + 1).Trim();
                if (v.Length > 0) into[l.Substring(0, i).Trim()] = v;
            }
        }

        // Returns null if the key exists neither in the chosen language nor in English.
        static string Look(string key) { string v; return texts.TryGetValue(key, out v) || english.TryGetValue(key, out v) ? v : null; }

        public static string T(string key, params object[] a)
        {
            string v = Look(key) ?? key;
            for (int i = 0; i < a.Length; i++) v = v.Replace("{" + i + "}", Convert.ToString(a[i]));
            return v;
        }

        // moves.html: changes the text of every element marked with data-t.
        public static string Page(string html)
        {
            html = Regex.Replace(html, "(<(\\w+)[^>]*\\sdata-t=\"([^\"]+)\"[^>]*>)(.*?)(</\\2>)",
                m => m.Groups[1].Value + (Look(m.Groups[3].Value) ?? m.Groups[4].Value) + m.Groups[5].Value, RegexOptions.Singleline);
            html = Regex.Replace(html, "<html lang=\"[^\"]*\"", "<html lang=\"" + Current.Code + "\"");
            Func<string, string> attr = k => T(k).Replace("&", "&amp;").Replace("\"", "&quot;");
            return Regex.Replace(html, "<input id=\"q\"[^>]*>", m => "<input id=\"q\" placeholder=\"" + attr("m.search") + "\" aria-label=\"" + attr("m.search") + "\">");
        }

        // ---------- Fonts ----------
        public enum Weight { Normal, Semi, Bold, Black }

        public static Font MakeFont(float size, Weight w) { return MakeFont(size, w, Current); }
        public static Font MakeFont(float size, Weight w, Language l)
        {
            if (l.Family != null)
                return new Font(l.Family, size, w == Weight.Normal ? FontStyle.Regular : w == Weight.Black ? FontStyle.Bold | FontStyle.Italic : FontStyle.Bold);
            return w == Weight.Black ? new Font("Segoe UI Black", size, FontStyle.Italic)
                : w == Weight.Semi ? new Font("Segoe UI Semibold", size)
                : new Font("Segoe UI", size, w == Weight.Bold ? FontStyle.Bold : FontStyle.Regular);
        }

        // The largest font, up to "size", with which the text fits in "width".
        public static Font FitFont(Graphics g, string text, float size, Weight w, float width)
        {
            for (float s = size; ; s -= 0.25f)
            {
                var f = MakeFont(s, w);
                if (s <= size * 0.6f || g.MeasureString(text, f).Width <= width) return f;
                f.Dispose();
            }
        }
    }
}
