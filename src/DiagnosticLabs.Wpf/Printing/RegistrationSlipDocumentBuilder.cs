using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using DiagnosticLabs.Application.Registrations;

namespace DiagnosticLabs.Wpf.Printing;

/// <summary>
/// The registration slip, for an 80 mm receipt printer: the company lines (no logo), PATIENT REGISTRATION, the registration and the patient, and the
/// services as a checklist (a box to tick for each test, and its price), then the amount due. Black only (receipt printers print no colour).
/// Every row has a fixed height and long values shrink and are then cut off (the client's rule); only the slip's length follows the number of services,
/// as a receipt roll does.
/// </summary>
public static class RegistrationSlipDocumentBuilder
{
    /// <summary>80 mm, the width of the common receipt roll; the printer prints about 72 mm of it.</summary>
    public const double PageWidth = 302.4;

    private const double Left = 15.0;
    private const double Right = PageWidth - 15.0;
    private const double Width = Right - Left;
    private const double Size = 11.0;
    private const double RowHeight = 16.0;
    private const double ServiceRowHeight = 19.0;
    private const double PriceWidth = 62.0;
    private const double LabelWidth = 78.0;
    private const double BottomMargin = 36.0;

    public static bool IsReceipt(FixedDocument document) => Math.Abs(document.DocumentPaginator.PageSize.Width - PageWidth) < 0.5;

    public static FixedDocument Build(RegistrationSlipData slip)
    {
        var canvas = new Canvas { Width = PageWidth, Background = Brushes.White };
        var height = Draw(canvas, slip) + BottomMargin;
        canvas.Height = height;

        var page = new FixedPage { Width = PageWidth, Height = height, Background = Brushes.White };
        page.Children.Add(canvas);
        var content = new PageContent();
        ((IAddChild)content).AddChild(page);

        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(PageWidth, height);
        document.Pages.Add(content);
        return document;
    }

    /// <summary>Draws the slip and returns where its content ends.</summary>
    private static double Draw(Canvas canvas, RegistrationSlipData slip)
    {
        var y = 14.0;
        void Centered(string? text, double size, bool bold = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            y += size + 4;
            PageDrawing.PutFit(canvas, text, Left, y, Width, size, bold, center: true);
        }

        void Rule(double before = 6, double after = 0)
        {
            y += before;
            PageDrawing.PutRule(canvas, Left, y, Width, 1.0);
            y += after;
        }

        // The company lines, centred, without the logo.
        var letterhead = slip.Letterhead;
        Centered(letterhead.CompanyName, 13, bold: true);
        Centered(letterhead.SubCompanyName, Size - 1);
        Centered(letterhead.Address, Size - 1);
        Centered(letterhead.ContactNumbers, Size - 1);
        Rule(8);
        Centered("PATIENT REGISTRATION", 12, bold: true);
        Rule(7, 2);

        // The registration and the patient: a label and its value on each row; empty company, batch and package rows are left out.
        void Row(string label, string? value, bool always = true, bool bold = false)
        {
            if (!always && string.IsNullOrWhiteSpace(value))
                return;
            y += RowHeight;
            PageDrawing.PutLabel(canvas, label, Left, y, Size);
            PageDrawing.PutFit(canvas, value, Left + LabelWidth, y, Width - LabelWidth, Size, bold);
        }

        Row("Reg. No", slip.RegistrationCode);
        Row("Date", Day(slip.Date));
        Row("Patient", slip.PatientName.ToUpperInvariant(), bold: true);
        Row("Patient Code", slip.PatientCode);
        Row("Age / Sex", Join(slip.Age, slip.Sex));
        Row("Company", slip.CompanyName?.ToUpperInvariant(), always: false);
        Row("Batch", slip.BatchName, always: false);
        Row("Package", slip.PackageName, always: false);
        Rule(7);

        // The services as a checklist: a box to tick, the test and its price.
        y += RowHeight;
        PageDrawing.PutText(canvas, "SERVICES", Left, y, Size, bold: true);
        PageDrawing.PutText(canvas, "PRICE", Right - PriceWidth, y, Size, bold: true, width: PriceWidth, alignment: TextAlignment.Right);
        y += 3;

        const double box = 11.0, nameLeft = Left + box + 7;
        foreach (var line in slip.Lines)
        {
            y += ServiceRowHeight;
            PageDrawing.PutRect(canvas, Left + 1, y - box + 1, box, box, null, Brushes.Black, 1.0);
            PageDrawing.PutFit(canvas, line.ServiceName, nameLeft, y, Right - PriceWidth - 6 - nameLeft, Size);
            PageDrawing.PutText(canvas, Money(line.Price), Right - PriceWidth, y, Size, bold: false, width: PriceWidth, alignment: TextAlignment.Right);
        }

        Rule(8);
        y += RowHeight + 2;
        PageDrawing.PutText(canvas, slip.Lines.Count == 1 ? "1 service" : $"{slip.Lines.Count} services", Left, y, Size - 1, bold: false);
        PageDrawing.PutText(canvas, "AMOUNT DUE", Left, y, Size + 1, bold: true, width: Width - PriceWidth - 8, alignment: TextAlignment.Right);
        PageDrawing.PutText(canvas, Money(slip.AmountDue), Right - PriceWidth - 8, y, Size + 1, bold: true, width: PriceWidth + 8, alignment: TextAlignment.Right);

        if (slip.RegisteredBy is { Length: > 0 } by)
        {
            y += RowHeight + 8;
            PageDrawing.PutFit(canvas, $"Registered by: {by}", Left, y, Width, Size - 1);
        }

        return y;
    }

    private static string? Join(string? a, string? b) =>
        string.Join(" / ", new[] { a, b }.Where(v => !string.IsNullOrWhiteSpace(v))) is { Length: > 0 } joined ? joined : null;

    private static string Day(DateOnly date) => date.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);

    /// <summary>Every amount prints with two decimals and a comma between thousands, whatever the PC's regional settings are.</summary>
    private static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);
}
