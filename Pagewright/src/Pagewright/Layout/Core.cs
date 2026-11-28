using System;
using System.Collections.Generic;
using Pagewright.Fonts;
using Pagewright.Images;
using Pagewright.Infrastructure;

namespace Pagewright
{
    /// <summary>Something that can hold one element. Chain extension methods on it: container.Padding(10).Text("Hi").</summary>
    public interface IContainer { }
}

namespace Pagewright.Layout
{
    internal enum PlanKind { Wrap, Partial, Full }

    /// <summary>How much space an element needs on the current page. Wrap = nothing fits here, Partial = part fits, Full = all fits.</summary>
    internal readonly struct SpacePlan
    {
        public readonly PlanKind Kind; public readonly float Width, Height;
        SpacePlan(PlanKind k, float w, float h) { Kind = k; Width = w; Height = h; }
        public static SpacePlan Wrap => new SpacePlan(PlanKind.Wrap, 0, 0);
        public static SpacePlan Full(float w, float h) => new SpacePlan(PlanKind.Full, w, h);
        public static SpacePlan Partial(float w, float h) => new SpacePlan(PlanKind.Partial, w, h);
        public static SpacePlan Of(PlanKind k, float w, float h) => new SpacePlan(k, w, h);
        public bool IsWrap => Kind == PlanKind.Wrap; public bool IsPartial => Kind == PlanKind.Partial; public bool IsFull => Kind == PlanKind.Full;
        public Size Size => new Size(Width, Height);
    }

    /// <summary>Settings and shared state while one document is being laid out.</summary>
    internal sealed class RenderContext
    {
        public PageCanvas Canvas = null!;
        public int PageNumber, TotalPages = 1;
        public FontCatalog Fonts = null!; public ImageCatalog Images = null!;
        public Dictionary<string, int> PreviousSectionPages = new Dictionary<string, int>();
        public Dictionary<string, int> SectionPages = new Dictionary<string, int>();
        public bool UsesDynamicContent;
        public int MissingGlyphs;
    }

    internal abstract class Element
    {
        protected RenderContext Ctx = null!; protected TextStyle Style = TextStyle.Empty;

        internal virtual void Bind(RenderContext ctx, TextStyle style)
        {
            Ctx = ctx; Style = style;
            foreach (var k in Kids()) k.Bind(ctx, ChildStyle(style));
        }
        protected virtual TextStyle ChildStyle(TextStyle style) => style;
        internal virtual IEnumerable<Element> Kids() { yield break; }
        /// <summary>Back to the initial state (nothing drawn yet). Used for headers and footers that repeat on every page.</summary>
        internal virtual void ResetState() { ResetOwn(); foreach (var k in Kids()) k.ResetState(); }
        protected virtual void ResetOwn() { }

        /// <summary>How much space is needed. Must not change the element's progress.</summary>
        internal abstract SpacePlan Measure(Size available);
        /// <summary>Draws what the last Measure said fits and advances the progress. (0,0) is the top-left of the allotted size.</summary>
        internal abstract void Draw(Size size);
    }

    internal sealed class EmptyElement : Element
    {
        internal override SpacePlan Measure(Size a) => SpacePlan.Full(0, 0);
        internal override void Draw(Size s) { }
    }

    /// <summary>The standard implementation of <see cref="IContainer"/>.</summary>
    internal class Container : IContainer
    {
        internal Element? Child;
        /// <summary>The element that created this container, so BorderColor / CornerRadius can adjust it.</summary>
        internal Element? Owner;
        internal Element Get() => Child ?? new EmptyElement();
    }

    /// <summary>Base for elements that wrap exactly one child.</summary>
    internal abstract class SingleChild : Element
    {
        internal readonly Container Inner;
        protected SingleChild() { Inner = new Container { Owner = this }; }
        protected Element Child => _child ??= Inner.Get();
        Element? _child;
        internal override IEnumerable<Element> Kids() { yield return Child; }
        internal override void Bind(RenderContext ctx, TextStyle style) { _child = null; base.Bind(ctx, style); }
    }

    // ------------------------------------------------------------------------------------------------------------ wrappers
    internal sealed class PaddingElement : SingleChild
    {
        public float L, T, R, B;
        internal override SpacePlan Measure(Size a)
        {
            float iw = a.Width - L - R, ih = a.Height - T - B;
            if (iw < -MathF2.Eps || ih < -MathF2.Eps) return SpacePlan.Wrap;
            var p = Child.Measure(new Size(Math.Max(0, iw), Math.Max(0, ih)));
            return p.IsWrap ? p : SpacePlan.Of(p.Kind, p.Width + L + R, p.Height + T + B);
        }
        internal override void Draw(Size s)
        {
            Ctx.Canvas.Save(); Ctx.Canvas.Translate(L, T);
            Child.Draw(new Size(Math.Max(0, s.Width - L - R), Math.Max(0, s.Height - T - B)));
            Ctx.Canvas.Restore();
        }
    }

