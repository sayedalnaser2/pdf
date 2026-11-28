using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Pagewright.Fonts;
using Pagewright.Images;

namespace Pagewright.Infrastructure
{
    internal struct Matrix
    {
        public double A, B, C, D, E, F;
        public static Matrix Identity => new Matrix { A = 1, D = 1 };
        public Matrix Then(Matrix m) // this applied first, then m  (both as "point * matrix")
            => new Matrix { A = A * m.A + B * m.C, B = A * m.B + B * m.D, C = C * m.A + D * m.C, D = C * m.B + D * m.D, E = E * m.A + F * m.C + m.E, F = E * m.B + F * m.D + m.F };
        public void Apply(double x, double y, out double ox, out double oy) { ox = A * x + C * y + E; oy = B * x + D * y + F; }
    }

    internal abstract class LinkTarget { }
    internal sealed class UriTarget : LinkTarget { public string Uri = ""; }
    internal sealed class SectionTarget : LinkTarget { public string Name = ""; }

    internal sealed class LinkArea { public double X, Y, W, H; public LinkTarget Target = null!; }
    internal sealed class Destination { public string Name = ""; public int Page; public double X, Y; public string? BookmarkTitle; public int Level; }

    /// <summary>Records everything drawn on one page. Layout coordinates: origin top-left, y grows downwards, units are points.</summary>
    internal sealed class PageCanvas
    {
        public readonly float Width, Height; public readonly int PageIndex;
        readonly StringBuilder _c = new StringBuilder();
        readonly Stack<Matrix> _stack = new Stack<Matrix>(); Matrix _m = Matrix.Identity;
        public readonly List<PdfFont> Fonts = new List<PdfFont>();
        public readonly List<ImageResource> Images = new List<ImageResource>();
        readonly List<float> _opacities = new List<float>();
        public readonly List<LinkArea> Links = new List<LinkArea>();
        public readonly List<Destination> Destinations = new List<Destination>();

        public PageCanvas(float w, float h, int pageIndex)
        {
            Width = w; Height = h; PageIndex = pageIndex;
            _c.Append("1 0 0 -1 0 ").Append(Num.F(h)).Append(" cm\n");
        }

        public int OpacityCount => _opacities.Count;
        public IReadOnlyList<float> Opacities => _opacities;
        public byte[] Content => Encoding.ASCII.GetBytes(_c.ToString());

        // ---- transforms
        public void Save() { _stack.Push(_m); _c.Append("q\n"); }
        public void Restore() { _m = _stack.Pop(); _c.Append("Q\n"); }
        public int Depth => _stack.Count;
        void Cm(Matrix t) { _m = t.Then(_m); _c.Append(Num.F(t.A)).Append(' ').Append(Num.F(t.B)).Append(' ').Append(Num.F(t.C)).Append(' ').Append(Num.F(t.D)).Append(' ').Append(Num.F(t.E)).Append(' ').Append(Num.F(t.F)).Append(" cm\n"); }
        public void Translate(double x, double y) { if (x == 0 && y == 0) return; Cm(new Matrix { A = 1, D = 1, E = x, F = y }); }
        /// <summary>Rotates clockwise (as seen on the page) around the current origin.</summary>
        public void Rotate(double degrees) { double r = degrees * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r); Cm(new Matrix { A = c, B = s, C = -s, D = c }); }
        public void Scale(double sx, double sy) { Cm(new Matrix { A = sx, D = sy }); }

        /// <summary>Absolute page position of a point given in the current local coordinates.</summary>
        public void ToPage(double x, double y, out double px, out double py) => _m.Apply(x, y, out px, out py);

        // ---- state helpers
        static string Rg(Color c) => Num.F(c.R / 255.0) + " " + Num.F(c.G / 255.0) + " " + Num.F(c.B / 255.0);
        string Gs(float opacity)
        {
            int i = _opacities.FindIndex(o => Math.Abs(o - opacity) < 0.002f);
            if (i < 0) { _opacities.Add(opacity); i = _opacities.Count - 1; }
            return "/GS" + (i + 1);
        }
        void BeginAlpha(Color c) { if (c.A < 255) _c.Append("q ").Append(Gs(c.A / 255f)).Append(" gs\n"); }
        void EndAlpha(Color c) { if (c.A < 255) _c.Append("Q\n"); }

