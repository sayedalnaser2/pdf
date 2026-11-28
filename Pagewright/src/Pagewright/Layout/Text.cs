using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Pagewright.Fonts;
using Pagewright.Infrastructure;
using Pagewright.Layout;

namespace Pagewright
{
    /// <summary>Font, size, colour and decoration of text. Styles merge: a more specific style overrides only what it sets.</summary>
    public sealed class TextStyle
    {
        internal static readonly TextStyle Empty = new TextStyle();
        internal string? Family; internal float? Size; internal Color? Col; internal bool? IsBold, IsItalic, IsUnderline, IsStrike;
        internal float? LineH, Spacing; internal Color? Back; internal int? Script;

        TextStyle Copy() => (TextStyle)MemberwiseClone();
        public static TextStyle Default => Empty;
        public TextStyle FontFamily(string family) { var s = Copy(); s.Family = family; return s; }
        public TextStyle FontSize(float size, Unit unit = Unit.Point) { var s = Copy(); s.Size = size.ToPoints(unit); return s; }
        public TextStyle FontColor(Color color) { var s = Copy(); s.Col = color; return s; }
        public TextStyle Bold(bool on = true) { var s = Copy(); s.IsBold = on; return s; }
        public TextStyle Italic(bool on = true) { var s = Copy(); s.IsItalic = on; return s; }
        public TextStyle Underline(bool on = true) { var s = Copy(); s.IsUnderline = on; return s; }
        public TextStyle Strikethrough(bool on = true) { var s = Copy(); s.IsStrike = on; return s; }
        /// <summary>Line height as a multiple of the font size (default 1.2).</summary>
        public TextStyle LineHeight(float multiple) { var s = Copy(); s.LineH = multiple; return s; }
        /// <summary>Extra space after every character, as a fraction of the font size (0.05 = 5%).</summary>
        public TextStyle LetterSpacing(float fraction) { var s = Copy(); s.Spacing = fraction; return s; }
        public TextStyle BackgroundColor(Color color) { var s = Copy(); s.Back = color; return s; }
        public TextStyle Superscript() { var s = Copy(); s.Script = 1; return s; }
        public TextStyle Subscript() { var s = Copy(); s.Script = -1; return s; }
        public TextStyle NormalPosition() { var s = Copy(); s.Script = 0; return s; }

        /// <summary>Returns this style with every value that <paramref name="over"/> sets replaced.</summary>
        internal TextStyle Merge(TextStyle over)
        {
            var s = Copy();
            if (over.Family != null) s.Family = over.Family; if (over.Size != null) s.Size = over.Size; if (over.Col != null) s.Col = over.Col;
            if (over.IsBold != null) s.IsBold = over.IsBold; if (over.IsItalic != null) s.IsItalic = over.IsItalic; if (over.IsUnderline != null) s.IsUnderline = over.IsUnderline;
            if (over.IsStrike != null) s.IsStrike = over.IsStrike; if (over.LineH != null) s.LineH = over.LineH; if (over.Spacing != null) s.Spacing = over.Spacing;
            if (over.Back != null) s.Back = over.Back; if (over.Script != null) s.Script = over.Script;
            return s;
        }
        internal ResolvedStyle Resolve() => new ResolvedStyle
        {
            Family = Family ?? "Helvetica", Size = Size ?? 12f, Color = Col ?? Colors.Black, Bold = IsBold ?? false, Italic = IsItalic ?? false,
            Underline = IsUnderline ?? false, Strike = IsStrike ?? false, LineHeight = LineH ?? 1.2f, LetterSpacing = Spacing ?? 0f, Background = Back, Script = Script ?? 0
        };
    }
}

