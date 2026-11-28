using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Pagewright;

// A tiny dependency-free test runner. Usage: Pagewright.Tests <output-dir> <assets-dir>
// It writes PDFs for tests/validate.py to inspect with independent tools, and checks what it can in-process.
static class T
{
    static int _pass, _fail;
    public static string Out = "out", Assets = "assets";
    public static void Check(string name, bool ok, string detail = "") { if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL  " + name + (detail.Length > 0 ? "  (" + detail + ")" : "")); } if (ok) Console.WriteLine("PASS  " + name); }
    public static void Throws<E>(string name, Action a, string? contains = null) where E : Exception
    {
        try { a(); Check(name, false, "no exception"); }
        catch (E e) { Check(name, contains == null || e.Message.Contains(contains), "message: " + e.Message); }
        catch (Exception e) { Check(name, false, "wrong exception " + e.GetType().Name + ": " + e.Message); }
    }
    public static int Summary() { Console.WriteLine($"\n{_pass} passed, {_fail} failed"); return _fail == 0 ? 0 : 1; }
    public static string P(string f) => Path.Combine(Out, f);
}

static class Program
{
    static int Main(string[] args)
    {
        T.Out = args.Length > 0 ? args[0] : "out"; T.Assets = args.Length > 1 ? args[1] : "assets"; Directory.CreateDirectory(T.Out);
        Images(); Fonts(); Text(); Flow(); Tables(); Navigation(); Security(); Drawing(); Errors(); Layout2(); Independence(); Performance();
        return T.Summary();
    }

    static Document OnePage(float w, float h, Action<IContainer> content, float margin = 0) => Document.Create(c => c.Page(p => { p.Size(w, h); p.Margin(margin); content(p.Content()); }));

    // ---------------------------------------------------------------------------------------------- images
    static void Images()
    {
        foreach (var f in Directory.GetFiles(T.Assets).OrderBy(x => x))
        {
            var bytes = File.ReadAllBytes(f); var name = Path.GetFileName(f);
            OnePage(200, 200, c => c.Image(bytes).FitArea()).GeneratePdf(T.P("img_" + name + ".pdf"));
            T.Check("image " + name + " written", true);
        }
        // fit modes on one page
        var png = File.ReadAllBytes(Path.Combine(T.Assets, "rgb.png"));
        Document.Create(c => c.Page(p =>
        {
            p.Size(300, 400); p.Margin(10);
            p.Content().Column(col => { col.Spacing(5); col.Item().Width(100).Image(png); col.Item().Height(50).Image(png).FitHeight(); col.Item().Width(120).Height(40).Image(png).Resize(); col.Item().Width(120).Height(40).Image(png).FillArea(); });
        })).GeneratePdf(T.P("img_modes.pdf"));
        // the same image twice must be stored once
        var one = OnePage(200, 200, c => c.Column(col => { col.Item().Height(90).Image(png).FitArea(); col.Item().Height(90).Image(png).FitArea(); })).GeneratePdf();
        var s = Encoding.ASCII.GetString(one); int n = 0, i = 0; while ((i = s.IndexOf("/Subtype /Image", i, StringComparison.Ordinal)) >= 0) { n++; i++; }
        T.Check("repeated image is embedded once", n == 1, "found " + n);
        T.Throws<NotSupportedException>("unsupported image format rejected", () => OnePage(100, 100, c => c.Image(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })).GeneratePdf(), "JPEG and PNG");
    }