    internal sealed class BackgroundElement : SingleChild
    {
        public Color Fill; public float Radius;
        internal override SpacePlan Measure(Size a) => Child.Measure(a);
        internal override void Draw(Size s) { Ctx.Canvas.FillRect(0, 0, s.Width, s.Height, Fill, Radius); Child.Draw(s); }
    }

    internal sealed class BorderElement : SingleChild
    {
        public float L, T, R, B, Radius; public Color Color = Colors.Black;
        /// <summary>A Background wrapped directly around this border; it takes the same corner radius.</summary>
        public BackgroundElement? OuterBackground;
        internal override SpacePlan Measure(Size a)
        {
            float iw = a.Width - L - R, ih = a.Height - T - B;
            if (iw < -MathF2.Eps || ih < -MathF2.Eps) return SpacePlan.Wrap;
            var p = Child.Measure(new Size(Math.Max(0, iw), Math.Max(0, ih)));
            return p.IsWrap ? p : SpacePlan.Of(p.Kind, p.Width + L + R, p.Height + T + B);
        }
        internal override void Draw(Size s)
        {
            var c = Ctx.Canvas;
            if (L > 0 && L == T && T == R && R == B) c.StrokeRect(0, 0, s.Width, s.Height, L, Color, Radius);
            else
            {
                if (L > 0) c.FillRect(0, 0, L, s.Height, Color); if (R > 0) c.FillRect(s.Width - R, 0, R, s.Height, Color);
                if (T > 0) c.FillRect(0, 0, s.Width, T, Color); if (B > 0) c.FillRect(0, s.Height - B, s.Width, B, Color);
            }
            c.Save(); c.Translate(L, T); Child.Draw(new Size(Math.Max(0, s.Width - L - R), Math.Max(0, s.Height - T - B))); c.Restore();
        }
    }

    internal enum HAlign { None, Left, Center, Right }
    internal enum VAlign { None, Top, Middle, Bottom }

    internal sealed class AlignElement : SingleChild
    {
        public HAlign H; public VAlign V;
        internal override SpacePlan Measure(Size a)
        {
            var p = Child.Measure(a);
            if (p.IsWrap) return p;
            float w = H != HAlign.None && !float.IsInfinity(a.Width) ? a.Width : p.Width;
            float h = V != VAlign.None && !float.IsInfinity(a.Height) ? a.Height : p.Height;
            return SpacePlan.Of(p.Kind, w, h);
        }
        internal override void Draw(Size s)
        {
            var p = Child.Measure(s); if (p.IsWrap) return;
            float x = H == HAlign.Center ? (s.Width - p.Width) / 2 : H == HAlign.Right ? s.Width - p.Width : 0;
            float y = V == VAlign.Middle ? (s.Height - p.Height) / 2 : V == VAlign.Bottom ? s.Height - p.Height : 0;
            Ctx.Canvas.Save(); Ctx.Canvas.Translate(Math.Max(0, x), Math.Max(0, y)); Child.Draw(new Size(p.Width, p.Height)); Ctx.Canvas.Restore();
        }
    }

    internal sealed class SizeElement : SingleChild
    {
        public float? Width, Height, MinW, MaxW, MinH, MaxH;
        internal override SpacePlan Measure(Size a)
        {
            if (Width.HasValue && Width.Value > a.Width + MathF2.Eps) return SpacePlan.Wrap;
            if (MinW.HasValue && MinW.Value > a.Width + MathF2.Eps) return SpacePlan.Wrap;
            if (Height.HasValue && Height.Value > a.Height + MathF2.Eps) return SpacePlan.Wrap;
            if (MinH.HasValue && MinH.Value > a.Height + MathF2.Eps) return SpacePlan.Wrap;
            float aw = Width ?? Math.Min(a.Width, MaxW ?? float.PositiveInfinity), ah = Height ?? Math.Min(a.Height, MaxH ?? float.PositiveInfinity);
            var p = Child.Measure(new Size(aw, ah));
            if (p.IsWrap) return p;
            float w = Width ?? Math.Max(p.Width, MinW ?? 0), h = Height ?? Math.Max(p.Height, MinH ?? 0);
            return SpacePlan.Of(p.Kind, w, h);
        }
        internal override void Draw(Size s) => Child.Draw(s);
    }

    internal sealed class ShowEntireElement : SingleChild
    {
        internal override SpacePlan Measure(Size a) { var p = Child.Measure(a); return p.IsPartial ? SpacePlan.Wrap : p; }
        internal override void Draw(Size s) => Child.Draw(s);
    }

    internal sealed class EnsureSpaceElement : SingleChild
    {
        public float MinHeight;
        internal override SpacePlan Measure(Size a) => a.Height + MathF2.Eps < MinHeight ? SpacePlan.Wrap : Child.Measure(a);
        internal override void Draw(Size s) => Child.Draw(s);
    }