namespace Pagewright.Layout
{
    internal sealed class ResolvedStyle
    {
        public string Family = "Helvetica"; public float Size = 12, LineHeight = 1.2f, LetterSpacing; public Color Color = Colors.Black;
        public bool Bold, Italic, Underline, Strike; public Color? Background; public int Script;
        public float EffectiveSize => Script != 0 ? Size * 0.65f : Size;
        /// <summary>Distance the text is moved off the baseline (negative = up).</summary>
        public float Shift => Script > 0 ? -Size * 0.33f : Script < 0 ? Size * 0.1f : 0;
    }

    internal enum ItemKind { Run, NewLine, PageNumber, TotalPages, SectionPage }
    internal sealed class TextItem
    {
        public ItemKind Kind; public string Text = ""; public TextStyle Style = TextStyle.Empty; public LinkTarget? Link; public string? Section;
    }
    internal enum TextAlign { Left, Center, Right, Justify }

    internal sealed class TextBlockElement : Element
    {
        public readonly List<TextItem> Items = new List<TextItem>();
        public TextAlign Align = TextAlign.Left; public TextStyle BlockStyle = TextStyle.Empty;
        public int? MaxLines; public string Ellipsis = "…";
        int _lineIndex, _pending;

        sealed class Atom
        {
            public string Text = ""; public PdfFont Font = null!; public ResolvedStyle St = null!; public float Width; public bool Space; public LinkTarget? Link;
        }
        sealed class Line
        {
            public readonly List<Atom> Atoms = new List<Atom>(); public float Width, Above, Below; public bool Wrapped; public int SpaceCount;
            public float Height => Above + Below;
        }

        List<Line>? _lines; float _cacheWidth = -1; int _cachePage = -1, _cacheTotal = -1; bool? _dynamic;
        protected override void ResetOwn() { _lineIndex = 0; _pending = 0; }

        string DynamicText(TextItem it)
        {
            Ctx.UsesDynamicContent = true;
            switch (it.Kind)
            {
                case ItemKind.PageNumber: return Ctx.PageNumber.ToString(CultureInfo.InvariantCulture);
                case ItemKind.TotalPages: return Ctx.TotalPages.ToString(CultureInfo.InvariantCulture);
                case ItemKind.SectionPage: return it.Section != null && Ctx.PreviousSectionPages.TryGetValue(it.Section, out var p) ? p.ToString(CultureInfo.InvariantCulture) : "0";
                default: return it.Text;
            }
        }

