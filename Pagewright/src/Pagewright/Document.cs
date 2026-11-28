using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Pagewright.Fonts;
using Pagewright.Images;
using Pagewright.Infrastructure;
using Pagewright.Layout;

namespace Pagewright
{
    public sealed class DocumentMetadata
    {
        public string? Title, Author, Subject, Keywords;
        public string Creator = "Pagewright", Producer = "Pagewright";
        public DateTime CreationDate = DateTime.UtcNow, ModifiedDate = DateTime.UtcNow;
        /// <summary>Document language such as "en-US" (helps screen readers).</summary>
        public string? Language;
        /// <summary>Compress page content and images. On by default.</summary>
        public bool Compress = true;
    }

    public interface IDocumentContainer { void Page(Action<PageDescriptor> handler); }

    /// <summary>Everything about one kind of page: size, margins, header, content, footer.</summary>
    public sealed class PageDescriptor
    {
        internal PageSize PageSz = PageSizes.A4;
        internal float ML = 36, MT = 36, MR = 36, MB = 36;
        internal Color? PageBg; internal TextStyle Style = TextStyle.Empty;
        internal readonly Container HeaderBox = new Container(), ContentBox = new Container(), FooterBox = new Container(), BackgroundBox = new Container(), ForegroundBox = new Container();
        internal readonly List<Action<DrawingCanvas, Size>> Watermarks = new List<Action<DrawingCanvas, Size>>();

        public void Size(PageSize size) { PageSz = size; }
        public void Size(float width, float height, Unit unit = Unit.Point) { PageSz = new PageSize(width, height, unit); }
        public void Margin(float value, Unit unit = Unit.Point) { ML = MT = MR = MB = value.ToPoints(unit); }
        public void MarginHorizontal(float value, Unit unit = Unit.Point) { ML = MR = value.ToPoints(unit); }
        public void MarginVertical(float value, Unit unit = Unit.Point) { MT = MB = value.ToPoints(unit); }
        public void MarginLeft(float value, Unit unit = Unit.Point) { ML = value.ToPoints(unit); }
        public void MarginRight(float value, Unit unit = Unit.Point) { MR = value.ToPoints(unit); }
        public void MarginTop(float value, Unit unit = Unit.Point) { MT = value.ToPoints(unit); }
        public void MarginBottom(float value, Unit unit = Unit.Point) { MB = value.ToPoints(unit); }
        /// <summary>Background colour of the whole page.</summary>
        public void PageColor(Color color) { PageBg = color; }
        public void DefaultTextStyle(Func<TextStyle, TextStyle> f) { Style = f(Style); }
        public void DefaultTextStyle(TextStyle style) { Style = Style.Merge(style); }
        /// <summary>Shown at the top of every page, inside the margins.</summary>
        public IContainer Header() => HeaderBox;
        /// <summary>The main content. It flows over as many pages as needed.</summary>
        public IContainer Content() => ContentBox;
        public IContainer Footer() => FooterBox;
        /// <summary>Drawn behind everything, covering the whole page (margins included).</summary>
        public IContainer Background() => BackgroundBox;
        /// <summary>Drawn in front of everything, covering the whole page.</summary>
        public IContainer Foreground() => ForegroundBox;
        /// <summary>Large diagonal text over every page of this kind, e.g. "DRAFT".</summary>
        public void Watermark(string text, float fontSize = 96, float angle = -45, Color? color = null, string fontFamily = "Helvetica", bool bold = true)
        {
            var col = color ?? Colors.Grey.Medium.WithOpacity(0.28f);
            Watermarks.Add((c, s) =>
            {
                var st = TextStyle.Default.FontFamily(fontFamily).FontSize(fontSize).Bold(bold).FontColor(col);
                float w = c.MeasureText(text, st);
                c.Save(); c.Translate(s.Width / 2, s.Height / 2); c.Rotate(angle);
                c.DrawText(text, -w / 2, fontSize * 0.35f, st); c.Restore();
            });
        }
    }

    /// <summary>A PDF document described with the fluent API.</summary>
    public sealed class Document
    {
        readonly Action<IDocumentContainer> _compose;
        DocumentMetadata _meta = new DocumentMetadata();
        PdfSecurity? _security;

        Document(Action<IDocumentContainer> compose) { _compose = compose; }
        public static Document Create(Action<IDocumentContainer> compose) => new Document(compose ?? throw new ArgumentNullException(nameof(compose)));