    /// <summary>Forces the following content onto a new page.</summary>
    internal sealed class PageBreakElement : Element
    {
        bool _done;
        protected override void ResetOwn() { _done = false; }
        internal override SpacePlan Measure(Size a) => _done ? SpacePlan.Full(0, 0) : SpacePlan.Partial(0, 0);
        internal override void Draw(Size s) { if (!_done) _done = true; }
    }

    internal sealed class LinkElement : SingleChild
    {
        public LinkTarget Target = null!;
        internal override SpacePlan Measure(Size a) => Child.Measure(a);
        internal override void Draw(Size s) { Child.Draw(s); Ctx.Canvas.AddLink(0, 0, s.Width, s.Height, Target); }
    }

    internal sealed class SectionElement : SingleChild
    {
        public string Name = ""; public string? Bookmark; public int Level; bool _registered;
        protected override void ResetOwn() { _registered = false; }
        internal override SpacePlan Measure(Size a) => Child.Measure(a);
        internal override void Draw(Size s)
        {
            if (!_registered)
            {
                _registered = true;
                if (Name.Length > 0 && !Ctx.SectionPages.ContainsKey(Name)) Ctx.SectionPages[Name] = Ctx.PageNumber;
                Ctx.Canvas.AddDestination(Name, 0, 0, Bookmark, Level);
            }
            Child.Draw(s);
        }
    }

    internal sealed class DefaultTextStyleElement : SingleChild
    {
        public Func<TextStyle, TextStyle> Change = x => x;
        protected override TextStyle ChildStyle(TextStyle style) => Change(style);
        internal override SpacePlan Measure(Size a) => Child.Measure(a);
        internal override void Draw(Size s) => Child.Draw(s);
    }

    internal sealed class RotateElement : SingleChild
    {
        public float Degrees;
        internal override SpacePlan Measure(Size a) { var p = Child.Measure(a); return p.IsWrap ? p : SpacePlan.Full(p.Width, p.Height); }
        internal override void Draw(Size s)
        {
            var p = Child.Measure(s); if (p.IsWrap) return;
            var c = Ctx.Canvas; c.Save(); c.Translate(s.Width / 2, s.Height / 2); c.Rotate(Degrees); c.Translate(-p.Width / 2, -p.Height / 2); Child.Draw(new Size(p.Width, p.Height)); c.Restore();
        }
    }

    internal sealed class OpacityElement : SingleChild
    {
        public float Opacity = 1;
        internal override SpacePlan Measure(Size a) => Child.Measure(a);
        internal override void Draw(Size s) { Ctx.Canvas.Save(); Ctx.Canvas.SetOpacity(Opacity); Child.Draw(s); Ctx.Canvas.Restore(); }
    }

    /// <summary>Lets the caller draw anything with the low-level canvas.</summary>
    internal sealed class CanvasElement : Element
    {
        public Action<DrawingCanvas, Size> Painter = (c, s) => { };
        internal override SpacePlan Measure(Size a) => SpacePlan.Full(float.IsInfinity(a.Width) ? 0 : a.Width, float.IsInfinity(a.Height) ? 0 : a.Height);
        internal override void Draw(Size s) { Painter(new DrawingCanvas(Ctx), s); }
    }

    internal sealed class LineElement : Element
    {
        public bool Vertical; public float Thickness = 1; public Color Color = Colors.Black; public float[]? Dash;
        internal override SpacePlan Measure(Size a)
        {
            if (Vertical) return a.Width + MathF2.Eps < Thickness ? SpacePlan.Wrap : SpacePlan.Full(Thickness, float.IsInfinity(a.Height) ? 0 : a.Height);
            return a.Height + MathF2.Eps < Thickness ? SpacePlan.Wrap : SpacePlan.Full(float.IsInfinity(a.Width) ? 0 : a.Width, Thickness);
        }
        internal override void Draw(Size s)
        {
            var d = Dash == null ? null : Array.ConvertAll(Dash, v => (double)v);
            if (Vertical) Ctx.Canvas.Line(Thickness / 2, 0, Thickness / 2, s.Height, Thickness, Color, d);
            else Ctx.Canvas.Line(0, Thickness / 2, s.Width, Thickness / 2, Thickness, Color, d);
        }
    }

    internal sealed class PlaceholderElement : Element
    {
        public string Label = "Placeholder";
        internal override SpacePlan Measure(Size a) => SpacePlan.Full(float.IsInfinity(a.Width) ? 100 : a.Width, float.IsInfinity(a.Height) ? 50 : Math.Min(a.Height, 50));
        internal override void Draw(Size s)
        {
            Ctx.Canvas.FillRect(0, 0, s.Width, s.Height, Colors.Grey.Lighten4);
            var f = Ctx.Fonts.Get("Helvetica", false, false);
            float w = f.Width(Label, 10, 0);
            Ctx.Canvas.Text(f, 10, Colors.Grey.Darken1, (s.Width - w) / 2, s.Height / 2 + 3.5, Label);
        }
    }
}