        List<Line> Layout(float width)
        {
            // the layout only depends on the page number when the text contains page-number fields; otherwise lay it out once
            _dynamic ??= Items.Any(i => i.Kind != ItemKind.Run && i.Kind != ItemKind.NewLine);
            int page = _dynamic.Value ? Ctx.PageNumber : -1, total = _dynamic.Value ? Ctx.TotalPages : -1;
            if (_lines != null && _cacheWidth == width && _cachePage == page && _cacheTotal == total) return _lines;
            var lines = new List<Line>(); var cur = new Line(); var pending = new List<Atom>(); float pendingW = 0; bool firstOfPara = true;
            ResolvedStyle? last = null; PdfFont? lastFont = null;
            if (float.IsInfinity(width)) width = float.MaxValue / 4;

            void Metrics(Line l, ResolvedStyle st, PdfFont f)
            {
                float size = st.EffectiveSize, lh = st.LineHeight * st.Size, natural = (f.Ascent - f.Descent) * size;
                float above = (lh - natural) / 2 + f.Ascent * size, below = lh - above;
                if (st.Shift < 0) above += -st.Shift; else below += st.Shift;   // superscript raises the line, subscript lowers it
                l.Above = Math.Max(l.Above, above); l.Below = Math.Max(l.Below, below);
            }
            void EndLine(bool wrapped)
            {
                if (cur.Atoms.Count == 0 && last != null) Metrics(cur, last, lastFont!);
                cur.Wrapped = wrapped; lines.Add(cur); cur = new Line(); pending.Clear(); pendingW = 0; firstOfPara = !wrapped;
            }
            void Commit(Atom a) { cur.Atoms.Add(a); cur.Width += a.Width; if (a.Space) cur.SpaceCount++; else Metrics(cur, a.St, a.Font); }
            void CommitPending() { foreach (var s in pending) { Commit(s); Metrics(cur, s.St, s.Font); } pending.Clear(); pendingW = 0; }

            foreach (var it in Items)
            {
                var st = Style.Merge(BlockStyle).Merge(it.Style).Resolve(); var font = Ctx.Fonts.Get(st.Family, st.Bold, st.Italic); last = st; lastFont = font;
                if (it.Kind == ItemKind.NewLine) { EndLine(false); continue; }
                string text = it.Kind == ItemKind.Run ? it.Text : DynamicText(it);
                float size = st.EffectiveSize, ls = st.LetterSpacing * size;
                int i = 0;
                while (i < text.Length)
                {
                    char ch = text[i];
                    if (ch == '\r') { i++; continue; }
                    if (ch == '\n') { EndLine(false); i++; continue; }
                    if (ch == ' ' || ch == '\t')
                    {
                        int j = i; while (j < text.Length && (text[j] == ' ' || text[j] == '\t')) j++;
                        string sp = new string(' ', (j - i) + (text.Substring(i, j - i).Count(c => c == '\t') * 3));
                        var a = new Atom { Text = sp, Font = font, St = st, Width = font.Width(sp, size, ls), Space = true, Link = it.Link };
                        if (cur.Atoms.Count == 0 && firstOfPara && pending.Count == 0) { Commit(a); Metrics(cur, st, font); }
                        else if (cur.Atoms.Count > 0 || pending.Count > 0) { pending.Add(a); pendingW += a.Width; }
                        i = j; continue;
                    }
                    int k = i; while (k < text.Length && text[k] != ' ' && text[k] != '\t' && text[k] != '\n' && text[k] != '\r') k++;
                    string word = text.Substring(i, k - i); i = k;
                    float ww = font.Width(word, size, ls);
                    if (cur.Width + pendingW + ww <= width + MathF2.Eps) { CommitPending(); Commit(new Atom { Text = word, Font = font, St = st, Width = ww, Link = it.Link }); continue; }
                    if (cur.Atoms.Count > 0) EndLine(true);
                    if (ww <= width + MathF2.Eps) { Commit(new Atom { Text = word, Font = font, St = st, Width = ww, Link = it.Link }); continue; }
                    // a single word wider than the line: break it between characters
                    var chunk = new StringBuilder(); int p = 0;
                    while (p < word.Length)
                    {
                        int step = char.IsHighSurrogate(word[p]) && p + 1 < word.Length ? 2 : 1; string piece = word.Substring(p, step);
                        string trial = chunk.ToString() + piece;
                        if (chunk.Length > 0 && font.Width(trial, size, ls) > width + MathF2.Eps)
                        {
                            string s = chunk.ToString(); Commit(new Atom { Text = s, Font = font, St = st, Width = font.Width(s, size, ls), Link = it.Link }); EndLine(true); chunk.Clear();
                        }
                        chunk.Append(piece); p += step;
                    }
                    if (chunk.Length > 0) { string s = chunk.ToString(); Commit(new Atom { Text = s, Font = font, St = st, Width = font.Width(s, size, ls), Link = it.Link }); }
                }
            }
            if (cur.Atoms.Count > 0) EndLine(false);   // text that ends with a line break does not add a blank line

            if (MaxLines.HasValue && lines.Count > MaxLines.Value) ApplyClamp(lines, width);
            _lines = lines; _cacheWidth = width; _cachePage = page; _cacheTotal = total;
            return lines;
        }