    // ---------------------------------------------------------------------------------------------- fonts
    static void Fonts()
    {
        var dir = Environment.GetEnvironmentVariable("PAGEWRIGHT_TEST_FONT_DIR") ?? "/usr/share/fonts/truetype/dejavu";
        var regular = Path.Combine(dir, "DejaVuSans.ttf"); var bold = Path.Combine(dir, "DejaVuSans-Bold.ttf");
        if (!File.Exists(regular)) { Console.WriteLine("SKIP  font tests (no " + regular + ")"); return; }
        FontManager.RegisterFontFromFile(regular); FontManager.RegisterFontFromFile(bold);
        T.Check("font family read from file", FontManager.IsRegistered("DejaVu Sans"));
        var doc = Document.Create(c => c.Page(p =>
        {
            p.Size(PageSizes.A5); p.Margin(20); p.DefaultTextStyle(x => x.FontFamily("DejaVu Sans").FontSize(14));
            p.Content().Column(col =>
            {
                col.Spacing(6);
                col.Item().Text("Unicode: Ελληνικά Привет мир ąęłńó çüöä ½ ≤ ≥ ∑ €").FontSize(12);
                col.Item().Text("Bold line: Ελληνικά Привет").Bold();
                col.Item().Text("Mixed: Helvetica fallback is not used when a family is set. AVATAR kerning.");
                col.Item().Text("Standard Times").FontFamily("Times").Italic();
                col.Item().Text("Courier text").FontFamily("Courier").Bold();
            });
        }));
        var bytes = doc.GeneratePdf(); File.WriteAllBytes(T.P("fonts_unicode.pdf"), bytes);
        T.Check("TrueType subset keeps the file small", bytes.Length < 40000, bytes.Length + " bytes (the font file is " + new FileInfo(regular).Length + ")");
        if (Directory.Exists("/usr/share/fonts/truetype/liberation"))
        {
            T.Check("system font found and registered by family name", FontManager.TryRegisterSystemFont("Liberation Sans") && FontManager.IsRegistered("Liberation Sans"));
            var lib = Document.Create(c => c.Page(p => { p.Size(300, 100); p.Content().Text("Liberation Sans via system lookup").FontFamily("Liberation Sans").Bold(); })).GeneratePdf();
            File.WriteAllBytes(T.P("fonts_system.pdf"), lib); T.Check("system-looked-up font renders", lib.Length > 1000);
        }
        T.Check("missing system font reports false", !FontManager.TryRegisterSystemFont("No Such Font Family 12345"));
        T.Throws<ArgumentException>("unknown font family gives a helpful error", () => OnePage(100, 100, c => c.Text("x").FontFamily("NoSuchFont")).GeneratePdf(), "not available");
        T.Throws<InvalidDataException>("garbage font file rejected", () => FontManager.RegisterFont(new byte[100]));
    }

    // ---------------------------------------------------------------------------------------------- text
    static void Text()
    {
        const string lorem = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.";
        Document.Create(c => c.Page(p =>
        {
            p.Size(300, 600); p.Margin(20); p.DefaultTextStyle(x => x.FontSize(10));
            p.Content().Column(col =>
            {
                col.Spacing(8);
                col.Item().Text(lorem);
                col.Item().Text(lorem).AlignCenter();
                col.Item().Text(lorem).AlignRight();
                col.Item().Text(lorem).Justify();
                col.Item().Text("Supercalifragilisticexpialidocious_and_a_very_long_unbreakable_word_that_must_be_split_across_lines");
                col.Item().Text(t => { t.Span("E = mc"); t.Span("2").Superscript(); t.Span(" and H"); t.Span("2").Subscript(); t.Span("O. "); t.Span("underlined").Underline(); t.Span(" "); t.Span("struck").Strikethrough(); t.Span(" "); t.Span("highlight").BackgroundColor(Colors.Yellow.Lighten2); });
                col.Item().Text(t => { t.Line("First line"); t.EmptyLine(); t.Line("After a blank line"); t.Span("Tabs\tand   multiple    spaces."); });
                col.Item().Text(lorem).ClampLines(2);
                col.Item().Text("Spaced out").LetterSpacing(0.3f);
            });
        })).GeneratePdf(T.P("text_features.pdf"));
        T.Check("text features written", true);
    }

