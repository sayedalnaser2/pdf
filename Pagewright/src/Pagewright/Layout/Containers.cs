using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Pagewright.Images;
using Pagewright.Infrastructure;

namespace Pagewright.Layout
{
    // ------------------------------------------------------------------------------------------------------------ column
    internal sealed class ColumnElement : Element
    {
        public readonly List<Container> Items = new List<Container>();
        public float Spacing;
        Element[] _els = new Element[0]; int _idx;
        readonly List<KeyValuePair<int, SpacePlan>> _pend = new List<KeyValuePair<int, SpacePlan>>();

        internal override IEnumerable<Element> Kids() => _els;
        internal override void Bind(RenderContext ctx, TextStyle style) { _els = Items.Select(i => i.Get()).ToArray(); base.Bind(ctx, style); }
        protected override void ResetOwn() { _idx = 0; _pend.Clear(); }

        internal override SpacePlan Measure(Size a)
        {
            _pend.Clear();
            if (_idx >= _els.Length) return SpacePlan.Full(0, 0);
            float used = 0, width = 0; bool placed = false;
            for (int i = _idx; i < _els.Length; i++)
            {
                float gap = placed ? Spacing : 0, rem = a.Height - used - gap;
                if (rem < -MathF2.Eps) break;
                var p = _els[i].Measure(new Size(a.Width, Math.Max(0, rem)));
                if (p.IsWrap) break;
                used += gap + p.Height; width = Math.Max(width, p.Width); placed = true; _pend.Add(new KeyValuePair<int, SpacePlan>(i, p));
                if (p.IsPartial) return SpacePlan.Partial(width, used);
            }
            if (!placed) return SpacePlan.Wrap;
            return _pend[_pend.Count - 1].Key == _els.Length - 1 ? SpacePlan.Full(width, used) : SpacePlan.Partial(width, used);
        }

        internal override void Draw(Size s)
        {
            float y = 0; bool first = true; var c = Ctx.Canvas;
            foreach (var kv in _pend)
            {
                if (!first) y += Spacing; first = false;
                c.Save(); c.Translate(0, y); _els[kv.Key].Draw(new Size(s.Width, kv.Value.Height)); c.Restore();
                y += kv.Value.Height;
            }
            if (_pend.Count > 0) { var last = _pend[_pend.Count - 1]; _idx = last.Value.IsPartial ? last.Key : last.Key + 1; }
            _pend.Clear();
        }
    }

    // ------------------------------------------------------------------------------------------------------------ row
    internal enum RowKind { Constant, Relative, Auto }
    internal sealed class RowItem { public RowKind Kind; public float Value; public Container Box = new Container(); }

    internal sealed class RowElement : Element
    {
        public readonly List<RowItem> Items = new List<RowItem>();
        public float Spacing;
        Element[] _els = new Element[0]; bool[] _done = new bool[0]; float[] _w = new float[0]; SpacePlan[] _plans = new SpacePlan[0];

        internal override IEnumerable<Element> Kids() => _els;
        internal override void Bind(RenderContext ctx, TextStyle style) { _els = Items.Select(i => i.Box.Get()).ToArray(); _done = new bool[_els.Length]; base.Bind(ctx, style); }
        protected override void ResetOwn() { _done = new bool[_els.Length]; }