        void ApplyClamp(List<Line> lines, float width)
        {
            lines.RemoveRange(MaxLines!.Value, lines.Count - MaxLines.Value);
            var l = lines[lines.Count - 1]; l.Wrapped = false;
            if (l.Atoms.Count == 0) return;
            var lastAtom = l.Atoms[l.Atoms.Count - 1]; float ew = lastAtom.Font.Width(Ellipsis, lastAtom.St.EffectiveSize, 0);
            while (l.Atoms.Count > 0 && l.Width + ew > width + MathF2.Eps) { var a = l.Atoms[l.Atoms.Count - 1]; l.Atoms.RemoveAt(l.Atoms.Count - 1); l.Width -= a.Width; }
            if (l.Atoms.Count > 0)
            {
                var a = l.Atoms[l.Atoms.Count - 1];
                l.Atoms.Add(new Atom { Text = Ellipsis, Font = a.Font, St = a.St, Width = a.Font.Width(Ellipsis, a.St.EffectiveSize, 0), Link = null }); l.Width += l.Atoms[l.Atoms.Count - 1].Width;
            }
        }

        internal override SpacePlan Measure(Size a)
        {
            if (Items.Count == 0) return SpacePlan.Full(0, 0);
            var lines = Layout(a.Width);
            if (_lineIndex >= lines.Count) return SpacePlan.Full(0, 0);
            float h = 0, w = 0; int n = 0;
            for (int i = _lineIndex; i < lines.Count; i++)
            {
                if (h + lines[i].Height > a.Height + MathF2.Eps) break;
                h += lines[i].Height; w = Math.Max(w, lines[i].Width); n++;
            }
            _pending = n;
            if (n == 0) return SpacePlan.Wrap;
            bool wide = Align != TextAlign.Left || lines.Count > 1 || _lineIndex > 0;
            float width = wide && !float.IsInfinity(a.Width) ? a.Width : w;
            return _lineIndex + n >= lines.Count ? SpacePlan.Full(width, h) : SpacePlan.Partial(width, h);
        }

        internal override void Draw(Size size)
        {
            var lines = _lines ?? Layout(size.Width); var c = Ctx.Canvas; float y = 0;   // reuse the layout made by Measure
            int end = Math.Min(lines.Count, _lineIndex + _pending);
            for (int li = _lineIndex; li < end; li++)
            {
                var line = lines[li]; float x = 0, extra = 0;
                if (Align == TextAlign.Center) x = (size.Width - line.Width) / 2; else if (Align == TextAlign.Right) x = size.Width - line.Width;
                else if (Align == TextAlign.Justify && line.Wrapped && line.SpaceCount > 0 && size.Width < float.MaxValue / 8) extra = (size.Width - line.Width) / line.SpaceCount;
                x = Math.Max(0, x); float baseline = y + line.Above;
                int i = 0;
                while (i < line.Atoms.Count)
                {
                    var a = line.Atoms[i]; int j = i + 1;
                    if (extra <= 0) while (j < line.Atoms.Count && Same(line.Atoms[j], a)) j++;
                    var sb = new StringBuilder(); float w = 0;
                    for (int k = i; k < j; k++) { sb.Append(line.Atoms[k].Text); w += line.Atoms[k].Width; }
                    if (extra > 0 && a.Space) { x += a.Width + extra; i = j; continue; }
                    var st = a.St; float s = st.EffectiveSize, by = baseline + st.Shift;
                    if (st.Background.HasValue) c.FillRect(x, y, w, line.Height, st.Background.Value);
                    c.Text(a.Font, s, st.Color, x, by, sb.ToString(), st.LetterSpacing * s);
                    if (st.Underline) c.Line(x, by + s * 0.12, x + w, by + s * 0.12, Math.Max(0.5, s * 0.055), st.Color);
                    if (st.Strike) c.Line(x, by - s * 0.28, x + w, by - s * 0.28, Math.Max(0.5, s * 0.055), st.Color);
                    if (a.Link != null) c.AddLink(x, y, w, line.Height, a.Link);
                    x += w; i = j;
                }
                y += line.Height;
            }
            _lineIndex = end; _pending = 0;
        }

        static bool Same(Atom a, Atom b) => a.St == b.St && a.Font == b.Font && a.Link == b.Link;
    }
}