        // ---- shapes
        void RoundedPath(double x, double y, double w, double h, double r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2);
            if (r <= 0.01) { _c.Append(Num.F(x)).Append(' ').Append(Num.F(y)).Append(' ').Append(Num.F(w)).Append(' ').Append(Num.F(h)).Append(" re\n"); return; }
            double k = r * 0.5522847498;
            void P(double px, double py) => _c.Append(Num.F(px)).Append(' ').Append(Num.F(py)).Append(' ');
            P(x + r, y); _c.Append("m\n"); P(x + w - r, y); _c.Append("l\n");
            P(x + w - r + k, y); P(x + w, y + r - k); P(x + w, y + r); _c.Append("c\n"); P(x + w, y + h - r); _c.Append("l\n");
            P(x + w, y + h - r + k); P(x + w - r + k, y + h); P(x + w - r, y + h); _c.Append("c\n"); P(x + r, y + h); _c.Append("l\n");
            P(x + r - k, y + h); P(x, y + h - r + k); P(x, y + h - r); _c.Append("c\n"); P(x, y + r); _c.Append("l\n");
            P(x, y + r - k); P(x + r - k, y); P(x + r, y); _c.Append("c\nh\n");
        }
        public void FillRect(double x, double y, double w, double h, Color color, double radius = 0)
        {
            if (color.A == 0 || w <= 0 || h <= 0) return;
            BeginAlpha(color); _c.Append(Rg(color)).Append(" rg\n"); RoundedPath(x, y, w, h, radius); _c.Append("f\n"); EndAlpha(color);
        }
        /// <summary>Strokes a rectangle; the line is drawn inside the given bounds.</summary>
        public void StrokeRect(double x, double y, double w, double h, double lineWidth, Color color, double radius = 0)
        {
            if (color.A == 0 || lineWidth <= 0 || w <= 0 || h <= 0) return;
            double i = lineWidth / 2;
            BeginAlpha(color); _c.Append(Rg(color)).Append(" RG ").Append(Num.F(lineWidth)).Append(" w\n"); RoundedPath(x + i, y + i, w - lineWidth, h - lineWidth, Math.Max(0, radius - i)); _c.Append("S\n"); EndAlpha(color);
        }
        public void Line(double x1, double y1, double x2, double y2, double lineWidth, Color color, double[]? dash = null)
        {
            if (color.A == 0 || lineWidth <= 0) return;
            BeginAlpha(color); _c.Append(Rg(color)).Append(" RG ").Append(Num.F(lineWidth)).Append(" w\n");
            if (dash != null && dash.Length > 0) { _c.Append('['); foreach (var d in dash) _c.Append(Num.F(d)).Append(' '); _c.Append("] 0 d\n"); }
            _c.Append(Num.F(x1)).Append(' ').Append(Num.F(y1)).Append(" m ").Append(Num.F(x2)).Append(' ').Append(Num.F(y2)).Append(" l S\n");
            if (dash != null && dash.Length > 0) _c.Append("[] 0 d\n");
            EndAlpha(color);
        }
        public void Ellipse(double x, double y, double w, double h, Color? fill, Color? stroke = null, double lineWidth = 1)
        {
            double rx = w / 2, ry = h / 2, cx = x + rx, cy = y + ry, kx = rx * 0.5522847498, ky = ry * 0.5522847498;
            void P(double px, double py) => _c.Append(Num.F(px)).Append(' ').Append(Num.F(py)).Append(' ');
            _c.Append("q\n");
            if (fill.HasValue) { if (fill.Value.A < 255) _c.Append(Gs(fill.Value.A / 255f)).Append(" gs\n"); _c.Append(Rg(fill.Value)).Append(" rg\n"); }
            if (stroke.HasValue) _c.Append(Rg(stroke.Value)).Append(" RG ").Append(Num.F(lineWidth)).Append(" w\n");
            P(cx + rx, cy); _c.Append("m\n"); P(cx + rx, cy + ky); P(cx + kx, cy + ry); P(cx, cy + ry); _c.Append("c\n");
            P(cx - kx, cy + ry); P(cx - rx, cy + ky); P(cx - rx, cy); _c.Append("c\n"); P(cx - rx, cy - ky); P(cx - kx, cy - ry); P(cx, cy - ry); _c.Append("c\n");
            P(cx + kx, cy - ry); P(cx + rx, cy - ky); P(cx + rx, cy); _c.Append("c h\n");
            _c.Append(fill.HasValue && stroke.HasValue ? "B\n" : fill.HasValue ? "f\n" : "S\n"); _c.Append("Q\n");
        }
        public void Polygon(IList<double> xy, Color? fill, Color? stroke = null, double lineWidth = 1, bool close = true)
        {
            if (xy.Count < 4) return;
            _c.Append("q\n");
            if (fill.HasValue) { if (fill.Value.A < 255) _c.Append(Gs(fill.Value.A / 255f)).Append(" gs\n"); _c.Append(Rg(fill.Value)).Append(" rg\n"); }
            if (stroke.HasValue) _c.Append(Rg(stroke.Value)).Append(" RG ").Append(Num.F(lineWidth)).Append(" w\n");
            for (int i = 0; i + 1 < xy.Count; i += 2) _c.Append(Num.F(xy[i])).Append(' ').Append(Num.F(xy[i + 1])).Append(i == 0 ? " m\n" : " l\n");
            if (close) _c.Append("h\n");
            _c.Append(fill.HasValue && stroke.HasValue ? "B\n" : fill.HasValue ? "f\n" : "S\n"); _c.Append("Q\n");
        }
        /// <summary>Restricts drawing to a rectangle until Restore().</summary>
        /// <summary>Sets the opacity of everything drawn until Restore().</summary>
        public void SetOpacity(float opacity) { _c.Append(Gs(opacity)).Append(" gs\n"); }
        public void ClipRect(double x, double y, double w, double h) { _c.Append(Num.F(x)).Append(' ').Append(Num.F(y)).Append(' ').Append(Num.F(w)).Append(' ').Append(Num.F(h)).Append(" re W n\n"); }

        // ---- text and images
        public void Text(PdfFont font, double size, Color color, double x, double baseline, string text, double letterSpacing = 0)
        {
            if (text.Length == 0 || color.A == 0) return;
            if (!Fonts.Contains(font)) Fonts.Add(font);
            BeginAlpha(color);
            _c.Append("BT\n").Append(Rg(color)).Append(" rg\n/").Append(font.ResourceName).Append(' ').Append(Num.F(size)).Append(" Tf\n");
            if (letterSpacing != 0) _c.Append(Num.F(letterSpacing)).Append(" Tc\n");
            _c.Append("1 0 0 -1 ").Append(Num.F(x)).Append(' ').Append(Num.F(baseline)).Append(" Tm\n").Append(font.Show(text)).Append("\nET\n");
            EndAlpha(color);
        }
        public void Image(ImageResource img, double x, double y, double w, double h, float opacity = 1f)
        {
            if (!Images.Contains(img)) Images.Add(img);
            _c.Append("q\n");
            if (opacity < 0.999f) _c.Append(Gs(opacity)).Append(" gs\n");
            _c.Append(Num.F(w)).Append(" 0 0 ").Append(Num.F(-h)).Append(' ').Append(Num.F(x)).Append(' ').Append(Num.F(y + h)).Append(" cm\n/").Append(img.ResourceName).Append(" Do\nQ\n");
        }

        // ---- links and destinations (positions are converted to page coordinates immediately)
        public void AddLink(double x, double y, double w, double h, LinkTarget target)
        {
            ToPage(x, y, out var x1, out var y1); ToPage(x + w, y + h, out var x2, out var y2);
            Links.Add(new LinkArea { X = Math.Min(x1, x2), Y = Math.Min(y1, y2), W = Math.Abs(x2 - x1), H = Math.Abs(y2 - y1), Target = target });
        }
        public void AddDestination(string name, double x, double y, string? bookmark = null, int level = 0)
        {
            ToPage(x, y, out var px, out var py);
            Destinations.Add(new Destination { Name = name, Page = PageIndex, X = px, Y = py, BookmarkTitle = bookmark, Level = level });
        }
    }
}
