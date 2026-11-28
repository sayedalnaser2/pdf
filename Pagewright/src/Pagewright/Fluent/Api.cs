using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Pagewright.Infrastructure;
using Pagewright.Layout;

namespace Pagewright
{
    // ------------------------------------------------------------------------------------------------------------ descriptors
    /// <summary>Items stacked top to bottom. A column splits between pages automatically.</summary>
    public sealed class ColumnDescriptor
    {
        internal readonly ColumnElement El = new ColumnElement();
        public ColumnDescriptor Spacing(float value, Unit unit = Unit.Point) { El.Spacing = value.ToPoints(unit); return this; }
        /// <summary>Adds an item and returns its container.</summary>
        public IContainer Item() { var c = new Container(); El.Items.Add(c); return c; }
    }

    /// <summary>Items side by side. Give each a fixed width, a relative share of the free space, or let it take what it needs.</summary>
    public sealed class RowDescriptor
    {
        internal readonly RowElement El = new RowElement();
        public RowDescriptor Spacing(float value, Unit unit = Unit.Point) { El.Spacing = value.ToPoints(unit); return this; }
        IContainer Add(RowKind k, float v) { var it = new RowItem { Kind = k, Value = v }; El.Items.Add(it); return it.Box; }
        public IContainer ConstantItem(float width, Unit unit = Unit.Point) => Add(RowKind.Constant, width.ToPoints(unit));
        public IContainer RelativeItem(float weight = 1) => Add(RowKind.Relative, weight);
        public IContainer AutoItem() => Add(RowKind.Auto, 0);
    }

    public sealed class TableColumnsDescriptor
    {
        internal readonly TableElement El;
        internal TableColumnsDescriptor(TableElement e) { El = e; }
        public void ConstantColumn(float width, Unit unit = Unit.Point) => El.Columns.Add(new TableColumn { Value = width.ToPoints(unit) });
        public void RelativeColumn(float weight = 1) => El.Columns.Add(new TableColumn { Relative = true, Value = weight });
    }

    /// <summary>One table cell. It is a container: table.Cell().Padding(4).Text("Hi").</summary>
    public sealed class TableCellContainer : IContainer
    {
        internal readonly TableCellBox Cell;
        internal TableCellContainer(TableCellBox c) { Cell = c; }
        /// <summary>Puts the cell in a given row (1-based).</summary>
        public TableCellContainer Row(int row) { Cell.Row = row; return this; }
        public TableCellContainer Column(int column) { Cell.Col = column; return this; }
        public TableCellContainer RowSpan(int rows) { Cell.RowSpan = rows; return this; }
        public TableCellContainer ColumnSpan(int columns) { Cell.ColSpan = columns; return this; }
    }

    public sealed class TableCellsDescriptor
    {
        readonly List<TableCellBox> _cells;
        internal TableCellsDescriptor(List<TableCellBox> cells) { _cells = cells; }
        /// <summary>Adds a cell. Without Row/Column the cell goes into the next free place.</summary>
        public TableCellContainer Cell() { var c = new TableCellBox(); _cells.Add(c); return new TableCellContainer(c); }
    }

    public sealed class TableDescriptor
    {
        internal readonly TableElement El = new TableElement();
        public void ColumnsDefinition(Action<TableColumnsDescriptor> handler) => handler(new TableColumnsDescriptor(El));
        /// <summary>Header rows, repeated at the top of every page the table continues on.</summary>
        public void Header(Action<TableCellsDescriptor> handler) => handler(new TableCellsDescriptor(El.HeaderCells));
        public void Footer(Action<TableCellsDescriptor> handler) => handler(new TableCellsDescriptor(El.FooterCells));
        public TableCellContainer Cell() { var c = new TableCellBox(); El.BodyCells.Add(c); return new TableCellContainer(c); }
    }