        public Document WithMetadata(DocumentMetadata metadata) { _meta = metadata ?? throw new ArgumentNullException(nameof(metadata)); return this; }
        public Document WithTitle(string title) { _meta.Title = title; return this; }
        /// <summary>Requires a password to open the file (AES-128). The owner password controls the permissions.</summary>
        public Document WithPassword(string userPassword, string? ownerPassword = null, PdfPermissions allow = PdfPermissions.All)
        {
            _security = new PdfSecurity(userPassword, ownerPassword ?? userPassword + "-owner-" + Guid.NewGuid().ToString("N"), allow); return this;
        }

        /// <summary>Number of pages of the last generated PDF.</summary>
        public int PageCount { get; private set; }

        public byte[] GeneratePdf()
        {
            var r = DocumentRenderer.Render(_compose);
            PageCount = r.Pages.Count;
            return DocumentWriter.Write(r.Pages, _meta, _security);
        }
        public void GeneratePdf(Stream stream) { var b = GeneratePdf(); stream.Write(b, 0, b.Length); }
        public void GeneratePdf(string path) { File.WriteAllBytes(path, GeneratePdf()); }
    }

    // ------------------------------------------------------------------------------------------------------------ renderer
    internal sealed class DocumentContainer : IDocumentContainer
    {
        public readonly List<PageDescriptor> Pages = new List<PageDescriptor>();
        public void Page(Action<PageDescriptor> handler) { var d = new PageDescriptor(); handler(d); Pages.Add(d); }
    }

    internal sealed class RenderResult { public List<PageCanvas> Pages = new List<PageCanvas>(); }

    internal static class DocumentRenderer
    {
        const int MaxPages = 20000;

        public static RenderResult Render(Action<IDocumentContainer> compose)
        {
            int total = 1; var prevSections = new Dictionary<string, int>(); var images = new ImageCatalog();
            RenderResult res = null!;
            for (int pass = 1; pass <= 5; pass++)
            {
                var ctx = new RenderContext { Fonts = new FontCatalog(), Images = images, TotalPages = total, PreviousSectionPages = prevSections };
                var dc = new DocumentContainer(); compose(dc);
                if (dc.Pages.Count == 0) throw new LayoutException("The document has no pages. Call container.Page(...) at least once.");
                res = new RenderResult();
                foreach (var pd in dc.Pages) LayoutPages(pd, ctx, res.Pages);
                if (!ctx.UsesDynamicContent) break;
                bool stable = pass > 1 && res.Pages.Count == total && ctx.SectionPages.Count == prevSections.Count && ctx.SectionPages.All(kv => prevSections.TryGetValue(kv.Key, out var v) && v == kv.Value);
                total = res.Pages.Count; prevSections = ctx.SectionPages;
                if (stable) break;
            }
            return res;
        }

