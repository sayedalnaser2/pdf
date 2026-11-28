using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Pagewright.Infrastructure;

namespace Pagewright.Fonts
{
    internal static class Utf
    {
        /// <summary>Unicode code points of a string (surrogate pairs are combined; lone surrogates become U+FFFD).</summary>
        public static IEnumerable<int> CodePoints(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { yield return char.ConvertToUtf32(c, s[i + 1]); i++; }
                else if (char.IsSurrogate(c)) yield return 0xFFFD;
                else yield return c;
            }
        }
    }

    /// <summary>A font as used inside one document: measures text and writes its own PDF objects.</summary>
    internal abstract class PdfFont
    {
        public string ResourceName = "";
        /// <summary>Ascent / descent as a fraction of the font size (descent is negative).</summary>
        public abstract float Ascent { get; }
        public abstract float Descent { get; }
        /// <summary>Width of the text in points, including kerning and letter spacing.</summary>
        public abstract float Width(string text, float size, float letterSpacing);
        /// <summary>The PDF operator and operand that shows the text (Tj / TJ). Records the glyphs used.</summary>
        public abstract string Show(string text);
        public abstract void Write(PdfFile file, PdfRef self);
        public virtual int MissingGlyphs => 0;
    }

    // ------------------------------------------------------------------------------------------------ standard 14 (text faces)
    internal sealed class StandardFont : PdfFont
    {
        readonly int _index; readonly short[] _widths; readonly Dictionary<int, short> _kern;
        static readonly Dictionary<string, Dictionary<int, short>> KernCache = new Dictionary<string, Dictionary<int, short>>();

        public StandardFont(string postScriptName)
        {
            _index = Array.FindIndex(StandardFontData.Fonts, f => f.Name == postScriptName);
            if (_index < 0) throw new ArgumentException("Unknown standard font " + postScriptName);
            var f = StandardFontData.Fonts[_index]; _widths = f.Widths; _kern = LoadKern(f.Kern);
        }
        public string PostScriptName => StandardFontData.Fonts[_index].Name;
        public override float Ascent => StandardFontData.Fonts[_index].Asc / 1000f;
        public override float Descent => StandardFontData.Fonts[_index].Desc / 1000f;

        static Dictionary<int, short> LoadKern(string b64)
        {
            lock (KernCache)
            {
                if (KernCache.TryGetValue(b64, out var d)) return d;
                d = new Dictionary<int, short>(); var b = Convert.FromBase64String(b64);
                for (int i = 0; i + 3 < b.Length; i += 4) d[(b[i] << 8) | b[i + 1]] = (short)((b[i + 2] << 8) | b[i + 3]);
                return KernCache[b64] = d;
            }
        }

        static readonly Dictionary<int, int> Special = new Dictionary<int, int>
        {
            {0x20AC,0x80},{0x201A,0x82},{0x0192,0x83},{0x201E,0x84},{0x2026,0x85},{0x2020,0x86},{0x2021,0x87},{0x02C6,0x88},{0x2030,0x89},{0x0160,0x8A},
            {0x2039,0x8B},{0x0152,0x8C},{0x017D,0x8E},{0x2018,0x91},{0x2019,0x92},{0x201C,0x93},{0x201D,0x94},{0x2022,0x95},{0x2013,0x96},{0x2014,0x97},
            {0x02DC,0x98},{0x2122,0x99},{0x0161,0x9A},{0x203A,0x9B},{0x0153,0x9C},{0x017E,0x9E},{0x0178,0x9F},{0x2212,0x2D},{0x00A0,0x20},{0x2009,0x20},{0x200B,0x20}
        };

        /// <summary>Unicode to WinAnsi code (unsupported characters become '?').</summary>
        public static int ToWinAnsi(int cp)
        {
            if (cp >= 32 && cp < 127) return cp;
            if (cp >= 160 && cp <= 255) return cp;
            if (Special.TryGetValue(cp, out var c)) return c;
            if (cp == 9) return 32;
            return '?';
        }
        public static bool CanEncode(int cp) => (cp >= 32 && cp < 127) || (cp >= 160 && cp <= 255) || Special.ContainsKey(cp) || cp == 9;

        int W(int code) => code >= 32 ? _widths[code - 32] : 0;
        static List<int> Codes(string text)
        {
            var l = new List<int>(text.Length);
            foreach (var cp in Utf.CodePoints(text)) l.Add(ToWinAnsi(cp));
            return l;
        }
        public override float Width(string text, float size, float letterSpacing)
        {
            var codes = Codes(text); float w = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                w += W(codes[i]);
                if (i + 1 < codes.Count && _kern.TryGetValue((codes[i] << 8) | codes[i + 1], out var k)) w += k;
            }
            return w * size / 1000f + letterSpacing * codes.Count;
        }
        public override string Show(string text)
        {
            var codes = Codes(text); var sb = new StringBuilder("["); var run = new StringBuilder();
            void Flush() { if (run.Length > 0) { sb.Append('(').Append(run).Append(')'); run.Clear(); } }
            for (int i = 0; i < codes.Count; i++)
            {
                int c = codes[i];
                if (c == '(' || c == ')' || c == '\\') run.Append('\\').Append((char)c);
                else if (c < 32 || c > 126) run.Append('\\').Append(Convert.ToString(c, 8).PadLeft(3, '0'));
                else run.Append((char)c);
                if (i + 1 < codes.Count && _kern.TryGetValue((c << 8) | codes[i + 1], out var k) && k != 0) { Flush(); sb.Append(Num.F(-k)); }
            }
            Flush(); return sb.Append("] TJ").ToString();
        }
        public override void Write(PdfFile file, PdfRef self)
        {
            file.Set(self, new PdfDict().Name("Type", "Font").Name("Subtype", "Type1").Name("BaseFont", PostScriptName).Name("Encoding", "WinAnsiEncoding"));
        }
    }

    // ------------------------------------------------------------------------------------------------ embedded TrueType
    internal sealed class TrueTypeResource : PdfFont
    {
        readonly TrueTypeFont _f;
        readonly Dictionary<int, int> _gidToCp = new Dictionary<int, int>();
        int _missing;
        public TrueTypeResource(TrueTypeFont f) { _f = f; }
        public override float Ascent => _f.Ascent / (float)_f.UnitsPerEm;
        public override float Descent => _f.Descent / (float)_f.UnitsPerEm;
        public override int MissingGlyphs => _missing;

        static IEnumerable<int> CodePoints(string text) => Utf.CodePoints(text);
        public override float Width(string text, float size, float letterSpacing)
        {
            float w = 0; int prev = -1, n = 0;
            foreach (var cp in CodePoints(text))
            {
                int g = _f.GetGlyph(cp); w += _f.Advance(g); if (prev >= 0) w += _f.Kerning(prev, g); prev = g; n++;
            }
            return w * size / _f.UnitsPerEm + letterSpacing * n;
        }
        public override string Show(string text)
        {
            var sb = new StringBuilder("["); var run = new StringBuilder(); int prev = -1;
            void Flush() { if (run.Length > 0) { sb.Append('<').Append(run).Append('>'); run.Clear(); } }
            foreach (var cp in CodePoints(text))
            {
                int g = _f.GetGlyph(cp); if (g == 0 && cp > 32) _missing++;
                if (!_gidToCp.ContainsKey(g)) _gidToCp[g] = cp;
                if (prev >= 0) { int k = _f.Kerning(prev, g); if (k != 0) { Flush(); sb.Append(Num.F(-k * 1000.0 / _f.UnitsPerEm)); } }
                run.Append(g.ToString("X4")); prev = g;
            }
            Flush(); return sb.Append("] TJ").ToString();
        }

        static string Utf16Hex(int cp)
        {
            if (cp < 0x10000) return cp.ToString("X4");
            cp -= 0x10000; return (0xD800 + (cp >> 10)).ToString("X4") + (0xDC00 + (cp & 0x3FF)).ToString("X4");
        }

        public override void Write(PdfFile file, PdfRef self)
        {
            var gids = _gidToCp.Keys.OrderBy(g => g).ToList();
            var subset = _f.CreateSubset(gids);
            int tagHash = 17; foreach (var g in gids) tagHash = tagHash * 31 + g;
            var tag = new StringBuilder(); var h = (uint)tagHash; for (int i = 0; i < 6; i++) { tag.Append((char)('A' + h % 26)); h = h / 26 + 7919; }
            string baseName = tag + "+" + (_f.PostScriptName.Length > 0 ? new string(_f.PostScriptName.Where(c => c > 32 && c < 127 && c != '/' && c != '[' && c != ']' && c != '(' && c != ')').ToArray()) : "Font");
            double sc = 1000.0 / _f.UnitsPerEm;

            var ff = new PdfStream(subset); ff.Dict.Int("Length1", subset.Length);
            var ffRef = file.Add(ff);
            int flags = 32 | (_f.IsFixedPitch ? 1 : 0) | (_f.IsItalic ? 64 : 0) | (_f.WeightClass >= 700 ? 262144 : 0);
            var fd = new PdfDict().Name("Type", "FontDescriptor").Name("FontName", baseName).Int("Flags", flags)
                .Set("FontBBox", PdfArr.Of(_f.XMin * sc, _f.YMin * sc, _f.XMax * sc, _f.YMax * sc)).Num("ItalicAngle", _f.ItalicAngle)
                .Num("Ascent", _f.Ascent * sc).Num("Descent", _f.Descent * sc).Num("CapHeight", _f.CapHeight * sc).Int("StemV", _f.StemV).Set("FontFile2", ffRef);
            var fdRef = file.Add(fd);

            var w = new PdfArr(); int i2 = 0;
            while (i2 < gids.Count)
            {
                int j = i2; var run = new PdfArr();
                run.Add(new PdfNum(Math.Round(_f.Advance(gids[i2]) * sc)));
                while (j + 1 < gids.Count && gids[j + 1] == gids[j] + 1) { j++; run.Add(new PdfNum(Math.Round(_f.Advance(gids[j]) * sc))); }
                w.Add(new PdfInt(gids[i2])); w.Add(run); i2 = j + 1;
            }
            var cid = new PdfDict().Name("Type", "Font").Name("Subtype", "CIDFontType2").Name("BaseFont", baseName)
                .Set("CIDSystemInfo", new PdfDict().Set("Registry", new PdfString(Encoding.ASCII.GetBytes("Adobe"))).Set("Ordering", new PdfString(Encoding.ASCII.GetBytes("Identity"))).Int("Supplement", 0))
                .Set("FontDescriptor", fdRef).Int("DW", 1000).Set("W", w).Name("CIDToGIDMap", "Identity");
            var cidRef = file.Add(cid);

            var cm = new StringBuilder();
            cm.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            for (int s = 0; s < gids.Count; s += 100)
            {
                var part = gids.Skip(s).Take(100).ToList();
                cm.Append(part.Count).Append(" beginbfchar\n");
                foreach (var g in part) cm.Append('<').Append(g.ToString("X4")).Append("> <").Append(Utf16Hex(_gidToCp[g])).Append(">\n");
                cm.Append("endbfchar\n");
            }
            cm.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend");
            var tu = file.Add(new PdfStream(Encoding.ASCII.GetBytes(cm.ToString())));

            file.Set(self, new PdfDict().Name("Type", "Font").Name("Subtype", "Type0").Name("BaseFont", baseName).Name("Encoding", "Identity-H")
                .Set("DescendantFonts", new PdfArr(cidRef)).Set("ToUnicode", tu));
        }
    }

    /// <summary>Per-document cache of fonts, so each font is embedded once.</summary>
    internal sealed class FontCatalog
    {
        readonly Dictionary<string, PdfFont> _fonts = new Dictionary<string, PdfFont>();
        public IEnumerable<PdfFont> All => _fonts.Values;

        public PdfFont Get(string family, bool bold, bool italic)
        {
            var reg = FontManager.FindRegistered(family, bold, italic);
            string key; if (reg != null) key = "ttf:" + family.ToLowerInvariant() + ":" + reg.GetHashCode(); else if (FontManager.StandardAliases.ContainsKey(family)) key = "std:" + FontManager.StandardName(family, bold, italic); else
                    throw new ArgumentException("Font family '" + family + "' is not available. Use Helvetica, Times or Courier, or register it first with FontManager.RegisterFont(...)." + (FontManager.RegisteredFamilies().Count > 0 ? " Registered: " + string.Join(", ", FontManager.RegisteredFamilies()) : ""));
            if (!_fonts.TryGetValue(key, out var f))
            {
                f = reg != null ? (PdfFont)new TrueTypeResource(reg) : new StandardFont(FontManager.StandardName(family, bold, italic));
                f.ResourceName = "F" + (_fonts.Count + 1); _fonts[key] = f;
            }
            return f;
        }
    }
}