    /// <summary>Styles a piece of text. Style methods apply to this span; alignment methods apply to the whole paragraph.</summary>
    public sealed class TextDescriptor
    {
        internal readonly TextBlockElement Block; internal readonly TextItem? Item;
        internal TextDescriptor(TextBlockElement b, TextItem? item) { Block = b; Item = item; }
        TextDescriptor Apply(Func<TextStyle, TextStyle> f)
        {
            if (Item != null) Item.Style = f(Item.Style); else Block.BlockStyle = f(Block.BlockStyle);
            return this;
        }
        public TextDescriptor FontFamily(string family) => Apply(s => s.FontFamily(family));
        public TextDescriptor FontSize(float size, Unit unit = Unit.Point) => Apply(s => s.FontSize(size, unit));
        public TextDescriptor FontColor(Color color) => Apply(s => s.FontColor(color));
        public TextDescriptor Bold(bool on = true) => Apply(s => s.Bold(on));
        public TextDescriptor Italic(bool on = true) => Apply(s => s.Italic(on));
        public TextDescriptor Underline(bool on = true) => Apply(s => s.Underline(on));
        public TextDescriptor Strikethrough(bool on = true) => Apply(s => s.Strikethrough(on));
        public TextDescriptor LineHeight(float multiple) => Apply(s => s.LineHeight(multiple));
        public TextDescriptor LetterSpacing(float fraction) => Apply(s => s.LetterSpacing(fraction));
        public TextDescriptor BackgroundColor(Color color) => Apply(s => s.BackgroundColor(color));
        public TextDescriptor Superscript() => Apply(s => s.Superscript());
        public TextDescriptor Subscript() => Apply(s => s.Subscript());
        /// <summary>Applies a style to every span of this paragraph that does not set it itself.</summary>
        public TextDescriptor DefaultTextStyle(Func<TextStyle, TextStyle> f) { Block.BlockStyle = f(Block.BlockStyle); return this; }

        public TextDescriptor AlignLeft() { Block.Align = TextAlign.Left; return this; }
        public TextDescriptor AlignCenter() { Block.Align = TextAlign.Center; return this; }
        public TextDescriptor AlignRight() { Block.Align = TextAlign.Right; return this; }
        public TextDescriptor Justify() { Block.Align = TextAlign.Justify; return this; }
        /// <summary>Cuts the text after this many lines and adds an ellipsis.</summary>
        public TextDescriptor ClampLines(int lines, string ellipsis = "…") { Block.MaxLines = lines; Block.Ellipsis = ellipsis; return this; }

        TextDescriptor Add(TextItem it) { Block.Items.Add(it); return new TextDescriptor(Block, it); }
        public TextDescriptor Span(string text) => Add(new TextItem { Kind = ItemKind.Run, Text = text ?? "" });
        /// <summary>Text followed by a line break.</summary>
        public TextDescriptor Line(string text) { var d = Span(text); Block.Items.Add(new TextItem { Kind = ItemKind.NewLine }); return d; }
        public TextDescriptor EmptyLine() { Block.Items.Add(new TextItem { Kind = ItemKind.NewLine }); return this; }
        public TextDescriptor CurrentPageNumber() => Add(new TextItem { Kind = ItemKind.PageNumber });
        public TextDescriptor TotalPages() => Add(new TextItem { Kind = ItemKind.TotalPages });
        /// <summary>The page number where a named <c>Section</c> starts.</summary>
        public TextDescriptor PageNumberOfSection(string name) => Add(new TextItem { Kind = ItemKind.SectionPage, Section = name });
        public TextDescriptor Hyperlink(string text, string url) => Add(new TextItem { Kind = ItemKind.Run, Text = text, Link = new UriTarget { Uri = url } });
        public TextDescriptor SectionLink(string text, string section) => Add(new TextItem { Kind = ItemKind.Run, Text = text, Link = new SectionTarget { Name = section } });
    }

    public sealed class ImageDescriptor
    {
        internal readonly ImageElement El;
        internal ImageDescriptor(ImageElement e) { El = e; }
        /// <summary>Fills the available width and keeps the proportions (default).</summary>
        public ImageDescriptor FitWidth() { El.Scaling = ImageScaling.FitWidth; return this; }
        public ImageDescriptor FitHeight() { El.Scaling = ImageScaling.FitHeight; return this; }
        /// <summary>Scales to fit inside the area, keeping the proportions.</summary>
        public ImageDescriptor FitArea() { El.Scaling = ImageScaling.FitArea; return this; }
        /// <summary>Stretches to exactly the area.</summary>
        public ImageDescriptor Resize() { El.Scaling = ImageScaling.Resize; return this; }
        /// <summary>Covers the whole area and crops what sticks out.</summary>
        public ImageDescriptor FillArea() { El.Scaling = ImageScaling.FillArea; return this; }
        public ImageDescriptor Opacity(float value) { El.Opacity = value; return this; }
    }

    public sealed class LineDescriptor
    {
        internal readonly LineElement El;
        internal LineDescriptor(LineElement e) { El = e; }
        public LineDescriptor LineColor(Color c) { El.Color = c; return this; }
        public LineDescriptor Dashed(float dash = 4, float gap = 3) { El.Dash = new[] { dash, gap }; return this; }
    }