    // ---------------------------------------------------------------------------------------------- flow across pages
    static void Flow()
    {
        var words = Enumerable.Range(1, 3000).Select(i => "w" + i).ToList(); var text = string.Join(" ", words);
        var doc = Document.Create(c => c.Page(p => { p.Size(300, 400); p.Margin(25); p.Content().Text(text).FontSize(11); }));
        doc.GeneratePdf(T.P("flow_text.pdf")); T.Check("long text splits over many pages", doc.PageCount > 5, "pages " + doc.PageCount);
        // column with many items, header + footer
        var doc2 = Document.Create(c => c.Page(p =>
        {
            p.Size(300, 300); p.Margin(20);
            p.Header().Text("HEADER").Bold(); p.Footer().AlignRight().Text(t => { t.CurrentPageNumber(); t.Span("/"); t.TotalPages(); });
            p.Content().Column(col => { col.Spacing(4); for (int i = 1; i <= 80; i++) col.Item().Text("Item number " + i); });
        }));
        doc2.GeneratePdf(T.P("flow_column.pdf")); T.Check("column splits between pages", doc2.PageCount > 2, "pages " + doc2.PageCount);
        // row where one cell is much longer than the other: continues on next page
        var doc3 = Document.Create(c => c.Page(p =>
        {
            p.Size(300, 200); p.Margin(10);
            p.Content().Row(r => { r.RelativeItem().Text(string.Join(" ", Enumerable.Range(1, 400).Select(i => "L" + i))); r.RelativeItem().Text("short right cell"); });
        }));
        doc3.GeneratePdf(T.P("flow_row.pdf")); T.Check("row splits with a short and a long cell", doc3.PageCount > 1, "pages " + doc3.PageCount);
        // page break, show entire, ensure space
        var doc4 = Document.Create(c => c.Page(p =>
        {
            p.Size(300, 300); p.Margin(20);
            p.Content().Column(col =>
            {
                col.Item().Text("Page one");
                col.Item().PageBreak();
                col.Item().Text("Page two");
                col.Item().PageBreak();
                col.Item().Text("Page three");
                col.Item().Height(220).Background(Colors.Grey.Lighten3);
                col.Item().ShowEntire().Height(100).Background(Colors.Blue.Lighten3).Text("moved whole to next page");
            });
        }));
        doc4.GeneratePdf(T.P("flow_breaks.pdf")); T.Check("page breaks and ShowEntire", doc4.PageCount == 4, "pages " + doc4.PageCount);
        var multi = Document.Create(c => { c.Page(p => { p.Size(PageSizes.A6); p.Content().Text("A6 page"); }); c.Page(p => { p.Size(PageSizes.A4.Landscape()); p.Content().Text("Landscape A4"); }); });
        multi.GeneratePdf(T.P("multi_page_sizes.pdf")); T.Check("several page definitions", multi.PageCount == 2);
    }

