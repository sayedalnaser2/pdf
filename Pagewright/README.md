# Pagewright

A PDF generation library for .NET with a fluent layout API, written from scratch.
**No NuGet packages, no native code, no other PDF library.** The whole thing is one 260 KB `Pagewright.dll`
that only uses the .NET base class library. The code is yours: see [Ownership](#ownership).

```csharp
using Pagewright;

Document.Create(container =>
{
    container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(2, Unit.Centimetre);
        page.DefaultTextStyle(x => x.FontSize(11));

        page.Header().Text("Quarterly report").FontSize(24).Bold().FontColor(Colors.Indigo.Darken2);

        page.Content().PaddingVertical(12).Column(col =>
        {
            col.Spacing(8);
            col.Item().Text("Revenue grew 12% ...").Justify();
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c => { c.RelativeColumn(3); c.RelativeColumn(); });
                table.Header(h => { h.Cell().Text("Region").Bold(); h.Cell().Text("Sales").Bold(); });
                table.Cell().Text("North"); table.Cell().AlignRight().Text("1,240");
                table.Cell().Text("South"); table.Cell().AlignRight().Text("980");
            });
        });

        page.Footer().AlignCenter().Text(t => { t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages(); });
    });
})
.GeneratePdf("report.pdf");
```

## Using it

| You are building | How |
|---|---|
| **WPF / WinForms / console / ASP.NET** | Add a project reference to `src/Pagewright/Pagewright.csproj`, or reference the prebuilt `Pagewright.dll`. |
| **.NET Framework 4.6.1+** (old WPF apps) | Use the `netstandard2.0` build (`bin/Release/netstandard2.0/Pagewright.dll`). |
| **.NET 6/7/8+** | Use the `net8.0` build, or the netstandard2.0 one. |
| **NuGet-style** | `dotnet pack src/Pagewright -c Release`, then add the folder with the `.nupkg` as a local package source. |

`GeneratePdf` can take a path, a `Stream`, or return `byte[]`. Generating is CPU work, so in a UI app run it off the UI
thread (`await Task.Run(() => doc.GeneratePdf(path))`). Documents can be generated on several threads at once.
`samples/Pagewright.WpfDemo` is a complete WPF window (invoice editor, password option, watermark option).

## What it can do

**Layout** (every method chains: `container.Padding(10).Background(Colors.Grey.Lighten4).Text("Hi")`)

| | |
|---|---|
| Structure | `Column` (splits across pages), `Row` (constant / relative / auto items), `Table` (relative+constant columns, repeating header and footer, column spans, row spans, explicit cell placement) |
| Boxes | `Padding*`, `Background`, `Border*` + `BorderColor`, `CornerRadius`, `Opacity`, `Rotate`, `Width/Height/Min*/Max*`, `Align*` |
| Page flow | automatic page splitting, `PageBreak`, `ShowEntire`, `EnsureSpace`, per-page `Header` / `Footer` / `Background` / `Foreground`, several page sizes in one document, `Watermark` |
| Text | spans with their own style, bold / italic / underline / strike / superscript / subscript / highlight, letter spacing, line height, left / centre / right / **justify**, wrapping that also breaks over-long words, `ClampLines`, kerning, page number, total pages, page number of a named section |
| Images | JPEG (passed through untouched, incl. progressive and CMYK) and PNG (all colour types, 1-16 bit, palette, transparency, interlaced); `FitWidth` / `FitHeight` / `FitArea` / `Resize` / `FillArea`; each image is stored once |
| Drawing | `Canvas((canvas, size) => ...)`: rectangles (rounded), lines (dashed), ellipses, polygons, text, images, transforms |
| Navigation | `Hyperlink`, `Section` + `SectionLink`, `Bookmark` (PDF outline panel), `PageNumberOfSection` (for a table of contents) |
| Fonts | Helvetica, Times and Courier (all four styles each) built in with real kerning; any **TrueType** font via `FontManager.RegisterFont...` (embedded as a subset, text stays selectable) |
| Security | `WithPassword(user, owner, permissions)`: AES-128 encryption (implemented here, using only .NET's `Aes`) |
| Metadata | title, author, subject, keywords, language, creator, dates |
| Reuse | `IComponent`, `DefaultTextStyle`, plain C# loops and `if`s |

```csharp
// a custom font (TrueType): Unicode text, selectable, and only the used glyphs are embedded
FontManager.RegisterFontFromFile(@"C:\Windows\Fonts\segoeui.ttf");
FontManager.RegisterFontFromFile(@"C:\Windows\Fonts\segoeuib.ttf");           // same family: becomes the bold style
page.DefaultTextStyle(x => x.FontFamily("Segoe UI"));

// or let the library look for an installed font by name
FontManager.TryRegisterSystemFont("Calibri");

// password protection
doc.WithPassword("open-me", ownerPassword: "admin", allow: PdfPermissions.Print | PdfPermissions.Accessibility);
```

Errors are explicit: an element that cannot fit on any page throws `LayoutException` with the size involved,
instead of producing a broken file or looping.

## How it works

```
Fluent API (IContainer extensions)  ->  element tree  ->  measure / draw pagination  ->  PageCanvas (content streams)  ->  PdfFile writer
```

* The layout model is the one QuestPDF popularised: every element can `Measure` how much of the offered space it needs
  (`Wrap` = nothing fits, `Partial`, `Full`) and then `Draw` that part. That is what lets columns, tables and text
  continue on the next page. Documents with "page X of Y" or section page numbers are laid out in extra passes until stable.
* `Infrastructure/` contains the PDF object model, serializer, xref table, Flate (zlib) compression, content-stream
  canvas and AES security handler. `Fonts/` has a TrueType parser and glyph subsetter, and the standard-font data.
  `Images/` has the JPEG header reader and PNG decoder.
* The standard-font width and kerning tables (`Fonts/StandardFontData.g.cs`) are the published Adobe core-font metrics.
  They were extracted once with `tools/gen-font-data.js` (a development-time script, not needed to build or run).

## Tests

```bash
tests/run.sh          # builds, runs the in-process tests, then validates the PDFs with independent tools
```

`tests/Pagewright.Tests` (no test framework needed) writes 36 PDFs and checks 58 things in-process: page counts,
errors, thread safety, performance guards, and that the DLL references only .NET base assemblies.
`tests/validate.py` then opens the PDFs with **poppler and pypdf** (not part of Pagewright) and checks 185 more things:
every file parses without warnings; text extracts in the right order across page splits; each image type decodes to the
right pixel colours; fonts are embedded as subsets with a ToUnicode map; the outline, link targets, metadata and
encryption (user and owner passwords, permissions) are read back correctly; and shapes render in the right colours.
Run the tests against the `netstandard2.0` build with `-p:UseNs2=true`. Both builds pass.

Measured on the test machine: a 200,000-word text block (371 pages) in 0.8 s; a 4,000-row table in 0.15 s.

## Compared with QuestPDF

Pagewright borrows QuestPDF's idea and its API shape, so code reads similarly, but it is a much smaller library and is
**not** a feature-for-feature replacement.

* **Where this is stronger for you:** you own the code and there is no licence to check (QuestPDF's own repository says
  businesses above 1 million USD revenue need a paid licence); no native layer to ship (QuestPDF since 2024.3 uses its own
  native library built on Skia); a single small managed DLL; built-in password encryption, watermark and outline helpers.
* **Where QuestPDF is ahead:** many more elements and options, text shaping for complex scripts, SVG, a live
  previewer, years of real-world testing. See the limits below before choosing Pagewright for a task.

## Limits (read before relying on it)

* **No complex-script shaping or right-to-left layout.** Arabic, Hebrew and Indic text will not be joined or ordered
  correctly yet. Latin, Greek, Cyrillic and other left-to-right scripts that a TrueType font covers work. This is the first
  thing to add if you need Arabic documents (needs a shaping engine and the Unicode bidirectional algorithm).
* The built-in fonts cover Western European text (WinAnsi); other characters print as `?`. Register a TrueType font for more.
* TrueType only (`.ttf`, `.ttc`). OpenType/CFF `.otf` fonts are rejected with a clear message. Kerning comes from the `kern`
  table; GPOS kerning is not applied.
* Images: JPEG and PNG only; EXIF rotation is ignored.
* Not included: SVG, gradients and shadows, hyphenation, PDF/A, tagged (accessible) PDF, forms, digital signatures,
  reading or editing existing PDFs (your PDF web app does that part).
* A table row cannot be split across pages; a cell taller than a page throws `LayoutException`.
* Encryption is AES-128 (PDF 1.6 handler). AES-256 is not implemented.
* Tested here on Linux with .NET 8 (both builds) against poppler and pypdf. The WPF demo is compiled but was not run,
  and the `net8.0`/`netstandard2.0` builds have not been run on Windows or on .NET Framework itself.

## Ownership

You wrote the requirements and this repository holds all the code, so it is yours. No licence file is included on purpose:
add the one you want (or keep it private). Nothing in it is copied from QuestPDF or any other library. The only external
data is the Adobe standard-font metrics described above, which are factual measurements published for exactly this use.
Building needs the .NET SDK; the `netstandard2.0` target also uses Microsoft's reference-assembly package at build time only
(it is not part of the output).
