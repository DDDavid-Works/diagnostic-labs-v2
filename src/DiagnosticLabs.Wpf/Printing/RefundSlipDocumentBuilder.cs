using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using DiagnosticLabs.Application.Refunds;

namespace DiagnosticLabs.Wpf.Printing;

/// <summary>
/// The refund slip, on half a Letter sheet (816 x 528, Statement paper turned sideways) like the compact result forms: the letterhead, the refund and
/// patient block, a yellow REFUND SLIP bar, the refunded tests with their price and what was given back, the total, the reason, and two signature lines
/// (the cashier who gave the refund, and the patient who received it). Every box has a fixed size (the client's rule): more tests than the table holds
/// end in a "and N more" line, and a long reason is cut off at a whole line.
/// </summary>
public static class RefundSlipDocumentBuilder
{
    public const double PageWidth = 816;
    public const double PageHeight = 528;

    private const double Left = 52.7;
    private const double Right = 763.3;
    private const double Size = 12.0;

    /// <summary>How many tests the table lists before it sums up the rest in one line.</summary>
    internal const int MaxRows = 6;

    private const double TableTop = 192.0;
    private const double HeaderHeight = 20.0;
    private const double RowHeight = 17.0;
    private const double PriceWidth = 120.0;
    private const double AmountWidth = 150.0;

