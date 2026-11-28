using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Pagewright.Fonts
{
    /// <summary>A TrueType (.ttf / .ttc) font file, parsed from scratch: metrics, character map, kerning and glyph subsetting.</summary>
    internal sealed class TrueTypeFont
    {
        readonly byte[] _d;
        readonly Dictionary<string, (int Offset, int Length)> _tables = new Dictionary<string, (int, int)>();
        readonly Dictionary<int, int> _cmap = new Dictionary<int, int>();
        int[] _advance = new int[0];
        int _locaOffset, _glyfOffset, _glyfLength;
        Dictionary<int, short>? _kern;

        public int UnitsPerEm, NumGlyphs, IndexToLocFormat, Ascent, Descent, LineGap, CapHeight, XHeight, StemV = 80;
        public int XMin, YMin, XMax, YMax;
        public float ItalicAngle; public bool IsFixedPitch, IsBold, IsItalic; public int WeightClass = 400;
        public string Family = "", Subfamily = "", PostScriptName = "", FullName = "";
        public int FsType;
        public byte[] Data => _d;

        public TrueTypeFont(byte[] data, int fontIndex = 0)
        {
            _d = data ?? throw new ArgumentNullException(nameof(data));
            if (_d.Length < 12) throw new InvalidDataException("Not a font file.");
            int baseOffset = 0;
            string tag0 = Tag(0);
            if (tag0 == "ttcf") { int n = (int)U32(8); if (fontIndex < 0 || fontIndex >= n) throw new ArgumentOutOfRangeException(nameof(fontIndex)); baseOffset = (int)U32(12 + 4 * fontIndex); tag0 = Tag(baseOffset); }
            if (tag0 == "OTTO") throw new NotSupportedException("OpenType fonts with CFF outlines (.otf) are not supported yet. Use a TrueType (.ttf) font.");
            if (tag0 != "\0\u0001\0\0" && tag0 != "true") throw new InvalidDataException("Unsupported font format (expected TrueType).");
            int numTables = U16(baseOffset + 4);
            for (int i = 0; i < numTables; i++)
            {
                int r = baseOffset + 12 + i * 16;
                _tables[Tag(r)] = ((int)U32(r + 8), (int)U32(r + 12));
            }
            foreach (var need in new[] { "head", "hhea", "maxp", "hmtx", "cmap", "glyf", "loca" })
                if (!_tables.ContainsKey(need)) throw new InvalidDataException("Font is missing the '" + need + "' table.");
            ParseHead(); ParseMaxpHheaHmtx(); ParseCmap(); ParseOs2(); ParsePost(); ParseName();
            _glyfOffset = _tables["glyf"].Offset; _glyfLength = _tables["glyf"].Length; _locaOffset = _tables["loca"].Offset;
            if (CapHeight == 0) CapHeight = (int)(Ascent * 0.9);
            if (XHeight == 0) XHeight = (int)(Ascent * 0.65);
        }

        // ---- reading helpers (big endian)
        int U16(int o) => (_d[o] << 8) | _d[o + 1];
        short S16(int o) => (short)U16(o);
        uint U32(int o) => ((uint)_d[o] << 24) | ((uint)_d[o + 1] << 16) | ((uint)_d[o + 2] << 8) | _d[o + 3];
        string Tag(int o) => new string(new[] { (char)_d[o], (char)_d[o + 1], (char)_d[o + 2], (char)_d[o + 3] });

        void ParseHead()
        {
            int o = _tables["head"].Offset;
            UnitsPerEm = U16(o + 18); XMin = S16(o + 36); YMin = S16(o + 38); XMax = S16(o + 40); YMax = S16(o + 42);
            int mac = U16(o + 44); IsBold = (mac & 1) != 0; IsItalic = (mac & 2) != 0; IndexToLocFormat = S16(o + 50);
            if (UnitsPerEm < 16) throw new InvalidDataException("Bad unitsPerEm.");
        }

        void ParseMaxpHheaHmtx()
        {
            NumGlyphs = U16(_tables["maxp"].Offset + 4);
            int h = _tables["hhea"].Offset; Ascent = S16(h + 4); Descent = S16(h + 6); LineGap = S16(h + 8);
            int nh = U16(h + 34), hm = _tables["hmtx"].Offset;
            _advance = new int[NumGlyphs];
            int last = 0;
            for (int g = 0; g < NumGlyphs; g++) { if (g < nh) last = U16(hm + g * 4); _advance[g] = last; }
        }

        void ParseCmap()
        {
            int c = _tables["cmap"].Offset, n = U16(c + 2); int best = -1, bestRank = -1;
            for (int i = 0; i < n; i++)
            {
                int pid = U16(c + 4 + i * 8), eid = U16(c + 6 + i * 8); int off = c + (int)U32(c + 8 + i * 8);
                int fmt = U16(off); int rank = -1;
                if (pid == 3 && eid == 10 && fmt == 12) rank = 5;
                else if (pid == 0 && fmt == 12) rank = 4;
                else if (pid == 3 && eid == 1 && fmt == 4) rank = 3;
                else if (pid == 0 && fmt == 4) rank = 2;
                else if (pid == 3 && eid == 0 && fmt == 4) rank = 1; // symbol fonts
                if (rank > bestRank) { bestRank = rank; best = off; }
            }
            if (best < 0) throw new InvalidDataException("Font has no usable Unicode character map.");
            int f = U16(best);
            if (f == 4)
            {
                int segX2 = U16(best + 6), seg = segX2 / 2, endO = best + 14, startO = endO + segX2 + 2, deltaO = startO + segX2, rangeO = deltaO + segX2;
                for (int s = 0; s < seg; s++)
                {
                    int end = U16(endO + s * 2), start = U16(startO + s * 2), delta = S16(deltaO + s * 2), ro = U16(rangeO + s * 2);
                    if (start == 0xFFFF) continue;
                    for (int ch = start; ch <= end; ch++)
                    {
                        int g;
                        if (ro == 0) g = (ch + delta) & 0xFFFF;
                        else { int gi = rangeO + s * 2 + ro + (ch - start) * 2; if (gi + 1 >= _d.Length) continue; g = U16(gi); if (g != 0) g = (g + delta) & 0xFFFF; }
                        if (g != 0 && g < NumGlyphs) _cmap[ch] = g;
                    }
                }
            }
            else
            {
                int groups = (int)U32(best + 12);
                for (int i = 0; i < groups; i++)
                {
                    int o = best + 16 + i * 12; uint sc = U32(o), ec = U32(o + 4), sg = U32(o + 8);
                    if (ec - sc > 0x10FFFF) continue;
                    for (uint ch = sc; ch <= ec; ch++) { uint g = sg + (ch - sc); if (g != 0 && g < NumGlyphs) _cmap[(int)ch] = (int)g; }
                }
            }
            // Symbol fonts keep their characters at U+F000..U+F0FF; make them reachable at U+0000..U+00FF too.
            if (bestRank == 1) foreach (var kv in _cmap.Where(k => k.Key >= 0xF000 && k.Key <= 0xF0FF).ToList()) _cmap[kv.Key - 0xF000] = kv.Value;
        }

        void ParseOs2()
        {
            if (!_tables.TryGetValue("OS/2", out var t)) { if (Descent == 0) Descent = -(int)(UnitsPerEm * .2); return; }
            int o = t.Offset, ver = U16(o); WeightClass = U16(o + 4); FsType = U16(o + 8);
            int sel = U16(o + 62); if ((sel & 1) != 0) IsItalic = true; if ((sel & 32) != 0) IsBold = true;
            if (WeightClass >= 600) IsBold = true;
            if (Ascent == 0 && Descent == 0) { Ascent = S16(o + 68); Descent = S16(o + 70); LineGap = S16(o + 72); }
            if (ver >= 2 && t.Length >= 90) { XHeight = S16(o + 86); CapHeight = S16(o + 88); }
            StemV = IsBold ? 140 : 80;
            if ((FsType & 0x0002) != 0) throw new InvalidOperationException("This font's licence does not allow embedding (OS/2 fsType = restricted).");
        }

        void ParsePost()
        {
            if (!_tables.TryGetValue("post", out var t)) return;
            int o = t.Offset; ItalicAngle = (int)U32(o + 4) / 65536f; IsFixedPitch = U32(o + 12) != 0;
        }

        void ParseName()
        {
            if (!_tables.TryGetValue("name", out var t)) return;
            int o = t.Offset, n = U16(o + 2), so = o + U16(o + 4);
            string? Get(int id)
            {
                string? best = null; int bestScore = -1;
                for (int i = 0; i < n; i++)
                {
                    int r = o + 6 + i * 12; if (U16(r + 6) != id) continue;
                    int pid = U16(r), eid = U16(r + 2), lang = U16(r + 4), len = U16(r + 8), off = so + U16(r + 10);
                    if (off + len > _d.Length) continue;
                    string s; int score;
                    if (pid == 3 || pid == 0) { s = Encoding.BigEndianUnicode.GetString(_d, off, len); score = lang == 0x409 ? 3 : 2; }
                    else if (pid == 1) { s = Encoding.ASCII.GetString(_d, off, len); score = 1; }
                    else continue;
                    if (score > bestScore) { best = s; bestScore = score; }
                }
                return best;
            }
            Family = Get(16) ?? Get(1) ?? ""; Subfamily = Get(17) ?? Get(2) ?? ""; FullName = Get(4) ?? Family; PostScriptName = Get(6) ?? Family.Replace(" ", "");
        }

        // ---- public queries
        public int GetGlyph(int codePoint) => _cmap.TryGetValue(codePoint, out var g) ? g : 0;
        public bool HasGlyph(int codePoint) => _cmap.ContainsKey(codePoint);
        public int Advance(int glyph) => glyph >= 0 && glyph < _advance.Length ? _advance[glyph] : 0;

        /// <summary>Kerning (font units) between two glyphs from the legacy 'kern' table, or 0.</summary>
        public int Kerning(int left, int right)
        {
            if (_kern == null)
            {
                _kern = new Dictionary<int, short>();
                if (_tables.TryGetValue("kern", out var t) && t.Length >= 4)
                {
                    int o = t.Offset, n = U16(o + 2), p = o + 4;
                    for (int i = 0; i < n && p + 14 <= _d.Length; i++)
                    {
                        int len = U16(p + 2), cov = U16(p + 4);
                        if ((cov >> 8) == 0 && (cov & 1) != 0) // format 0, horizontal
                        {
                            int pairs = U16(p + 6);
                            for (int k = 0; k < pairs; k++) { int q = p + 14 + k * 6; _kern[(U16(q) << 16) | U16(q + 2)] = S16(q + 4); }
                        }
                        p += len;
                    }
                }
            }
            return _kern.Count == 0 ? 0 : (_kern.TryGetValue((left << 16) | right, out var v) ? v : 0);
        }

        // ---- subsetting
        (int Start, int End) GlyphRange(int g)
        {
            int a, b;
            if (IndexToLocFormat == 0) { a = U16(_locaOffset + g * 2) * 2; b = U16(_locaOffset + g * 2 + 2) * 2; }
            else { a = (int)U32(_locaOffset + g * 4); b = (int)U32(_locaOffset + g * 4 + 4); }
            return (a, b);
        }

        void AddComposites(int g, HashSet<int> keep)
        {
            var (a, b) = GlyphRange(g); if (b - a < 10) return;
            int o = _glyfOffset + a;
            if (S16(o) >= 0) return; // simple glyph
            int p = o + 10;
            while (p + 4 <= _d.Length)
            {
                int flags = U16(p), comp = U16(p + 2); p += 4;
                if (comp < NumGlyphs && keep.Add(comp)) AddComposites(comp, keep);
                p += (flags & 1) != 0 ? 4 : 2;
                if ((flags & 0x0008) != 0) p += 2; else if ((flags & 0x0040) != 0) p += 4; else if ((flags & 0x0080) != 0) p += 8;
                if ((flags & 0x0020) == 0) break;
            }
        }

        /// <summary>Builds a smaller font that keeps the glyph numbers but only the outlines of the glyphs in <paramref name="used"/>.</summary>
        public byte[] CreateSubset(IEnumerable<int> used)
        {
            var keep = new HashSet<int>(used) { 0 };
            foreach (var g in keep.ToList()) if (g < NumGlyphs) AddComposites(g, keep);
            var glyf = new MemoryStream(); var loca = new byte[(NumGlyphs + 1) * 4];
            void PutU32(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
            for (int g = 0; g < NumGlyphs; g++)
            {
                PutU32(loca, g * 4, (uint)glyf.Length);
                if (!keep.Contains(g)) continue;
                var (a, b) = GlyphRange(g); int len = b - a;
                if (len > 0 && _glyfOffset + b <= _d.Length) { glyf.Write(_d, _glyfOffset + a, len); while (glyf.Length % 4 != 0) glyf.WriteByte(0); }
            }
            PutU32(loca, NumGlyphs * 4, (uint)glyf.Length);

            var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            byte[] Copy(string tag) { var (o, l) = _tables[tag]; var r = new byte[l]; Buffer.BlockCopy(_d, o, r, 0, l); return r; }
            var head = Copy("head"); head[8] = head[9] = head[10] = head[11] = 0; head[50] = 0; head[51] = 1; // long loca
            tables["head"] = head; tables["hhea"] = Copy("hhea"); tables["maxp"] = Copy("maxp"); tables["hmtx"] = Copy("hmtx");
            foreach (var t in new[] { "cvt ", "fpgm", "prep" }) if (_tables.ContainsKey(t)) tables[t] = Copy(t);
            tables["loca"] = loca; tables["glyf"] = glyf.ToArray();

            int n = tables.Count, dir = 12 + n * 16, pos = dir;
            var offsets = new Dictionary<string, int>();
            foreach (var kv in tables) { offsets[kv.Key] = pos; pos += (kv.Value.Length + 3) & ~3; }
            var o2 = new byte[pos];
            int pw = 1, lg = 0; while (pw * 2 <= n) { pw *= 2; lg++; }
            PutU32(o2, 0, 0x00010000); o2[4] = (byte)(n >> 8); o2[5] = (byte)n; o2[6] = (byte)((pw * 16) >> 8); o2[7] = (byte)(pw * 16); o2[8] = (byte)(lg >> 8); o2[9] = (byte)lg;
            int rs = n * 16 - pw * 16; o2[10] = (byte)(rs >> 8); o2[11] = (byte)rs;
            int i = 0;
            foreach (var kv in tables)
            {
                int r = 12 + i * 16; for (int k = 0; k < 4; k++) o2[r + k] = (byte)kv.Key[k];
                Buffer.BlockCopy(kv.Value, 0, o2, offsets[kv.Key], kv.Value.Length);
                PutU32(o2, r + 4, Checksum(o2, offsets[kv.Key], (kv.Value.Length + 3) & ~3)); PutU32(o2, r + 8, (uint)offsets[kv.Key]); PutU32(o2, r + 12, (uint)kv.Value.Length);
                i++;
            }
            PutU32(o2, offsets["head"] + 8, 0xB1B0AFBA - Checksum(o2, 0, o2.Length));
            return o2;
        }

        static uint Checksum(byte[] b, int off, int len)
        {
            uint sum = 0;
            for (int i = 0; i < len; i += 4) sum += ((uint)b[off + i] << 24) | ((uint)(i + 1 < len ? b[off + i + 1] : 0) << 16) | ((uint)(i + 2 < len ? b[off + i + 2] : 0) << 8) | (i + 3 < len ? b[off + i + 3] : (uint)0);
            return sum;
        }
    }
}
