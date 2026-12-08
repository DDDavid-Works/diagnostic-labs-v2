using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using DiagnosticLabs.Application.Reports;
using DiagnosticLabs.Wpf.Services;

namespace DiagnosticLabs.Wpf.Printing;

/// <summary>
/// Lays the Refunds Report out on landscape US Letter pages (1056 x 816 pixels), like the Sales Report: the letterhead and a yellow title bar with what
/// the report was run for, then a row per refund (date, refund number, registration, patient, the tests given back, the reason and the amount) and the
/// total under the table. Long reports continue on further pages (the header row is repeated). Every cell is one line: a long value is set smaller and
/// then cut off. Everything on the page comes from <see cref="RefundsReportData"/>, which is worked out and tested in the Application layer.
/// </summary>
public static class RefundsReportDocumentBuilder
{
    public const double PageWidth = 1056;
    public const double PageHeight = 816;

    private const double Margin = 40;
    private const double HeaderHeight = 26;
    private const double RowHeight = 18;
    private const double TotalHeight = 26;
    private const double Size = 11.5;
    private const double Bottom = PageHeight - 46;

    /// <summary>Where the title bar starts on the first page: under the logo (92 x 100 at the top) and the company details.</summary>
    private const double HeadingBottom = 142;

    private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(200, 200, 200));

    private sealed record Column(string Header, double Width, bool IsMoney = false);

    // The columns add up to the width between the margins (976).
    private static readonly Column[] Columns =
    [
        new("DATE", 78),
        new("REFUND NO", 84),
        new("REGISTRATION", 150),
        new("PATIENT", 176),
        new("TESTS REFUNDED", 220),
        new("REASON", 184),
        new("AMOUNT", 84, IsMoney: true),
    ];

    private sealed record PageSpec(int FirstRow, int RowCount, bool HasTotal, bool First);

    public static FixedDocument Build(RefundsReportData report)
    {
        var specs = Plan(report);
        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);

        for (var i = 0; i < specs.Count; i++)
        {
            var canvas = new Canvas { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
            Draw(canvas, report, specs[i], i + 1, specs.Count);

            var page = new FixedPage { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
            page.Children.Add(canvas);
            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            document.Pages.Add(content);
        }

        return document;
    }

    /// <summary>How many pages the report takes (for the harness and tests of the layout).</summary>
    internal static int PageCount(RefundsReportData report) => Plan(report).Count;

    // ---------------------------------------------------------------- pagination

    private static double TableTop(bool first) => first ? HeadingBottom + 21.4 + 14 + 17 + 14 : 100;

    private static IReadOnlyList<PageSpec> Plan(RefundsReportData report)
    {
        var specs = new List<PageSpec>();
        var row = 0;
        while (true)
        {
            var first = specs.Count == 0;
            var available = Bottom - TableTop(first) - HeaderHeight;
            var capacity = (int)Math.Floor(available / RowHeight);
            var remaining = report.Rows.Count - row;

            if ((remaining * RowHeight) + TotalHeight <= available)
            {
                specs.Add(new PageSpec(row, remaining, true, first));
                return specs;
            }

            if (remaining <= capacity)
            {
                // The rows fit but the total does not: the total gets a page of its own rather than being split from the rows.
                specs.Add(new PageSpec(row, remaining, false, first));
                specs.Add(new PageSpec(report.Rows.Count, 0, true, false));
                return specs;
            }

            specs.Add(new PageSpec(row, capacity, false, first));
            row += capacity;
        }
    }

    // ---------------------------------------------------------------- drawing

    private static void Draw(Canvas canvas, RefundsReportData report, PageSpec page, int number, int pages)
    {
        DrawHeading(canvas, report, page.First);

        var top = TableTop(page.First);
        var left = Margin;
        var right = PageWidth - Margin;
        var rows = report.Rows.Skip(page.FirstRow).Take(page.RowCount).ToList();
        var bodyTop = top + HeaderHeight;
        var bodyBottom = bodyTop + (rows.Count * RowHeight);
        var tableBottom = page.HasTotal ? bodyBottom + TotalHeight : bodyBottom;

        PageDrawing.PutRect(canvas, left, top, right - left, tableBottom - top, null, Brushes.Black, 1.33);
        PageDrawing.PutRule(canvas, left, bodyTop, right - left);

        var x = left;
        foreach (var column in Columns)
        {
            if (x > left)
                PageDrawing.PutVerticalRule(canvas, x, top, (column.IsMoney ? tableBottom : bodyBottom) - top, column.IsMoney ? 1.33 : 0.75);
            PageDrawing.PutText(canvas, column.Header, x + 4, top + 17, 9.5, bold: true, width: column.Width - 8,
                alignment: column.IsMoney ? TextAlignment.Right : TextAlignment.Left);
            x += column.Width;
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var baseline = bodyTop + (r * RowHeight) + 13;
            if (r > 0)
                PageDrawing.PutRect(canvas, left + 1, bodyTop + (r * RowHeight), right - left - 2, 0.5, Faint, null, 0);

            string[] values =
            [
                row.RefundDate.ToString("MMM d, yyyy", CultureInfo.CurrentCulture),
                row.Number,
                row.RegistrationCode,
                row.PatientName.ToUpperInvariant(),
                string.Join(", ", row.Tests),
                row.Reason,
            ];
            x = left;
            for (var c = 0; c < values.Length; c++)
            {
                PageDrawing.PutFit(canvas, values[c], x + 4, baseline, Columns[c].Width - 8, Size);
                x += Columns[c].Width;
            }

            PageDrawing.PutText(canvas, Money(row.Amount), x + 4, baseline, Size, bold: false, width: Columns[^1].Width - 8, alignment: TextAlignment.Right);
        }

        if (page.HasTotal)
        {
            // The total row sits right under the last row: the column lines end on its top line (only the amount's line goes on through it).
            var baseline = bodyBottom + 18;
            var amountLeft = right - Columns[^1].Width;
            PageDrawing.PutRule(canvas, left, bodyBottom, right - left);
            PageDrawing.PutText(canvas, $"TOTAL REFUNDS ({report.Rows.Count.ToString("N0", CultureInfo.InvariantCulture)}):", left + 6, baseline, 12.5, bold: true,
                width: amountLeft - left - 14, alignment: TextAlignment.Right);
            PageDrawing.PutText(canvas, Money(report.Total), amountLeft + 4, baseline, 12.5, bold: true, width: Columns[^1].Width - 8, alignment: TextAlignment.Right);
        }

        PageDrawing.PutText(canvas, $"Page {number} of {pages}", left, PageHeight - 22, 10, bold: false, width: right - left, alignment: TextAlignment.Right);
    }

    private static void DrawHeading(Canvas canvas, RefundsReportData report, bool full)
    {
        var width = PageWidth - (2 * Margin);
        var yellow = new SolidColorBrush(Color.FromRgb(225, 225, 0));

        if (!full)
        {
            PageDrawing.PutText(canvas, report.Letterhead.CompanyName, Margin, 44, 14, bold: true, width: width, alignment: TextAlignment.Center);
            PageDrawing.PutRect(canvas, Margin, 54, width, 21.4, yellow, Brushes.Black, 1.4);
            PageDrawing.PutText(canvas, "REFUNDS REPORT", Margin, 69.5, Size + 1, bold: true, width: width, alignment: TextAlignment.Center);
            return;
        }

        // The logo on the left and the company details left-aligned beside it, as on the Sales Report.
        const double TextLeft = 150.6;
        if (ImageLoader.FromBytes(report.Letterhead.Logo) is { } logo)
        {
            var image = new Image { Source = logo, Width = 92, Height = 100, Stretch = Stretch.Uniform };
            Canvas.SetLeft(image, Margin);
            Canvas.SetTop(image, 32);
            canvas.Children.Add(image);
        }

        PageDrawing.PutText(canvas, report.Letterhead.CompanyName, TextLeft, 46, 18, bold: true);
        var y = 68.0;
        foreach (var line in new[] { report.Letterhead.SubCompanyName, report.Letterhead.Address, report.Letterhead.ContactNumbers, report.Letterhead.Email })
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            PageDrawing.PutText(canvas, line, TextLeft, y, Size, bold: line == report.Letterhead.SubCompanyName);
            y += 17;
        }

        y = HeadingBottom;
        PageDrawing.PutRect(canvas, Margin, y, width, 21.4, yellow, Brushes.Black, 1.4);
        PageDrawing.PutText(canvas, "REFUNDS REPORT", Margin, y + 15.5, Size + 1.5, bold: true, width: width, alignment: TextAlignment.Center);
        y += 21.4 + 14;

        // What the report was run for, on one line.
        void Parameter(string label, string value, double x)
        {
            PageDrawing.PutText(canvas, label, x, y, Size, bold: true);
            PageDrawing.PutFit(canvas, value, x + 72, y, 240, Size);
        }

        Parameter("DATES:", DatesText(report), Margin);
        Parameter("COMPANY:", report.CompanyName?.ToUpperInvariant() ?? "ALL COMPANIES", Margin + 340);
        Parameter("BATCH:", report.Batch?.ToUpperInvariant() ?? "ALL BATCHES", Margin + 680);
    }

    private static string DatesText(RefundsReportData report)
    {
        string Day(DateOnly d) => d.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture).ToUpperInvariant();
        return report.From == report.To ? Day(report.From) : $"{Day(report.From)} - {Day(report.To)}";
    }

    /// <summary>Every amount prints with two decimals and a comma between thousands (12,345.60), whatever the PC's regional settings are.</summary>
    private static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);
}
