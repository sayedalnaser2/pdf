using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Pagewright.Fonts;

namespace Pagewright
{
    /// <summary>Registers TrueType fonts so documents can use them. Helvetica, Times and Courier are built in and need no files.</summary>
    public static class FontManager
    {
        internal sealed class Face
        {
            public TrueTypeFont Font = null!; public bool Bold, Italic;
        }
        static readonly object Lock = new object();
        static readonly Dictionary<string, List<Face>> Families = new Dictionary<string, List<Face>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Registers a font file. The family name is read from the file.</summary>
        public static void RegisterFont(byte[] fontData) => RegisterFontCore(null, fontData);
        public static void RegisterFont(Stream stream) => RegisterFontCore(null, ReadAll(stream));
        /// <summary>Registers a font under a name of your choice (useful for several files of one family).</summary>
        public static void RegisterFontWithCustomName(string family, byte[] fontData) => RegisterFontCore(family, fontData);
        public static void RegisterFontWithCustomName(string family, Stream stream) => RegisterFontCore(family, ReadAll(stream));
        public static void RegisterFontFromFile(string path, string? family = null) => RegisterFontCore(family, File.ReadAllBytes(path));

        static byte[] ReadAll(Stream s) { using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); } }

        static void RegisterFontCore(string? family, byte[] data)
        {
            var ttf = new TrueTypeFont(data);
            var name = string.IsNullOrWhiteSpace(family) ? ttf.Family : family!;
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("The font has no family name; use RegisterFontWithCustomName.");
            var sub = ttf.Subfamily.ToLowerInvariant();
            var face = new Face { Font = ttf, Bold = ttf.IsBold || sub.Contains("bold"), Italic = ttf.IsItalic || sub.Contains("italic") || sub.Contains("oblique") };
            lock (Lock)
            {
                if (!Families.TryGetValue(name, out var list)) Families[name] = list = new List<Face>();
                list.RemoveAll(f => f.Bold == face.Bold && f.Italic == face.Italic); list.Add(face);
            }
        }

        public static bool IsRegistered(string family) { lock (Lock) return Families.ContainsKey(family); }
        public static IReadOnlyList<string> RegisteredFamilies() { lock (Lock) return Families.Keys.OrderBy(k => k).ToList(); }

        /// <summary>Looks for the family in the operating system's font folders (Windows, macOS, Linux) and registers all its styles.</summary>
        public static bool TryRegisterSystemFont(string family)
        {
            if (IsRegistered(family)) return true;
            var dirs = new List<string>();
            var win = Environment.GetEnvironmentVariable("WINDIR"); if (!string.IsNullOrEmpty(win)) dirs.Add(Path.Combine(win, "Fonts"));
            dirs.AddRange(new[] { "/Library/Fonts", "/System/Library/Fonts", "/usr/share/fonts", "/usr/local/share/fonts" });
            var home = Environment.GetEnvironmentVariable("HOME"); if (!string.IsNullOrEmpty(home)) { dirs.Add(Path.Combine(home, ".fonts")); dirs.Add(Path.Combine(home, ".local/share/fonts")); dirs.Add(Path.Combine(home, "Library/Fonts")); }
            bool found = false;
            foreach (var dir in dirs.Where(Directory.Exists))
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(dir, "*.ttf", SearchOption.AllDirectories).ToList(); } catch { continue; }
                foreach (var file in files)
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(file); var t = new TrueTypeFont(bytes);
                        if (string.Equals(t.Family, family, StringComparison.OrdinalIgnoreCase)) { RegisterFontCore(family, bytes); found = true; }
                    }
                    catch { /* not a usable font */ }
                }
                if (found) break;
            }
            return found;
        }

        internal static void Clear() { lock (Lock) Families.Clear(); }

        internal static readonly Dictionary<string, string> StandardAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"Helvetica","Helvetica"},{"Arial","Helvetica"},{"sans-serif","Helvetica"},{"sans","Helvetica"},
            {"Times","Times"},{"Times New Roman","Times"},{"Times-Roman","Times"},{"serif","Times"},
            {"Courier","Courier"},{"Courier New","Courier"},{"monospace","Courier"},{"mono","Courier"}
        };

        internal static string StandardName(string family, bool bold, bool italic)
        {
            switch (StandardAliases[family])
            {
                case "Times": return bold ? (italic ? "Times-BoldItalic" : "Times-Bold") : (italic ? "Times-Italic" : "Times-Roman");
                case "Courier": return bold ? (italic ? "Courier-BoldOblique" : "Courier-Bold") : (italic ? "Courier-Oblique" : "Courier");
                default: return bold ? (italic ? "Helvetica-BoldOblique" : "Helvetica-Bold") : (italic ? "Helvetica-Oblique" : "Helvetica");
            }
        }

        /// <summary>Finds the font file for a style, or null when the family is one of the built-in ones.</summary>
        internal static TrueTypeFont? FindRegistered(string family, bool bold, bool italic)
        {
            lock (Lock)
            {
                if (!Families.TryGetValue(family, out var faces)) return null;
                return faces.OrderBy(f => (f.Bold == bold ? 0 : 2) + (f.Italic == italic ? 0 : 1)).First().Font;
            }
        }
    }
}