    /// <summary>A reusable piece of layout.</summary>
    public interface IComponent { void Compose(IContainer container); }

    /// <summary>Low-level drawing, available inside <c>container.Canvas((canvas, size) =&gt; ...)</c>. Origin is the top-left corner, y grows downwards.</summary>
    public sealed class DrawingCanvas
    {
        readonly RenderContext _ctx;
        internal DrawingCanvas(RenderContext c) { _ctx = c; }
        PageCanvas C => _ctx.Canvas;
        public void Save() => C.Save();
        public void Restore() => C.Restore();
        public void Translate(float x, float y) => C.Translate(x, y);
        public void Rotate(float degrees) => C.Rotate(degrees);
        public void Scale(float sx, float sy) => C.Scale(sx, sy);
        public void DrawRectangle(float x, float y, float w, float h, Color? fill = null, Color? stroke = null, float lineWidth = 1, float radius = 0)
        {
            if (fill.HasValue) C.FillRect(x, y, w, h, fill.Value, radius);
            if (stroke.HasValue) C.StrokeRect(x, y, w, h, lineWidth, stroke.Value, radius);
        }
        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float width = 1, bool dashed = false) => C.Line(x1, y1, x2, y2, width, color, dashed ? new double[] { 4, 3 } : null);
        public void DrawEllipse(float x, float y, float w, float h, Color? fill = null, Color? stroke = null, float lineWidth = 1) => C.Ellipse(x, y, w, h, fill, stroke, lineWidth);
        /// <summary>Points as x1, y1, x2, y2, ...</summary>
        public void DrawPolygon(IEnumerable<float> points, Color? fill = null, Color? stroke = null, float lineWidth = 1, bool close = true) => C.Polygon(points.Select(p => (double)p).ToList(), fill, stroke, lineWidth, close);
        /// <summary>Draws one line of text; y is the baseline.</summary>
        public void DrawText(string text, float x, float baselineY, TextStyle? style = null)
        {
            var st = TextStyle.Empty.Merge(style ?? TextStyle.Empty).Resolve(); var f = _ctx.Fonts.Get(st.Family, st.Bold, st.Italic);
            C.Text(f, st.Size, st.Color, x, baselineY, text, st.LetterSpacing * st.Size);
        }
        public float MeasureText(string text, TextStyle? style = null)
        {
            var st = TextStyle.Empty.Merge(style ?? TextStyle.Empty).Resolve(); return _ctx.Fonts.Get(st.Family, st.Bold, st.Italic).Width(text, st.Size, st.LetterSpacing * st.Size);
        }
        public void DrawImage(byte[] data, float x, float y, float w, float h) => C.Image(_ctx.Images.Get(data), x, y, w, h);
    }

    // ------------------------------------------------------------------------------------------------------------ extension methods
    /// <summary>The fluent API. Every method wraps the container's content in a new element and returns the inner container, so calls chain.</summary>
    public static class ContainerExtensions
    {
        static Container Unwrap(IContainer c)
        {
            if (c is Container k) return k;
            if (c is TableCellContainer t) return t.Cell.Box;
            throw new ArgumentException("Unknown container type.");
        }
        static IContainer Wrap(IContainer parent, SingleChild e)
        {
            var p = Unwrap(parent);
            if (e is BorderElement b && p.Owner is BackgroundElement bg) b.OuterBackground = bg;   // Background(...).Border(...): round them together
            p.Child = e; return e.Inner;
        }
        static void Put(IContainer parent, Element e) { Unwrap(parent).Child = e; }

        // ---- spacing, decoration
        public static IContainer Padding(this IContainer c, float value, Unit unit = Unit.Point) { float v = value.ToPoints(unit); return Wrap(c, new PaddingElement { L = v, T = v, R = v, B = v }); }
        public static IContainer PaddingHorizontal(this IContainer c, float value, Unit unit = Unit.Point) { float v = value.ToPoints(unit); return Wrap(c, new PaddingElement { L = v, R = v }); }
        public static IContainer PaddingVertical(this IContainer c, float value, Unit unit = Unit.Point) { float v = value.ToPoints(unit); return Wrap(c, new PaddingElement { T = v, B = v }); }
        public static IContainer PaddingLeft(this IContainer c, float value, Unit unit = Unit.Point) => Wrap(c, new PaddingElement { L = value.ToPoints(unit) });
        public static IContainer PaddingRight(this IContainer c, float value, Unit unit = Unit.Point) => Wrap(c, new PaddingElement { R = value.ToPoints(unit) });
        public static IContainer PaddingTop(this IContainer c, float value, Unit unit = Unit.Point) => Wrap(c, new PaddingElement { T = value.ToPoints(unit) });
        public static IContainer PaddingBottom(this IContainer c, float value, Unit unit = Unit.Point) => Wrap(c, new PaddingElement { B = value.ToPoints(unit) });

        public static IContainer Background(this IContainer c, Color color) => Wrap(c, new BackgroundElement { Fill = color });
        public static IContainer Border(this IContainer c, float width, Unit unit = Unit.Point) { float v = width.ToPoints(unit); return Wrap(c, new BorderElement { L = v, T = v, R = v, B = v }); }
        public static IContainer BorderLeft(this IContainer c, float width, Unit unit = Unit.Point) => Wrap(c, new BorderElement { L = width.ToPoints(unit) });
        public static IContainer BorderRight(this IContainer c, float width, Unit unit = Unit.Point) => Wrap(c, new BorderElement { R = width.ToPoints(unit) });
        public static IContainer BorderTop(this IContainer c, float width, Unit unit = Unit.Point) => Wrap(c, new BorderElement { T = width.ToPoints(unit) });
        public static IContainer BorderBottom(this IContainer c, float width, Unit unit = Unit.Point) => Wrap(c, new BorderElement { B = width.ToPoints(unit) });
        public static IContainer BorderHorizontal(this IContainer c, float width, Unit unit = Unit.Point) { float v = width.ToPoints(unit); return Wrap(c, new BorderElement { T = v, B = v }); }
        public static IContainer BorderVertical(this IContainer c, float width, Unit unit = Unit.Point) { float v = width.ToPoints(unit); return Wrap(c, new BorderElement { L = v, R = v }); }
        /// <summary>Sets the colour of the border created just before it: Border(1).BorderColor(Colors.Grey.Medium).</summary>
        public static IContainer BorderColor(this IContainer c, Color color) { if (Unwrap(c).Owner is BorderElement b) b.Color = color; return c; }
        /// <summary>Rounds the corners of the Background or Border created just before it.</summary>
        public static IContainer CornerRadius(this IContainer c, float radius, Unit unit = Unit.Point)
        {
            var o = Unwrap(c).Owner; float r = radius.ToPoints(unit);
            if (o is BorderElement b) { b.Radius = r; if (b.OuterBackground != null) b.OuterBackground.Radius = r; } else if (o is BackgroundElement g) g.Radius = r;
            return c;
        }

        // ---- alignment and size
        public static IContainer AlignLeft(this IContainer c) => Wrap(c, new AlignElement { H = HAlign.Left });
        public static IContainer AlignCenter(this IContainer c) => Wrap(c, new AlignElement { H = HAlign.Center });
        public static IContainer AlignRight(this IContainer c) => Wrap(c, new AlignElement { H = HAlign.Right });
        public static IContainer AlignTop(this IContainer c) => Wrap(c, new AlignElement { V = VAlign.Top });
        public static IContainer AlignMiddle(this IContainer c) => Wrap(c, new AlignElement { V = VAlign.Middle });
        public static IContainer AlignBottom(this IContainer c) => Wrap(c, new AlignElement { V = VAlign.Bottom });
        public static IContainer Width(this IContainer c, float v, Unit unit = Unit.Point) => Wrap(c, new SizeElement { Width = v.ToPoints(unit) });
        public static IContainer Height(this IContainer c, float v, Unit unit = Unit.Point) => Wrap(c, new SizeElement { Height = v.ToPoints(unit) });
        public static IContainer MinWidth(this IContainer c, float v, Unit unit = Unit.Point) => Wrap(c, new SizeElement { MinW = v.ToPoints(unit) });
        public static IContainer MaxWidth(this IContainer c, float v, Unit unit = Unit.Point) => Wrap(c, new SizeElement { MaxW = v.ToPoints(unit) });
        public static IContainer MinHeight(this IContainer c, float v, Unit unit = Unit.Point) => Wrap(c, new SizeElement { MinH = v.ToPoints(unit) });
        public static IContainer MaxHeight(this IContainer c, float v, Unit unit = Unit.Point) => Wrap(c, new SizeElement { MaxH = v.ToPoints(unit) });
        /// <summary>Makes the content see-through: 1 = solid, 0 = invisible.</summary>
        public static IContainer Opacity(this IContainer c, float opacity) => Wrap(c, new OpacityElement { Opacity = opacity });
        public static IContainer Rotate(this IContainer c, float degrees) => Wrap(c, new RotateElement { Degrees = degrees });

        // ---- page flow
        /// <summary>Never splits the content over two pages; it moves to the next page whole.</summary>
        public static IContainer ShowEntire(this IContainer c) => Wrap(c, new ShowEntireElement());
        /// <summary>Moves to the next page unless at least this much height is left.</summary>
        public static IContainer EnsureSpace(this IContainer c, float minHeight = 150, Unit unit = Unit.Point) => Wrap(c, new EnsureSpaceElement { MinHeight = minHeight.ToPoints(unit) });
        public static void PageBreak(this IContainer c) => Put(c, new PageBreakElement());

        // ---- links, sections, bookmarks
        public static IContainer Hyperlink(this IContainer c, string url) => Wrap(c, new LinkElement { Target = new UriTarget { Uri = url } });
        public static IContainer SectionLink(this IContainer c, string section) => Wrap(c, new LinkElement { Target = new SectionTarget { Name = section } });
        /// <summary>Marks this place so links (and PageNumberOfSection) can refer to it.</summary>
        public static IContainer Section(this IContainer c, string name) => Wrap(c, new SectionElement { Name = name });
        /// <summary>Adds an entry to the PDF's outline (the bookmarks panel). Level 0 = top level.</summary>
        public static IContainer Bookmark(this IContainer c, string title, int level = 0) => Wrap(c, new SectionElement { Name = "", Bookmark = title, Level = level });

        // ---- text style
        public static IContainer DefaultTextStyle(this IContainer c, Func<TextStyle, TextStyle> style) => Wrap(c, new DefaultTextStyleElement { Change = style });
        public static IContainer DefaultTextStyle(this IContainer c, TextStyle style) => Wrap(c, new DefaultTextStyleElement { Change = s => s.Merge(style) });

        // ---- content
        public static TextDescriptor Text(this IContainer c, string text)
        {
            var b = new TextBlockElement(); Put(c, b); var d = new TextDescriptor(b, null); return d.Span(text);
        }
        public static void Text(this IContainer c, Action<TextDescriptor> handler)
        {
            var b = new TextBlockElement(); Put(c, b); handler(new TextDescriptor(b, null));
        }
        public static void Column(this IContainer c, Action<ColumnDescriptor> handler) { var d = new ColumnDescriptor(); handler(d); Put(c, d.El); }
        public static void Row(this IContainer c, Action<RowDescriptor> handler) { var d = new RowDescriptor(); handler(d); Put(c, d.El); }
        public static void Table(this IContainer c, Action<TableDescriptor> handler) { var d = new TableDescriptor(); handler(d); Put(c, d.El); }
        public static ImageDescriptor Image(this IContainer c, byte[] data) { var e = new ImageElement { Data = data ?? throw new ArgumentNullException(nameof(data)) }; Put(c, e); return new ImageDescriptor(e); }
        public static ImageDescriptor Image(this IContainer c, Stream stream) { using (var ms = new MemoryStream()) { stream.CopyTo(ms); return c.Image(ms.ToArray()); } }
        public static ImageDescriptor Image(this IContainer c, string path) => c.Image(File.ReadAllBytes(path));
        public static LineDescriptor LineHorizontal(this IContainer c, float thickness = 1, Unit unit = Unit.Point) { var e = new LineElement { Thickness = thickness.ToPoints(unit) }; Put(c, e); return new LineDescriptor(e); }
        public static LineDescriptor LineVertical(this IContainer c, float thickness = 1, Unit unit = Unit.Point) { var e = new LineElement { Thickness = thickness.ToPoints(unit), Vertical = true }; Put(c, e); return new LineDescriptor(e); }
        /// <summary>Draw anything yourself: shapes, charts, diagrams.</summary>
        public static void Canvas(this IContainer c, Action<DrawingCanvas, Size> painter) => Put(c, new CanvasElement { Painter = painter });
        public static void Placeholder(this IContainer c, string label = "Placeholder") => Put(c, new PlaceholderElement { Label = label });
        public static void Component(this IContainer c, IComponent component) => component.Compose(c);
        /// <summary>Runs a block of layout code on this container (handy for conditional content).</summary>
        public static IContainer Element(this IContainer c, Action<IContainer> handler) { handler(c); return c; }
    }
}