        internal override SpacePlan Measure(Size a)
        {
            int n = _els.Length; if (n == 0) return SpacePlan.Full(0, 0);
            _w = new float[n]; _plans = new SpacePlan[n];
            float spacingTotal = Spacing * (n - 1), constTotal = Items.Where(i => i.Kind == RowKind.Constant).Sum(i => i.Value);
            bool inf = float.IsInfinity(a.Width);
            if (!inf && constTotal + spacingTotal > a.Width + MathF2.Eps) return SpacePlan.Wrap;
            float autoSum = 0, weights = Items.Where(i => i.Kind == RowKind.Relative).Sum(i => i.Value);
            for (int i = 0; i < n; i++)
            {
                if (Items[i].Kind == RowKind.Constant) _w[i] = Items[i].Value;
                else if (Items[i].Kind == RowKind.Auto)
                {
                    if (_done[i]) { _w[i] = 0; continue; }
                    var p = _els[i].Measure(new Size(inf ? float.PositiveInfinity : Math.Max(0, a.Width - constTotal - spacingTotal), a.Height));
                    if (p.IsWrap) return SpacePlan.Wrap; _w[i] = p.Width; autoSum += p.Width;
                }
            }
            float rest = inf ? 0 : Math.Max(0, a.Width - constTotal - autoSum - spacingTotal);
            for (int i = 0; i < n; i++) if (Items[i].Kind == RowKind.Relative && !inf) _w[i] = weights > 0 ? rest * Items[i].Value / weights : 0;
            float height = 0; bool partial = false;
            for (int i = 0; i < n; i++)
            {
                if (_done[i]) { _plans[i] = SpacePlan.Full(_w[i], 0); continue; }
                var p = _els[i].Measure(new Size(inf && Items[i].Kind == RowKind.Relative ? float.PositiveInfinity : _w[i], a.Height));
                if (p.IsWrap) return SpacePlan.Wrap;
                if (inf && Items[i].Kind == RowKind.Relative) _w[i] = p.Width;
                _plans[i] = p; height = Math.Max(height, p.Height); partial |= p.IsPartial;
            }
            float width = _w.Sum() + spacingTotal;
            if (!inf && Items.Any(i => i.Kind == RowKind.Relative)) width = a.Width;
            return partial ? SpacePlan.Partial(width, height) : SpacePlan.Full(width, height);
        }