    // ---------------------------------------------------------------------------------------------- tables
    static void Tables()
    {
        var doc = Document.Create(c => c.Page(p =>
        {
            p.Size(400, 300); p.Margin(20); p.DefaultTextStyle(x => x.FontSize(10));
            p.Content().Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(2); cd.ConstantColumn(60); });
                t.Header(h => { h.Cell().Background(Colors.Grey.Lighten2).Padding(3).Text("A").Bold(); h.Cell().Background(Colors.Grey.Lighten2).Padding(3).Text("B").Bold(); h.Cell().Background(Colors.Grey.Lighten2).Padding(3).Text("C").Bold(); });
                t.Cell().ColumnSpan(2).Border(1).Padding(3).Text("spans two columns");
                t.Cell().Border(1).Padding(3).Text("c1");
                t.Cell().RowSpan(2).Border(1).Padding(3).Text("spans two rows\nand has two lines");
                t.Cell().Border(1).Padding(3).Text("b2");
                t.Cell().Border(1).Padding(3).Text("c2");
                t.Cell().Row(5).Column(2).Border(1).Padding(3).Text("explicit row 5, column 2");
                for (int i = 0; i < 30; i++) { t.Cell().Border(1).Padding(3).Text("r" + i); t.Cell().Border(1).Padding(3).Text("x"); t.Cell().Border(1).Padding(3).Text("y"); }
                t.Footer(f => { f.Cell().ColumnSpan(3).Background(Colors.Grey.Lighten3).Padding(3).AlignRight().Text("footer on every page"); });
            });
        }));
        doc.GeneratePdf(T.P("table_spans.pdf")); T.Check("table with spans, header, footer splits over pages", doc.PageCount >= 2, "pages " + doc.PageCount);
        T.Throws<LayoutException>("table cell beyond the last column", () => OnePage(300, 300, c => c.Table(t => { t.ColumnsDefinition(cd => cd.RelativeColumn()); t.Cell().ColumnSpan(2).Text("x"); })).GeneratePdf(), "columns");
        T.Throws<LayoutException>("table without columns", () => OnePage(300, 300, c => c.Table(t => { t.Cell().Text("x"); })).GeneratePdf(), "column");
    }

    // ---------------------------------------------------------------------------------------------- links, sections, outline
    static void Navigation()
    {
        var doc = Document.Create(c => c.Page(p =>
        {
            p.Size(300, 300); p.Margin(20);
            p.Footer().AlignCenter().Text(t => { t.Span("page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages(); });
            p.Content().Column(col =>
            {
                col.Item().Bookmark("Contents").Column(c2 =>
                {
                    c2.Item().Text("Table of contents").Bold();
                    c2.Item().Text(t => { t.SectionLink("Chapter one", "ch1"); t.Span(" .... page "); t.PageNumberOfSection("ch1"); });
                    c2.Item().Text(t => { t.SectionLink("Chapter two", "ch2"); t.Span(" .... page "); t.PageNumberOfSection("ch2"); });
                });
                col.Item().PageBreak();
                col.Item().Section("ch1").Bookmark("Chapter one").Text("Chapter one").FontSize(20);
                col.Item().Bookmark("A subsection", 1).Text("Subsection 1.1");
                col.Item().PageBreak();
                col.Item().Section("ch2").Bookmark("Chapter two").Text("Chapter two").FontSize(20);
                col.Item().Hyperlink("https://example.com/a b").Text("external link");
            });
        })).WithTitle("Navigation test").WithMetadata(new DocumentMetadata { Title = "Navigation test", Author = "Tester", Subject = "S", Keywords = "k1, k2", Language = "en-US" });
        doc.GeneratePdf(T.P("navigation.pdf")); T.Check("sections/bookmarks/links document", doc.PageCount == 3, "pages " + doc.PageCount);
    }

    // ---------------------------------------------------------------------------------------------- encryption
    static void Security()
    {
        Document Make() => Document.Create(c => c.Page(p => { p.Size(300, 200); p.Margin(20); p.Content().Text("Secret content: the quick brown fox"); }));
        Make().WithPassword("open-sesame", "owner-pw", PdfPermissions.Print).GeneratePdf(T.P("encrypted.pdf"));
        Make().WithPassword("", "owner-pw", PdfPermissions.None).GeneratePdf(T.P("encrypted_open_but_restricted.pdf"));
        var plain = Make().GeneratePdf(); var enc = Make().WithPassword("pw").GeneratePdf();
        T.Check("encrypted file does not contain the plain text", Encoding.Latin1.GetString(enc).IndexOf("Secret", StringComparison.Ordinal) < 0 && Encoding.Latin1.GetString(plain).Length > 0);
    }

    // ---------------------------------------------------------------------------------------------- drawing
    static void Drawing()
    {
        Document.Create(c => c.Page(p =>
        {
            p.Size(200, 200); p.Margin(0); p.PageColor(Color.FromHex("#EEEEEE"));
            p.Content().Canvas((cv, s) =>
            {
                cv.DrawRectangle(10, 10, 60, 40, fill: Colors.Blue.Medium, stroke: Colors.Black, lineWidth: 2, radius: 8);
                cv.DrawEllipse(100, 10, 80, 40, fill: Colors.Green.Medium);
                cv.DrawLine(10, 70, 190, 70, Colors.Red.Medium, 3, dashed: true);
                cv.DrawPolygon(new float[] { 20, 150, 60, 90, 100, 150 }, fill: Colors.Orange.Medium, stroke: Colors.Black);
                cv.Save(); cv.Translate(150, 120); cv.Rotate(45); cv.DrawRectangle(-15, -15, 30, 30, fill: Colors.Purple.Medium); cv.Restore();
                cv.DrawText("canvas text", 10, 190, TextStyle.Default.FontSize(12).Bold());
            });
        })).GeneratePdf(T.P("drawing.pdf"));
        Document.Create(c => c.Page(p => { p.Size(200, 200); p.Margin(0); p.Watermark("DRAFT", 60, -30, Colors.Red.WithOpacity(0.3f)); p.Content().Text("under the watermark"); })).GeneratePdf(T.P("watermark.pdf"));
        Document.Create(c => c.Page(p =>
        {
            p.Size(200, 100); p.Margin(0);
            p.Content().Opacity(0.5f).Background(Colors.Black).Height(100);
        })).GeneratePdf(T.P("opacity.pdf"));
        Document.Create(c => c.Page(p => { p.Size(200, 200); p.Margin(10); p.Content().Background(Colors.Teal.Lighten4).Border(4).BorderColor(Colors.Teal.Darken2).CornerRadius(20).Padding(16).Text("Rounded box with a border").FontSize(14); })).GeneratePdf(T.P("rounded.pdf"));
        T.Check("drawing documents written", true);
    }

    // ---------------------------------------------------------------------------------------------- error handling
    static void Errors()
    {
        T.Throws<LayoutException>("oversized fixed-height element reports a clear error", () => OnePage(200, 200, c => c.Height(500).Background(Colors.Red.Medium)).GeneratePdf(), "does not fit");
        T.Throws<LayoutException>("document without pages", () => Document.Create(c => { }).GeneratePdf(), "no pages");
        T.Throws<LayoutException>("margins larger than the page", () => OnePage(100, 100, c => c.Text("x"), margin: 80).GeneratePdf(), "margins");
        T.Throws<LayoutException>("header taller than the page", () => Document.Create(c => c.Page(p => { p.Size(200, 100); p.Margin(10); p.Header().Height(300); p.Content().Text("x"); })).GeneratePdf(), "header");
        var empty = Document.Create(c => c.Page(p => { p.Content().Text(""); })); empty.GeneratePdf(); T.Check("empty text gives one blank page", empty.PageCount == 1);
        var onlyHeader = Document.Create(c => c.Page(p => { p.Header().Text("only a header"); })); onlyHeader.GeneratePdf(); T.Check("page with no content", onlyHeader.PageCount == 1);
        T.Check("colour parsing", Color.FromHex("#f80") == Color.FromRgb(255, 136, 0) && Color.FromHex("80FF0000").A == 0x80 && ((Color)"#123456").B == 0x56);
        T.Check("unit conversion", Math.Abs(1f.ToPoints(Unit.Inch) - 72) < 1e-4 && Math.Abs(25.4f.ToPoints(Unit.Millimetre) - 72) < 1e-3 && Math.Abs(2.54f.ToPoints(Unit.Centimetre) - 72) < 1e-3);
        T.Throws<FormatException>("bad colour string", () => Color.FromHex("nope!"));
    }

    // ---------------------------------------------------------------------------------------------- independence
    static void Independence()
    {
        var refs = typeof(Document).Assembly.GetReferencedAssemblies().Select(a => a.Name!).OrderBy(x => x).ToList();
        var foreign = refs.Where(n => !(n == "mscorlib" || n == "netstandard" || n == "System" || n.StartsWith("System.", StringComparison.Ordinal))).ToList();
        T.Check("the library references only .NET base assemblies (no third-party dependencies)", foreign.Count == 0, "foreign: " + string.Join(", ", foreign));
        Console.WriteLine("      references: " + string.Join(", ", refs));
    }

    // ---------------------------------------------------------------------------------------------- performance (guards against accidental quadratic behaviour)
    static void Timed(string name, double maxSeconds, Func<Document> make)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); var d = make(); var bytes = d.GeneratePdf(); sw.Stop();
        T.Check($"{name}: {d.PageCount} pages, {bytes.Length / 1024} KB in {sw.Elapsed.TotalSeconds:0.00}s", sw.Elapsed.TotalSeconds < maxSeconds, $"limit {maxSeconds}s");
    }
    static void Performance()
    {
        var text = string.Join(" ", Enumerable.Range(0, 200_000).Select(i => "word" + (i % 977)));
        Timed("perf: one text block of 200,000 words", 15, () => Document.Create(c => c.Page(p => p.Content().Text(text))));
        Timed("perf: table of 4,000 rows x 4 columns", 15, () => Document.Create(c => c.Page(p => p.Content().Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); });
            t.Header(h => { for (int i = 0; i < 4; i++) h.Cell().Text("H" + i); });
            for (int r = 0; r < 4000; r++) for (int k = 0; k < 4; k++) t.Cell().Padding(2).Text($"r{r}c{k}");
        }))));
        Timed("perf: column of 20,000 items", 15, () => Document.Create(c => c.Page(p => p.Content().Column(col => { for (int i = 0; i < 20000; i++) col.Item().Text("Item " + i); }))));
        Timed("perf: 300 pages with page numbers (two-pass)", 15, () => Document.Create(c => c.Page(p =>
        {
            p.Footer().AlignCenter().Text(t => { t.CurrentPageNumber(); t.Span("/"); t.TotalPages(); });
            p.Content().Column(col => { for (int i = 0; i < 300; i++) { col.Item().Text("Page " + i); col.Item().PageBreak(); } });
        })));
    }

    // ---------------------------------------------------------------------------------------------- more layout cases
    static void Layout2()
    {
        var png = File.ReadAllBytes(Path.Combine(T.Assets, "rgba.png"));
        var d = Document.Create(c => c.Page(p =>
        {
            p.Size(300, 420); p.Margin(15); p.DefaultTextStyle(x => x.FontSize(10));
            p.Content().Column(col =>
            {
                col.Spacing(6);
                col.Item().Row(r => { r.Spacing(5); r.AutoItem().Text("auto"); r.RelativeItem().Text("relative one"); r.ConstantItem(50).Text("const 50 wide, long words wrap: Supercalifragilistic"); r.RelativeItem(2).AlignRight().Text("relative two (double)"); });
                col.Item().Border(1).Padding(4).Column(inner => { inner.Item().Text("nested column in a bordered box"); inner.Item().Row(rr => { rr.RelativeItem().Text("left"); rr.RelativeItem().AlignCenter().Text("middle"); rr.RelativeItem().AlignRight().Text("right"); }); });
                col.Item().Text("CRLF line one\r\nCRLF line two\r\n\r\nafter blank");
                col.Item().Height(60).Background(Colors.Grey.Lighten3).AlignBottom().AlignRight().Text("bottom right");
                col.Item().Height(40).Background(Colors.Grey.Lighten3).AlignMiddle().AlignCenter().Text("centered");
                col.Item().Table(t => { t.ColumnsDefinition(cd => { cd.ConstantColumn(40); cd.RelativeColumn(); }); t.Cell().Image(png).FitArea(); t.Cell().AlignMiddle().Text("image inside a table cell"); });
                col.Item().Width(100).Text("MaxWidth/Width: this text is wrapped inside a 100pt wide container");
                col.Item().MinHeight(30).Background(Colors.Yellow.Lighten4).Text("MinHeight 30");
                col.Item().Padding(5).Background(Colors.Blue.Lighten4).Padding(5).Text("double padding");
                col.Item().DefaultTextStyle(x => x.Bold().FontColor(Colors.Red.Darken2)).Text("inherited bold red style");
                col.Item().Component(new Badge("component"));
                col.Item().Text("Tall image below does not fit on this page: it must move to the next page whole.");
                col.Item().Width(120).Image(png);
            });
        }));
        d.GeneratePdf(T.P("layout2.pdf")); T.Check("assorted layout document builds", d.PageCount >= 1);
        T.Throws<LayoutException>("table row taller than a page reports an error", () => OnePage(200, 100, c => c.Table(t => { t.ColumnsDefinition(cd => cd.RelativeColumn()); t.Cell().Height(500).Text("x"); })).GeneratePdf(), "fit");
        var tall = Document.Create(c => c.Page(p => { p.Size(200, 100); p.Margin(0); p.Content().Column(col => { col.Item().Height(60).Background(Colors.Red.Lighten3); col.Item().Image(File.ReadAllBytes(Path.Combine(T.Assets, "rgb.png"))).FitWidth(); }); }));
        T.Throws<LayoutException>("fit-width image larger than any page", () => tall.GeneratePdf());
        var twice = Document.Create(c => c.Page(p => p.Content().Text("x"))); twice.GeneratePdf(); var a = twice.PageCount; twice.GeneratePdf(); T.Check("a document can be generated repeatedly", a == 1 && twice.PageCount == 1);
        var par = new System.Collections.Concurrent.ConcurrentBag<int>();
        System.Threading.Tasks.Parallel.For(0, 16, i => par.Add(Document.Create(c => c.Page(p => p.Content().Column(col => { for (int k = 0; k < 200; k++) col.Item().Text("parallel " + i + " line " + k); }))).GeneratePdf().Length));
        T.Check("documents can be generated on several threads at once", par.Count == 16);
    }
    sealed class Badge : IComponent { readonly string _t; public Badge(string t) { _t = t; } public void Compose(IContainer c) => c.Background(Colors.Green.Lighten4).PaddingHorizontal(6).PaddingVertical(2).Text("[" + _t + "]").Bold(); }
}