        static void LayoutPages(PageDescriptor d, RenderContext ctx, List<PageCanvas> pages)
        {
            float W = d.PageSz.Width, H = d.PageSz.Height, aw = W - d.ML - d.MR, ah = H - d.MT - d.MB;
            if (aw <= 1 || ah <= 1) throw new LayoutException("The margins are larger than the page.");
            var style = TextStyle.Empty.Merge(d.Style);
            Element header = d.HeaderBox.Get(), content = d.ContentBox.Get(), footer = d.FooterBox.Get(), bg = d.BackgroundBox.Get(), fg = d.ForegroundBox.Get();
            foreach (var e in new[] { header, content, footer, bg, fg }) e.Bind(ctx, style);
            int stuck = 0;
            while (true)
            {
                if (pages.Count >= MaxPages) throw new LayoutException("The document would have more than " + MaxPages + " pages. Check for content that cannot be split.");
                var canvas = new PageCanvas(W, H, pages.Count); pages.Add(canvas); ctx.Canvas = canvas; ctx.PageNumber = pages.Count;
                if (d.PageBg.HasValue) canvas.FillRect(0, 0, W, H, d.PageBg.Value);

                void DrawFull(Element e)
                {
                    e.ResetState(); var p = e.Measure(new Size(W, H));
                    if (!p.IsWrap) e.Draw(new Size(W, H));
                }
                DrawFull(bg);

                header.ResetState(); footer.ResetState();
                var hp = header.Measure(new Size(aw, ah)); var fp = footer.Measure(new Size(aw, ah));
                if (hp.IsWrap) throw new LayoutException("The page header is taller than the page.");
                if (fp.IsWrap) throw new LayoutException("The page footer is taller than the page.");
                float hh = hp.Height, fh = fp.Height, ch = ah - hh - fh;
                if (ch <= 1) throw new LayoutException("The header and footer leave no room for content.");
                canvas.Save(); canvas.Translate(d.ML, d.MT); header.Draw(new Size(aw, hh)); canvas.Restore();
                canvas.Save(); canvas.Translate(d.ML, d.MT + ah - fh); footer.Draw(new Size(aw, fh)); canvas.Restore();

                var cp = content.Measure(new Size(aw, ch));
                if (cp.IsWrap)
                    throw new LayoutException($"An element does not fit on a page: the space available for content is {aw:0.#} x {ch:0.#} pt and the element cannot be split. Make it smaller, allow it to split (avoid ShowEntire / fixed heights) or use a larger page.");
                canvas.Save(); canvas.Translate(d.ML, d.MT + hh); content.Draw(new Size(aw, ch)); canvas.Restore();
                foreach (var w in d.Watermarks) { canvas.Save(); w(new DrawingCanvas(ctx), new Size(W, H)); canvas.Restore(); }
                DrawFull(fg);
                if (cp.IsFull) break;
                stuck = cp.Height < MathF2.Eps ? stuck + 1 : 0;
                if (stuck >= 3) throw new LayoutException("The layout cannot make progress: an element keeps asking for a new page without taking any space.");
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------ PDF assembly
    internal static class DocumentWriter
    {
        sealed class OutlineNode { public string Title = ""; public Destination Dest = null!; public int Level; public List<OutlineNode> Kids = new List<OutlineNode>(); public PdfRef Ref = null!; }

        static string PdfDate(DateTime d) => "D:" + d.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z";

        public static byte[] Write(List<PageCanvas> pages, DocumentMetadata meta, PdfSecurity? security)
        {
            var file = new PdfFile(); var catalogRef = file.Reserve(); var pagesRef = file.Reserve(); var infoRef = file.Reserve();
            var fileId = new byte[16]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(fileId);

            // fonts and images used anywhere
            var fontRefs = new Dictionary<PdfFont, PdfRef>(); var imageRefs = new Dictionary<ImageResource, PdfRef>();
            foreach (var pg in pages)
            {
                foreach (var f in pg.Fonts) if (!fontRefs.ContainsKey(f)) { var r = file.Reserve(); fontRefs[f] = r; f.Write(file, r); }
                foreach (var im in pg.Images) if (!imageRefs.ContainsKey(im)) imageRefs[im] = im.Write(file);
            }
            var pageRefs = pages.Select(_ => file.Reserve()).ToList();

            // destinations by name
            var dests = new Dictionary<string, Destination>();
            foreach (var pg in pages) foreach (var ds in pg.Destinations) if (ds.Name.Length > 0 && !dests.ContainsKey(ds.Name)) dests[ds.Name] = ds;
            PdfArr DestArray(Destination ds) => new PdfArr(pageRefs[ds.Page], new PdfName("XYZ"), new PdfNum(0), new PdfNum(pages[ds.Page].Height - ds.Y), new PdfNull());

            for (int i = 0; i < pages.Count; i++)
            {
                var pg = pages[i]; var content = new PdfStream(pg.Content, meta.Compress); var contentRef = file.Add(content);
                var res = new PdfDict();
                if (pg.Fonts.Count > 0) { var fd = new PdfDict(); foreach (var f in pg.Fonts) fd.Set(f.ResourceName, fontRefs[f]); res.Set("Font", fd); }
                if (pg.Images.Count > 0) { var xd = new PdfDict(); foreach (var im in pg.Images) xd.Set(im.ResourceName, imageRefs[im]); res.Set("XObject", xd); }
                if (pg.OpacityCount > 0)
                {
                    var gd = new PdfDict(); for (int k = 0; k < pg.OpacityCount; k++) gd.Set("GS" + (k + 1), new PdfDict().Name("Type", "ExtGState").Num("ca", pg.Opacities[k]).Num("CA", pg.Opacities[k]));
                    res.Set("ExtGState", gd);
                }
                var page = new PdfDict().Name("Type", "Page").Set("Parent", pagesRef).Set("MediaBox", PdfArr.Of(0, 0, pg.Width, pg.Height)).Set("Resources", res).Set("Contents", contentRef);
                var annots = new PdfArr();
                foreach (var l in pg.Links)
                {
                    var a = new PdfDict().Name("Type", "Annot").Name("Subtype", "Link").Set("Rect", PdfArr.Of(l.X, pg.Height - (l.Y + l.H), l.X + l.W, pg.Height - l.Y)).Set("Border", PdfArr.Of(0, 0, 0));
                    if (l.Target is UriTarget u) a.Set("A", new PdfDict().Name("S", "URI").Set("URI", new PdfString(Encoding.ASCII.GetBytes(AsciiUri(u.Uri)))));
                    else if (l.Target is SectionTarget st && dests.TryGetValue(st.Name, out var ds)) a.Set("Dest", DestArray(ds));
                    else continue;
                    annots.Add(file.Add(a));
                }
                if (annots.Items.Count > 0) page.Set("Annots", annots);
                file.Set(pageRefs[i], page);
            }
            file.Set(pagesRef, new PdfDict().Name("Type", "Pages").Set("Kids", new PdfArr(pageRefs.Cast<PdfObj>().ToArray())).Int("Count", pages.Count));

            var catalog = new PdfDict().Name("Type", "Catalog").Set("Pages", pagesRef);
            if (!string.IsNullOrEmpty(meta.Language)) catalog.Set("Lang", new PdfString(Encoding.ASCII.GetBytes(meta.Language!)));
            var marks = pages.SelectMany(p => p.Destinations).Where(d => d.BookmarkTitle != null).ToList();
            if (marks.Count > 0)
            {
                var root = new OutlineNode { Level = -1 }; var stack = new Stack<OutlineNode>(); stack.Push(root);
                foreach (var m in marks)
                {
                    int level = Math.Min(Math.Max(0, m.Level), stack.Count - 1);
                    while (stack.Peek().Level >= level && stack.Count > 1) stack.Pop();
                    var node = new OutlineNode { Title = m.BookmarkTitle!, Dest = m, Level = level }; stack.Peek().Kids.Add(node); stack.Push(node);
                }
                var outlinesRef = file.Reserve();
                void Assign(OutlineNode n) { foreach (var k in n.Kids) { k.Ref = file.Reserve(); Assign(k); } }
                Assign(root);
                int Count(OutlineNode n) => n.Kids.Sum(k => 1 + Count(k));
                void Emit(OutlineNode n, PdfRef parent)
                {
                    for (int i = 0; i < n.Kids.Count; i++)
                    {
                        var k = n.Kids[i]; var d = new PdfDict().Set("Title", PdfString.FromText(k.Title)).Set("Parent", parent).Set("Dest", DestArray(k.Dest));
                        if (i > 0) d.Set("Prev", n.Kids[i - 1].Ref); if (i < n.Kids.Count - 1) d.Set("Next", n.Kids[i + 1].Ref);
                        if (k.Kids.Count > 0) { d.Set("First", k.Kids[0].Ref).Set("Last", k.Kids[k.Kids.Count - 1].Ref).Int("Count", Count(k)); }
                        file.Set(k.Ref, d); Emit(k, k.Ref);
                    }
                }
                Emit(root, outlinesRef);
                file.Set(outlinesRef, new PdfDict().Name("Type", "Outlines").Set("First", root.Kids[0].Ref).Set("Last", root.Kids[root.Kids.Count - 1].Ref).Int("Count", Count(root)));
                catalog.Set("Outlines", outlinesRef).Name("PageMode", "UseOutlines");
            }
            file.Set(catalogRef, catalog);

            var info = new PdfDict();
            void Put(string k, string? v) { if (!string.IsNullOrEmpty(v)) info.Set(k, PdfString.FromText(v!)); }
            Put("Title", meta.Title); Put("Author", meta.Author); Put("Subject", meta.Subject); Put("Keywords", meta.Keywords); Put("Creator", meta.Creator); Put("Producer", meta.Producer);
            info.Set("CreationDate", new PdfString(Encoding.ASCII.GetBytes(PdfDate(meta.CreationDate)))).Set("ModDate", new PdfString(Encoding.ASCII.GetBytes(PdfDate(meta.ModifiedDate))));
            file.Set(infoRef, info);

            IPdfEncryptor? enc = null; PdfRef? encRef = null; string version = "1.7";
            if (security != null)
            {
                var (dict, encryptor) = security.Build(fileId);
                encRef = file.Add(dict); file.MarkUnencrypted(encRef); enc = encryptor;
            }
            return file.Save(catalogRef, infoRef, encRef, fileId, enc, version);
        }

        static string AsciiUri(string uri)
        {
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(uri)) { if (b > 32 && b < 127) sb.Append((char)b); else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture)); }
            return sb.ToString();
        }
    }
}