        internal override void Draw(Size s)
        {
            float x = 0; var c = Ctx.Canvas;
            for (int i = 0; i < _els.Length; i++)
            {
                if (!_done[i]) { c.Save(); c.Translate(x, 0); _els[i].Draw(new Size(_w[i], s.Height)); c.Restore(); if (_plans[i].IsFull) _done[i] = true; }
                x += _w[i] + Spacing;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------ table
    internal sealed class TableColumn { public bool Relative; public float Value; }
    internal sealed class TableCellBox { public int Row, Col, RowSpan = 1, ColSpan = 1; public Container Box = new Container(); internal Element? El; internal float Height; internal int R, C; }

    internal sealed class TableElement : Element
    {
        public readonly List<TableColumn> Columns = new List<TableColumn>();
        public readonly List<TableCellBox> BodyCells = new List<TableCellBox>(), HeaderCells = new List<TableCellBox>(), FooterCells = new List<TableCellBox>();

        sealed class Part
        {
            public List<TableCellBox> Cells = new List<TableCellBox>(); public float[] RowH = new float[0]; public int Rows;
            public List<int[]> Groups = new List<int[]>();   // [firstRow, lastRow]
            public float Height => RowH.Sum();
        }
        Part _header = new Part(), _body = new Part(), _footer = new Part();
        float[] _colW = new float[0]; float _preparedWidth = -1; int _group, _pendingGroups;

        internal override IEnumerable<Element> Kids() { foreach (var c in HeaderCells.Concat(BodyCells).Concat(FooterCells)) if (c.El != null) yield return c.El; }
        internal override void Bind(RenderContext ctx, TextStyle style) { foreach (var c in HeaderCells.Concat(BodyCells).Concat(FooterCells)) c.El = c.Box.Get(); _preparedWidth = -1; base.Bind(ctx, style); }
        protected override void ResetOwn() { _group = 0; _pendingGroups = 0; _preparedWidth = -1; }
        internal override void ResetState() { _group = 0; _pendingGroups = 0; _preparedWidth = -1; foreach (var k in Kids()) k.ResetState(); }

        void Place(Part part, List<TableCellBox> cells)
        {
            part.Cells = cells; var used = new HashSet<long>(); int row = 1, col = 1, maxRow = 0, nc = Columns.Count;
            foreach (var c in cells)
            {
                if (c.ColSpan < 1 || c.RowSpan < 1) throw new LayoutException("Table cell spans must be at least 1.");
                if (c.ColSpan > nc) throw new LayoutException($"A table cell spans {c.ColSpan} columns but the table has only {nc} columns.");
                if (c.Row > 0 || c.Col > 0) { c.R = c.Row > 0 ? c.Row : row; c.C = c.Col > 0 ? c.Col : 1; }
                else
                {
                    while (true)
                    {
                        if (col + c.ColSpan - 1 > nc) { row++; col = 1; continue; }
                        bool free = true; for (int dr = 0; dr < c.RowSpan && free; dr++) for (int dc = 0; dc < c.ColSpan && free; dc++) if (used.Contains(((long)(row + dr) << 20) | (long)(col + dc))) free = false;
                        if (free) break; col++; if (col > nc) { row++; col = 1; }
                    }
                    c.R = row; c.C = col;
                }
                if (c.C + c.ColSpan - 1 > nc) throw new LayoutException($"A table cell reaches column {c.C + c.ColSpan - 1} but the table has only {nc} columns.");
                for (int dr = 0; dr < c.RowSpan; dr++) for (int dc = 0; dc < c.ColSpan; dc++) used.Add(((long)(c.R + dr) << 20) | (long)(c.C + dc));
                maxRow = Math.Max(maxRow, c.R + c.RowSpan - 1); row = c.R; col = c.C + c.ColSpan;
                if (col > nc) { row++; col = 1; }
            }
            part.Rows = maxRow;
        }

        float CellWidth(TableCellBox c) { float w = 0; for (int i = c.C - 1; i < c.C - 1 + c.ColSpan; i++) w += _colW[i]; return w; }

        void MeasureCells(Part p)
        {
            p.RowH = new float[p.Rows];
            foreach (var c in p.Cells)
            {
                c.El!.ResetState();
                var plan = c.El.Measure(new Size(CellWidth(c), float.PositiveInfinity));
                if (plan.IsWrap) throw new LayoutException("A table cell could not be measured.");
                c.Height = plan.Height;
            }
            foreach (var c in p.Cells.Where(x => x.RowSpan == 1)) p.RowH[c.R - 1] = Math.Max(p.RowH[c.R - 1], c.Height);
            foreach (var c in p.Cells.Where(x => x.RowSpan > 1))
            {
                float total = 0; for (int r = c.R - 1; r < c.R - 1 + c.RowSpan; r++) total += p.RowH[r];
                if (c.Height > total) p.RowH[c.R - 1 + c.RowSpan - 1] += c.Height - total;
            }
        }

        void BuildGroups(Part p)
        {
            var glue = new bool[Math.Max(1, p.Rows)];
            foreach (var c in p.Cells.Where(x => x.RowSpan > 1)) for (int r = c.R - 1; r < c.R - 1 + c.RowSpan - 1; r++) glue[r] = true;
            p.Groups.Clear(); int start = 0;
            for (int r = 0; r < p.Rows; r++) if (!glue[r]) { p.Groups.Add(new[] { start, r }); start = r + 1; }
        }

        void Prepare(float width)
        {
            if (Math.Abs(_preparedWidth - width) < 0.001f && _body.Cells == BodyCells) return;
            int nc = Columns.Count; if (nc == 0) throw new LayoutException("A table needs at least one column.");
            float constTotal = Columns.Where(c => !c.Relative).Sum(c => c.Value), weights = Columns.Where(c => c.Relative).Sum(c => c.Value);
            float rest = float.IsInfinity(width) ? 0 : Math.Max(0, width - constTotal);
            _colW = Columns.Select(c => c.Relative ? (weights > 0 ? rest * c.Value / weights : 0) : c.Value).ToArray();
            Place(_header, HeaderCells); Place(_body, BodyCells); Place(_footer, FooterCells);
            foreach (var p in new[] { _header, _body, _footer }) MeasureCells(p);
            BuildGroups(_body); _preparedWidth = width;
        }

        void RemeasureRepeating()
        {
            foreach (var p in new[] { _header, _footer }) foreach (var c in p.Cells) { c.El!.ResetState(); c.El.Measure(new Size(CellWidth(c), float.PositiveInfinity)); }
        }

        internal override SpacePlan Measure(Size a)
        {
            Prepare(a.Width);
            if (_group >= _body.Groups.Count && _body.Rows > 0) return SpacePlan.Full(0, 0);
            float width = _colW.Sum(), hh = _header.Height, fh = _footer.Height, used = hh;
            if (hh + fh > a.Height + MathF2.Eps) return SpacePlan.Wrap;
            int count = 0;
            for (int g = _group; g < _body.Groups.Count; g++)
            {
                float gh = 0; for (int r = _body.Groups[g][0]; r <= _body.Groups[g][1]; r++) gh += _body.RowH[r];
                if (used + gh + fh > a.Height + MathF2.Eps) break;
                used += gh; count++;
            }
            if (count == 0 && _body.Groups.Count > 0) return SpacePlan.Wrap;
            _pendingGroups = count; RemeasureRepeating();
            return _group + count >= _body.Groups.Count ? SpacePlan.Full(width, used + fh) : SpacePlan.Partial(width, used + fh);
        }

        float[] Offsets(float[] heights) { var o = new float[heights.Length + 1]; for (int i = 0; i < heights.Length; i++) o[i + 1] = o[i] + heights[i]; return o; }
        float[] ColOffsets() { var o = new float[_colW.Length + 1]; for (int i = 0; i < _colW.Length; i++) o[i + 1] = o[i] + _colW[i]; return o; }

        void DrawCells(IEnumerable<TableCellBox> cells, float[] rowOff, int firstRow, float baseY)
        {
            var co = ColOffsets(); var cv = Ctx.Canvas;
            foreach (var c in cells)
            {
                float y = rowOff[c.R - 1] - rowOff[firstRow] + baseY, h = rowOff[c.R - 1 + c.RowSpan] - rowOff[c.R - 1];
                cv.Save(); cv.Translate(co[c.C - 1], y); c.El!.Draw(new Size(CellWidth(c), h)); cv.Restore();
            }
        }

        internal override void Draw(Size s)
        {
            float y = 0;
            if (_header.Rows > 0) { DrawCells(_header.Cells, Offsets(_header.RowH), 0, 0); y = _header.Height; }
            if (_pendingGroups > 0)
            {
                var off = Offsets(_body.RowH); int firstRow = _body.Groups[_group][0], lastRow = _body.Groups[_group + _pendingGroups - 1][1];
                DrawCells(_body.Cells.Where(c => c.R - 1 >= firstRow && c.R - 1 <= lastRow), off, firstRow, y);
                y += off[lastRow + 1] - off[firstRow]; _group += _pendingGroups; _pendingGroups = 0;
            }
            if (_footer.Rows > 0) DrawCells(_footer.Cells, Offsets(_footer.RowH), 0, y);
        }
    }

    // ------------------------------------------------------------------------------------------------------------ image
    internal enum ImageScaling { FitWidth, FitHeight, FitArea, Resize, FillArea }

    internal sealed class ImageElement : Element
    {
        public byte[] Data = new byte[0]; public ImageScaling Scaling = ImageScaling.FitWidth; public float Opacity = 1;
        ImageResource? _res;
        ImageResource Res => _res ??= Ctx.Images.Get(Data);
        protected override void ResetOwn() { }

        const float PxToPt = 0.75f;
        internal override SpacePlan Measure(Size a)
        {
            float pw = Res.Width * PxToPt, ph = Res.Height * PxToPt, ar = (float)Res.Width / Res.Height; float w, h;
            bool iw = float.IsInfinity(a.Width), ih = float.IsInfinity(a.Height);
            switch (Scaling)
            {
                case ImageScaling.FitWidth: w = iw ? pw : a.Width; h = w / ar; break;
                case ImageScaling.FitHeight: h = ih ? ph : a.Height; w = h * ar; break;
                case ImageScaling.Resize: case ImageScaling.FillArea: w = iw ? pw : a.Width; h = ih ? ph : a.Height; break;
                default: { float k = Math.Min(iw ? float.MaxValue : a.Width / pw, ih ? float.MaxValue : a.Height / ph); if (k == float.MaxValue) k = 1; w = pw * k; h = ph * k; break; }
            }
            if (w > a.Width + MathF2.Eps || h > a.Height + MathF2.Eps) return SpacePlan.Wrap;
            return SpacePlan.Full(w, h);
        }
        internal override void Draw(Size s)
        {
            var p = Scaling == ImageScaling.Resize || Scaling == ImageScaling.FillArea ? SpacePlan.Full(s.Width, s.Height) : Measure(s);
            if (p.IsWrap) return;
            if (Scaling == ImageScaling.FillArea)
            {
                float ar = (float)Res.Width / Res.Height, k = Math.Max(s.Width / (Res.Width * PxToPt), s.Height / (Res.Height * PxToPt)), w = Res.Width * PxToPt * k, h = Res.Height * PxToPt * k;
                Ctx.Canvas.Save(); Ctx.Canvas.ClipRect(0, 0, s.Width, s.Height); Ctx.Canvas.Image(Res, (s.Width - w) / 2, (s.Height - h) / 2, w, h, Opacity); Ctx.Canvas.Restore();
            }
            else Ctx.Canvas.Image(Res, 0, 0, p.Width, p.Height, Opacity);
        }
    }
}