    public static FixedDocument Build(RefundSlipData slip)
    {
        var canvas = new Canvas { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
        Draw(canvas, slip);

        var page = new FixedPage { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
        page.Children.Add(canvas);
        var content = new PageContent();
        ((IAddChild)content).AddChild(page);

        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);
        document.Pages.Add(content);
        return document;
    }

    private static void Draw(Canvas canvas, RefundSlipData slip)
    {
        PageDrawing.PutHalfHeader(canvas, slip.Letterhead);

        // The refund and the patient, three rows like the patient block of the forms.
        const double mid = 453.3, valueLeft = 160.0, rightValue = 560.0, gap = 6.0;
        double[] rows = [121.0, 138.0, 155.0];
        void Row(int row, string label, string? value, double x, double valueX, double end)
        {
            PageDrawing.PutLabel(canvas, label, x, rows[row], Size);
            PageDrawing.PutFit(canvas, value, valueX, rows[row], end - gap - valueX, Size);
        }

        Row(0, "Refund No", slip.Number, Left, valueLeft, mid);
        Row(0, "Refund Date", Day(slip.RefundDate), mid, rightValue, Right);
        Row(1, "Patient Name", slip.PatientName.ToUpperInvariant(), Left, valueLeft, mid);
        Row(1, "Registration", $"{slip.RegistrationCode} ({Day(slip.RegistrationDate)})", mid, rightValue, Right);
        Row(2, "Patient Code", slip.PatientCode, Left, valueLeft, mid);
        Row(2, "Company", slip.CompanyName?.ToUpperInvariant(), mid, rightValue, Right);

        PageDrawing.PutTitleBar(canvas, "REFUND SLIP", top: 163.0, height: 20.0);

        // The tests: a fixed table of MaxRows rows and the total under it.
        var amountLeft = Right - AmountWidth;
        var priceLeft = amountLeft - PriceWidth;
        var bodyTop = TableTop + HeaderHeight;
        var totalTop = bodyTop + (MaxRows * RowHeight);
        var tableBottom = totalTop + 22;

        PageDrawing.PutRect(canvas, Left, TableTop, Right - Left, tableBottom - TableTop, null, Brushes.Black, 1.0);
        PageDrawing.PutRule(canvas, Left, bodyTop, Right - Left, 1.0);
        PageDrawing.PutRule(canvas, Left, totalTop, Right - Left, 1.0);
        PageDrawing.PutVerticalRule(canvas, priceLeft, TableTop, totalTop - TableTop, 0.75);
        PageDrawing.PutVerticalRule(canvas, amountLeft, TableTop, tableBottom - TableTop, 0.75);

        var headerBaseline = TableTop + 14;
        PageDrawing.PutText(canvas, "TEST", Left + 8, headerBaseline, Size, bold: true);
        PageDrawing.PutText(canvas, "PRICE", priceLeft, headerBaseline, Size, bold: true, width: PriceWidth - 8, alignment: TextAlignment.Right);
        PageDrawing.PutText(canvas, "AMOUNT REFUNDED", amountLeft, headerBaseline, Size, bold: true, width: AmountWidth - 8, alignment: TextAlignment.Right);

        var shown = slip.Lines.Count > MaxRows ? slip.Lines.Take(MaxRows - 1).ToList() : [.. slip.Lines];
        for (var i = 0; i < shown.Count; i++)
        {
            var baseline = bodyTop + (i * RowHeight) + 13;
            PageDrawing.PutFit(canvas, shown[i].ServiceName, Left + 8, baseline, priceLeft - Left - 16, Size);
            PageDrawing.PutText(canvas, Money(shown[i].Price), priceLeft, baseline, Size, bold: false, width: PriceWidth - 8, alignment: TextAlignment.Right);
            PageDrawing.PutText(canvas, Money(shown[i].Amount), amountLeft, baseline, Size, bold: false, width: AmountWidth - 8, alignment: TextAlignment.Right);
        }

        if (slip.Lines.Count > MaxRows)
        {
            var rest = slip.Lines.Skip(MaxRows - 1).ToList();
            var baseline = bodyTop + ((MaxRows - 1) * RowHeight) + 13;
            PageDrawing.PutText(canvas, $"and {rest.Count} more tests", Left + 8, baseline, Size, bold: false);
            PageDrawing.PutText(canvas, Money(rest.Sum(l => l.Amount)), amountLeft, baseline, Size, bold: false, width: AmountWidth - 8, alignment: TextAlignment.Right);
        }

        PageDrawing.PutText(canvas, "TOTAL REFUNDED", Left + 8, totalTop + 16, Size + 1, bold: true, width: amountLeft - Left - 16, alignment: TextAlignment.Right);
        PageDrawing.PutText(canvas, Money(slip.Total), amountLeft, totalTop + 16, Size + 1, bold: true, width: AmountWidth - 8, alignment: TextAlignment.Right);

        // The reason, in a box of two lines.
        var reasonTop = tableBottom + 8;
        const double reasonHeight = 40.0;
        PageDrawing.PutRect(canvas, Left, reasonTop, Right - Left, reasonHeight, null, Brushes.Black, 1.0);
        PageDrawing.PutText(canvas, "Reason:", Left + 8, reasonTop + 15, Size, bold: true);
        PageDrawing.PutClipped(canvas, slip.Reason, Left + 70, reasonTop + 15, Right - Left - 78, reasonTop + reasonHeight - 2, Size);

        // The two signatures: who gave the money back, and the patient who received it.
        const double lineY = 486.0, columnWidth = 260.0;
        var leftColumn = Left + 20;
        var rightColumn = Right - 20 - columnWidth;
        PageDrawing.PutFit(canvas, slip.RefundedBy?.ToUpperInvariant(), leftColumn, lineY - 4, columnWidth, Size, bold: true, center: true);
        PageDrawing.PutRule(canvas, leftColumn, lineY, columnWidth, 1.0);
        PageDrawing.PutText(canvas, "Refunded by", leftColumn, lineY + 14, Size - 1, bold: false, width: columnWidth, alignment: TextAlignment.Center);

        PageDrawing.PutFit(canvas, slip.PatientName.ToUpperInvariant(), rightColumn, lineY - 4, columnWidth, Size, bold: true, center: true);
        PageDrawing.PutRule(canvas, rightColumn, lineY, columnWidth, 1.0);
        PageDrawing.PutText(canvas, "Received by (signature over printed name)", rightColumn, lineY + 14, Size - 1, bold: false, width: columnWidth, alignment: TextAlignment.Center);
    }

    private static string Day(DateOnly date) => date.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);

    /// <summary>Every amount prints with two decimals and a comma between thousands, whatever the PC's regional settings are.</summary>
    private static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);
}
