using System;
using System.IO;
using Pagewright;

// Generates example PDFs into the folder given as the first argument (default: ./out).
var outDir = args.Length > 0 ? args[0] : "out";
Directory.CreateDirectory(outDir);

Invoice().GeneratePdf(Path.Combine(outDir, "invoice.pdf"));
Console.WriteLine("invoice.pdf written");

var wpfInvoice = Pagewright.WpfDemo.InvoiceDocument.Create("Ahmed Hassan", "2026-0042", new[]
{
    new Pagewright.WpfDemo.LineItem { Description = "Design review", Quantity = 4, UnitPrice = 120 },
    new Pagewright.WpfDemo.LineItem { Description = "Implementation of the export module", Quantity = 12, UnitPrice = 95.5m },
}, draft: true).WithPassword("demo");
wpfInvoice.GeneratePdf(Path.Combine(outDir, "wpf_invoice_encrypted.pdf"));
Console.WriteLine("wpf_invoice_encrypted.pdf written (password: demo)");

static Document Invoice() => Document.Create(container =>
{
    container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(2, Unit.Centimetre);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text("INVOICE").FontSize(26).Bold().FontColor(Colors.Indigo.Darken1);
                col.Item().Text("No. 2026-0042").FontColor(Colors.Grey.Darken1);
            });
            row.ConstantItem(150).AlignRight().Column(col =>
            {
                col.Item().Text("Pagewright Studio").Bold();
                col.Item().Text("12 Example Street");
                col.Item().Text("Cairo, Egypt");
            });
        });

        page.Content().PaddingVertical(20).Column(col =>
        {
            col.Spacing(12);
            col.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
            col.Item().Row(r =>
            {
                r.RelativeItem().Column(c => { c.Item().Text("Bill to").Bold(); c.Item().Text("Ahmed Hassan"); c.Item().Text("45 Nile Road, Giza"); });
                r.RelativeItem().Column(c => { c.Item().Text("Date").Bold(); c.Item().Text("10 October 2026"); c.Item().Text("Due").Bold(); c.Item().Text("10 November 2026"); });
            });

            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c => { c.ConstantColumn(28); c.RelativeColumn(4); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
                table.Header(h =>
                {
                    foreach (var t in new[] { "#", "Description", "Qty", "Price", "Total" })
                        h.Cell().Background(Colors.Indigo.Darken1).Padding(5).Text(t).Bold().FontColor(Colors.White);
                });
                for (int i = 1; i <= 40; i++)
                {
                    var bg = i % 2 == 0 ? Colors.Grey.Lighten5 : Colors.White;
                    table.Cell().Background(bg).Padding(5).Text(i.ToString());
                    table.Cell().Background(bg).Padding(5).Text($"Consulting, design review and implementation of module {i}");
                    table.Cell().Background(bg).Padding(5).Text((i % 3 + 1).ToString());
                    table.Cell().Background(bg).Padding(5).Text($"{40 + i * 3:0.00}");
                    table.Cell().Background(bg).Padding(5).AlignRight().Text($"{(i % 3 + 1) * (40 + i * 3):0.00}");
                }
            });

            col.Item().AlignRight().Text(t => { t.Span("Total due: ").FontSize(12); t.Span("USD 9,430.00").Bold().FontSize(14).FontColor(Colors.Indigo.Darken2); });
            col.Item().Text(t =>
            {
                t.Span("Thank you for your business. Questions? Visit ");
                t.Hyperlink("our website", "https://example.com").FontColor(Colors.Blue.Darken1).Underline();
                t.Span(". Kerning check: AVATAR To Wa. Café, naïve, façade, 100% €5.");
            });
        });

        page.Footer().AlignCenter().Text(t =>
        {
            t.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Grey.Darken1));
            t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages();
        });
    });
}).WithTitle("Invoice 2026-0042");
