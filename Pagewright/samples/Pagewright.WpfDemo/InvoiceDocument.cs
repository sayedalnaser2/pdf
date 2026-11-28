using System;
using System.Collections.Generic;
using System.Linq;

namespace Pagewright.WpfDemo
{
    public sealed class LineItem
    {
        public string Description { get; set; } = "";
        public int Quantity { get; set; } = 1;
        public decimal UnitPrice { get; set; }
        public decimal Total => Quantity * UnitPrice;
    }

    /// <summary>Builds the invoice with Pagewright. Nothing here depends on WPF, so the same code works in any .NET app.</summary>
    public static class InvoiceDocument
    {
        public static Document Create(string customer, string number, IReadOnlyList<LineItem> items, bool draft)
        {
            var accent = Colors.Indigo.Darken1;
            return Document.Create(container => container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(10));
                if (draft) page.Watermark("DRAFT");

                page.Header().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text("INVOICE").FontSize(26).Bold().FontColor(accent);
                        col.Item().Text("No. " + number).FontColor(Colors.Grey.Darken1);
                    });
                    row.ConstantItem(160).AlignRight().Text(t => { t.Line("Billed to").Bold(); t.Span(customer); });
                });

                page.Content().PaddingVertical(20).Column(col =>
                {
                    col.Spacing(14);
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c => { c.RelativeColumn(5); c.ConstantColumn(50); c.RelativeColumn(2); c.RelativeColumn(2); });
                        table.Header(h =>
                        {
                            foreach (var title in new[] { "Description", "Qty", "Unit price", "Total" })
                                h.Cell().Background(accent).Padding(5).Text(title).Bold().FontColor(Colors.White);
                        });
                        var n = 0;
                        foreach (var it in items)
                        {
                            var bg = n++ % 2 == 1 ? Colors.Grey.Lighten5 : Colors.White;
                            table.Cell().Background(bg).Padding(5).Text(it.Description);
                            table.Cell().Background(bg).Padding(5).Text(it.Quantity.ToString());
                            table.Cell().Background(bg).Padding(5).AlignRight().Text(it.UnitPrice.ToString("N2"));
                            table.Cell().Background(bg).Padding(5).AlignRight().Text(it.Total.ToString("N2"));
                        }
                    });
                    col.Item().AlignRight().Text(t => { t.Span("Total due: "); t.Span(items.Sum(i => i.Total).ToString("N2")).Bold().FontSize(14).FontColor(accent); });
                });

                page.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Grey.Darken1));
                    t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages();
                });
            })).WithTitle("Invoice " + number);
        }
    }
}
