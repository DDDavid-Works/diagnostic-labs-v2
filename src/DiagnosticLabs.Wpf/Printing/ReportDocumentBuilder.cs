using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Wpf.Services;

namespace DiagnosticLabs.Wpf.Printing;

/// <summary>
/// Lays a <see cref="PrintableReport"/> out on a US Letter page (816 x 1056 pixels at 96 dpi). Each result type has its own page design,
/// placed at the coordinates measured from the client's printed forms, so the paper matches what they use today.
/// Everything that appears on the page comes from the report, which is worked out and tested in the Application layer.
/// </summary>
public static class ReportDocumentBuilder
{
    public const double PageWidth = 816;
    public const double PageHeight = 1056;

    /// <summary>Half a Letter sheet (8.5 x 5.5 inches), the paper of the forms short enough for it.</summary>
    public const double HalfPageHeight = 528;

    /// <summary>
    /// How low the content of a half page may reach: most printers cannot print the last quarter inch, so a page whose content goes lower
    /// (long Remarks or findings) is printed on a whole Letter sheet instead.
    /// </summary>
    public const double HalfPageContentLimit = HalfPageHeight - 24;

    /// <summary>True when every page of the document is half a Letter sheet, so printing should ask the printer for that paper.</summary>
    public static bool IsHalfLetter(FixedDocument document) =>
        document.Pages.Count > 0 && document.Pages.All(p => p.Child is { } page && page.Height == HalfPageHeight);

    public static FixedDocument Build(PrintableReport report) => Build([report]);

    /// <summary>One document with a page per report, in the order given (Batch Print).</summary>
    public static FixedDocument Build(IReadOnlyList<PrintableReport> reports)
    {
        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);

        foreach (var report in reports)
        {
            // Most forms are one page; the Medical Examination Report and the Annual Physical Exam are two (their pages follow each other, also in Batch Print).
            foreach (var canvas in DrawPages(report))
            {
                if (document.Pages.Count == 0)
                    document.DocumentPaginator.PageSize = new Size(canvas.Width, canvas.Height);

                var page = new FixedPage { Width = canvas.Width, Height = canvas.Height, Background = Brushes.White };
                page.Children.Add(canvas);

                var pageContent = new PageContent();
                ((IAddChild)pageContent).AddChild(page);
                document.Pages.Add(pageContent);
            }
        }

        return document;
    }

    /// <summary>
    /// The pages one report takes on paper (with the page that follows it, like Page 2 of the Annual Physical Exam). A one-page form whose content
    /// fits on half a Letter sheet is printed on half a sheet; a form of more than one page always takes whole sheets.
    /// </summary>
    public static IReadOnlyList<Canvas> DrawPages(PrintableReport report)
    {
        if (report.Layout == ReportLayout.MedicalExamReport)
            return [.. MedicalExamReportLayout.Draw(report), .. report.NextPage is { } after ? DrawPages(after) : []];

        // The Chest X-ray follows the client's own sheet, which is always a whole Letter page.
        if (report.Layout == ReportLayout.ChestXray)
            return [DrawPage(report, PageHeight)];

        if (report.NextPage is { } next)
            return [DrawPage(report, PageHeight), .. DrawPages(next)];

        return [DrawOnePage(report)];
    }

    /// <summary>
    /// Draws the form on half a sheet (in its half-page variant, where it has one) and keeps that when everything on it stays above
    /// <see cref="HalfPageContentLimit"/>; otherwise draws it again on a whole sheet. So a short result goes on half a sheet and the same form
    /// with long Remarks goes on a whole one, with nothing cut off.
    /// </summary>
    private static Canvas DrawOnePage(PrintableReport report)
    {
        var half = DrawPage(report, HalfPageHeight);
        return ContentBottom(half) <= HalfPageContentLimit ? half : DrawPage(report, PageHeight);
    }

    private static Canvas DrawPage(PrintableReport report, double height)
    {
        var canvas = new Canvas { Width = PageWidth, Height = height, Background = Brushes.White };
        var isHalf = height == HalfPageHeight;

        switch (report.Layout)
        {
            case ReportLayout.StoolFecalysis:
                StoolFecalysisLayout.Draw(canvas, report);
                break;
            case ReportLayout.Urinalysis:
                UrinalysisLayout.Draw(canvas, report);
                break;
            case ReportLayout.Hematology:
                HematologyLayout.Draw(canvas, report);
                break;
            case ReportLayout.TestResult:
                TestResultLayout.Draw(canvas, report, isHalf);
                break;
            case ReportLayout.ClinicalChemistry:
                ClinicalChemistryLayout.Draw(canvas, report);
                break;
            case ReportLayout.ClinicalChemistry2:
                ClinicalChemistry2Layout.Draw(canvas, report);
                break;
            case ReportLayout.MedicalExamination:
                MedicalExaminationLayout.Draw(canvas, report);
                break;
            case ReportLayout.AnnualPhysicalExam:
                AnnualPhysicalExamLayout.Draw(canvas, report);
                break;
            case ReportLayout.PhysicalExamination:
                PhysicalExaminationLayout.Draw(canvas, report);
                break;
            case ReportLayout.ClinicalMicroscopy:
                ClinicalMicroscopyLayout.Draw(canvas, report);
                break;
            case ReportLayout.ChestXray:
                ChestXrayLayout.Draw(canvas, report);
                break;
            case ReportLayout.CustomForm:
                CustomFormLayout.Draw(canvas, report);
                break;
            case ReportLayout.MedicalExamReport:
                throw new InvalidOperationException("The Medical Examination Report has two pages; use DrawPages.");
            default:
                throw new NotSupportedException($"There is no page design for {report.Layout}.");
        }

        return canvas;
    }

    /// <summary>The lowest point anything on the page reaches.</summary>
    internal static double ContentBottom(Canvas canvas) =>
        canvas.Children.OfType<FrameworkElement>()
            .Select(e => Canvas.GetTop(e) + (double.IsNaN(e.Height) ? e.DesiredSize.Height : e.Height))
            .Where(y => !double.IsNaN(y))
            .DefaultIfEmpty(0)
            .Max();
}

/// <summary>How big a page design sets its text and how heavy its lines are (the forms were printed from different report designs).</summary>
internal readonly record struct PageStyle(double Body, double Company, double Line)
{
    public static readonly PageStyle Standard = new(13, 18, 1.33);

    /// <summary>The Serology and Immunology forms come from a smaller, finer report design.</summary>
    public static readonly PageStyle Fine = new(11.7, 16.3, 1.0);
}

/// <summary>Small drawing helpers shared by the page designs. All positions are page pixels; text is placed by its baseline, like the originals.</summary>
internal static class PageDrawing
{
    public const double Body = 13;
    private static readonly FontFamily Font = new("Arial");

    public static TextBlock Text(string? value, double size, bool bold, double? width = null, TextAlignment alignment = TextAlignment.Left)
    {
        var block = new TextBlock
        {
            Text = value ?? string.Empty,
            FontFamily = Font,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            TextAlignment = alignment,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.Black,
        };
        if (width is { } w)
            block.Width = w;

        block.Measure(new Size(width ?? double.PositiveInfinity, double.PositiveInfinity));
        return block;
    }

    /// <summary>
    /// How far below its top the FIRST line of <paramref name="block"/> sits. A wrapped (or multi-line) text block reports the baseline of its
    /// last line, so placing it by that pushes the extra lines up over what is above it and its box never grows; placing it by this keeps
    /// the first line where the form puts it and lets the rest run on downward.
    /// </summary>
    internal static double FirstBaseline(TextBlock block)
    {
        var oneLine = new TextBlock
        {
            Text = "Ag",
            FontFamily = block.FontFamily,
            FontSize = block.FontSize,
            FontWeight = block.FontWeight,
            FontStyle = block.FontStyle,
        };
        oneLine.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return oneLine.BaselineOffset;
    }

    /// <summary>Places text so its first baseline sits on <paramref name="baseline"/>.</summary>
    public static TextBlock PutText(Canvas canvas, string? value, double x, double baseline, double size, bool bold, double? width = null, TextAlignment alignment = TextAlignment.Left)
    {
        var block = Text(value, size, bold, width, alignment);
        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, baseline - PageDrawing.FirstBaseline(block));
        canvas.Children.Add(block);
        return block;
    }

    /// <summary>A bold label followed by its colon, as printed ("Patient Code :"); returns where the colon ended.</summary>
    public static void PutLabel(Canvas canvas, string label, double x, double baseline, double size = Body)
    {
        var text = PutText(canvas, label, x, baseline, size, bold: true);
        PutText(canvas, ":", x + text.DesiredSize.Width, baseline, size, bold: true);
    }

    public static void PutRule(Canvas canvas, double x, double y, double width, double thickness = 1.33) =>
        PutRect(canvas, x, y, width, thickness, Brushes.Black, null, 0);

    /// <summary>
    /// The stored signature of <paramref name="person"/> (if any), signed over the printed name: scaled to fit a box of fixed size
    /// (<paramref name="height"/> high, at most 80% of the column wide), centred on the column, its lowest stroke at <paramref name="foot"/>
    /// (just above the baseline of the name, so the name stays readable). Drawn under the text placed after it. The box never grows
    /// (the page keeps its fixed height); callers size it to the free space above the name.
    /// </summary>
    public static void PutSignature(Canvas canvas, PrintSignatory? person, double x, double width, double foot, double height)
    {
        if (ImageLoader.FromBytes(person?.Signature) is not BitmapSource image || image.PixelWidth == 0 || image.PixelHeight == 0)
            return;

        var scale = Math.Min(width * 0.8 / image.PixelWidth, height / image.PixelHeight);
        double w = image.PixelWidth * scale, h = image.PixelHeight * scale;
        var picture = new Image { Source = image, Width = w, Height = h, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(picture, x + ((width - w) / 2));
        Canvas.SetTop(picture, foot - h);
        canvas.Children.Add(picture);
    }

    /// <summary>How far above the baseline of the printed name the foot of a signature sits.</summary>
    public const double SignatureAboveName = 2.0;

    public static void PutVerticalRule(Canvas canvas, double x, double y, double height, double thickness = 1.33) =>
        PutRect(canvas, x, y, thickness, height, Brushes.Black, null, 0);

    /// <summary>An outlined (and optionally filled) rectangle; the border is drawn inside the given bounds.</summary>
    public static void PutRect(Canvas canvas, double x, double y, double width, double height, Brush? fill, Brush? border, double thickness)
    {
        var rect = new Border
        {
            Width = width,
            Height = height,
            Background = fill,
            BorderBrush = border,
            BorderThickness = new Thickness(thickness),
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        canvas.Children.Add(rect);
    }

    public static string Line(PrintableReport report, string label) =>
        report.PatientLines.FirstOrDefault(l => l.Label == label)?.Value ?? string.Empty;

    /// <summary>
    /// The company block (logo, name, branch, address, contacts, e-mail), identical on every form. The old forms had an empty photo box at the
    /// top right; the client does not use it, so it is not printed.
    /// </summary>
    public static void PutHeader(Canvas canvas, ReportLetterhead letterhead, PageStyle? style = null)
    {
        var s = style ?? PageStyle.Standard;
        if (ImageLoader.FromBytes(letterhead.Logo) is { } logo)
        {
            var image = new Image { Source = logo, Width = 92, Height = 100, Stretch = Stretch.Uniform };
            Canvas.SetLeft(image, 52.7);
            Canvas.SetTop(image, 32);
            canvas.Children.Add(image);
        }

        PutText(canvas, letterhead.CompanyName, 150.6, 45.6, s.Company, bold: true);
        PutText(canvas, letterhead.SubCompanyName, 150.6, 68.0, s.Body, bold: false);
        PutText(canvas, letterhead.Address, 150.6, 86.0, s.Body, bold: false);
        PutText(canvas, letterhead.ContactNumbers, 150.6, 103.6, s.Body, bold: false);
        PutText(canvas, letterhead.Email, 150.6, 121.2, s.Body, bold: false);
    }

    /// <summary>The yellow title bar with the form's name centred in it.</summary>
    public static void PutTitleBar(Canvas canvas, string title, PageStyle? style = null, double top = 214.9, double height = 21.4)
    {
        var s = style ?? PageStyle.Standard;
        PutRect(canvas, 50.3, top, 712.4, height, new SolidColorBrush(Color.FromRgb(225, 225, 0)), Brushes.Black, 1.4);
        PutText(canvas, title, 50.3, top + (height / 2) + 4.4, s.Body, bold: true, width: 712.4, alignment: TextAlignment.Center);
    }

    // ---- the half-page design (the Urinalysis and Fecalysis, printed on half a Letter sheet) -------------------------------------
    // The same pieces as the full page (logo and letterhead, patient block, yellow title bar), set closer together and a little smaller.

    /// <summary>Where the body of a half-page form starts, under the title bar.</summary>
    public const double HalfTop = 190.0;

    /// <summary>The company block of a half-page form (no photo box, as on the full page).</summary>
    public static void PutHalfHeader(Canvas canvas, ReportLetterhead letterhead)
    {
        if (ImageLoader.FromBytes(letterhead.Logo) is { } logo)
        {
            var image = new Image { Source = logo, Width = 70, Height = 76, Stretch = Stretch.Uniform };
            Canvas.SetLeft(image, 52.7);
            Canvas.SetTop(image, 24);
            canvas.Children.Add(image);
        }

        // The company lines may use the whole width to the right edge of the page's boxes.
        const double x = 132.0, width = 763.3 - 132.0, size = 12.0;
        PutFit(canvas, letterhead.CompanyName, x, 38.0, width, 16.0, bold: true);
        PutFit(canvas, letterhead.SubCompanyName, x, 54.0, width, size);
        PutFit(canvas, letterhead.Address, x, 68.5, width, size);
        PutFit(canvas, letterhead.ContactNumbers, x, 83.0, width, size);
        PutFit(canvas, letterhead.Email, x, 97.5, width, size);
    }

    /// <summary>The patient block of a half-page form (the same three rows, 17 pixels apart), and the title bar under it.</summary>
    public static void PutHalfPatientBlock(Canvas canvas, PrintableReport report, PatientValues values, string title)
    {
        PutPatientRows(canvas, report, values, PageDrawing.Body, [121.0, 138.0, 155.0], [120.7, 137.7, 154.7]);
        PutTitleBar(canvas, title, top: 163.0, height: 20.0);
    }

    /// <summary>Where the values of the patient block start. The labels are the same on every form; the printed forms each start the values a few pixels apart.</summary>
    public readonly record struct PatientValues(double Left, double Age, double Sex, double Date)
    {
        public static readonly PatientValues Standard = new(185.3, 516.0, 692.0, 564.0);
    }

    /// <summary>The patient block: three rows, the first two split into a left and a right half, exactly as on the old forms.</summary>
    public static void PutPatientBlock(Canvas canvas, PrintableReport report, PatientValues? values = null, PageStyle? style = null)
    {
        var v = values ?? PatientValues.Standard;
        var size = (style ?? PageStyle.Standard).Body;
        PutPatientRows(canvas, report, v, size, [161.7, 182.3, 204.3], [161.3, 182.0, 204.0]);
    }

    private static void PutPatientRows(Canvas canvas, PrintableReport report, PatientValues v, double size, double[] labels, double[] values)
    {
        // Each value stays in its column: a long one is set smaller and then cut off, so it never runs into the label beside it.
        const double right = 763.0, gap = 6.0;
        PutLabel(canvas, "Patient Code", 52.7, labels[0], size);
        PutFit(canvas, Line(report, "Patient Code"), v.Left, values[0], 453.3 - gap - v.Left, size);
        PutLabel(canvas, "Patient Name", 52.7, labels[1], size);
        PutFit(canvas, Line(report, "Patient Name"), v.Left, values[1], 453.3 - gap - v.Left, size);
        PutLabel(canvas, "Company/Physician", 52.7, labels[2], size);
        PutFit(canvas, Line(report, "Company/Physician"), v.Left, values[2], right - v.Left, size);

        PutLabel(canvas, "Age", 453.3, labels[0], size);
        PutFit(canvas, Line(report, "Age"), v.Age, values[0], 629.3 - gap - v.Age, size);
        PutLabel(canvas, "Sex", 629.3, labels[0], size);
        PutFit(canvas, Line(report, "Sex"), v.Sex, values[0], right - v.Sex, size);
        PutLabel(canvas, "Date Requested", 453.3, labels[1], size);
        PutFit(canvas, Line(report, "Date Requested"), v.Date, values[1], right - v.Date, size);
    }

    /// <summary>
    /// The "computer generated" note and the two signatories, laid out below <paramref name="top"/> (the bottom of the last box).
    /// On a half page they sit closer under the box, with room left above the names for a signature.
    /// </summary>
    public static void PutFooter(Canvas canvas, PrintableReport report, double top, PageStyle? style = null, bool half = false)
    {
        var s = style ?? PageStyle.Standard;
        var note = top + (half ? 16.0 : 21.0);
        PutText(canvas, report.FooterNote, 50.3, note, s.Body, bold: false, width: 712.4, alignment: TextAlignment.Center);

        var (name, rule, role) = half ? (30.0, 35.7, 49.0) : (27.7, 33.4, 47.9);
        double[] left = [89.0, 448.7];
        for (var i = 0; i < report.Signatories.Count && i < left.Length; i++)
        {
            const double width = 284.9;
            // Between the note above and the name: the box starts a little under the note.
            PutSignature(canvas, report.Signatories[i], left[i], width, note + name - SignatureAboveName, name - SignatureAboveName - 4.0);
            PutText(canvas, report.Signatories[i].Name, left[i], note + name, s.Body, bold: true, width: width, alignment: TextAlignment.Center);
            PutRule(canvas, left[i], note + rule, width, s.Line);
            PutText(canvas, report.Signatories[i].Role, left[i], note + role, s.Body, bold: false, width: width, alignment: TextAlignment.Center);
        }
    }

    private const double ThreeLeft = 50.3;
    private const double ThreeRight = 762.7;
    private const double ThreeSize = Body;

    /// <summary>
    /// Text whose first line sits on <paramref name="firstBaseline"/> and that runs on below it. (A wrapped text block reports the baseline of its
    /// last line, so placing it by that would push long text up over the line above.)
    /// </summary>
    internal static TextBlock PutFlow(Canvas canvas, string? text, double x, double firstBaseline, double width, double size, bool bold = false, bool center = false)
    {
        var block = PageDrawing.Text(text, size, bold, width, center ? TextAlignment.Center : TextAlignment.Left);
        var oneLine = PageDrawing.Text("Ag", size, bold, width);
        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, firstBaseline - oneLine.BaselineOffset);
        canvas.Children.Add(block);
        return block;
    }

    /// <summary>
    /// A value that has to stay on its line: it is set smaller (down to 9 px) until it fits; when even that is too wide it stays one line
    /// and what does not fit is cut off.
    /// </summary>
    internal static void PutFit(Canvas canvas, string? text, double x, double baseline, double width, double size = Body, bool bold = false, bool center = false)
    {
        while (size > 9.0 && PageDrawing.Text(text, size, bold).DesiredSize.Width > width)
            size -= 0.5;

        var block = PageDrawing.Text(text, size, bold, width, center ? TextAlignment.Center : TextAlignment.Left);
        PutClipped(canvas, block, x, baseline, maxLines: 1);
    }

    /// <summary>
    /// Text in a box of fixed size: no box grows with its text. The first line sits on <paramref name="firstBaseline"/>, the text wraps, and the lines
    /// that would reach below <paramref name="bottom"/> (or past <paramref name="maxLines"/>) are cut off, at a whole line.
    /// </summary>
    internal static TextBlock PutClipped(Canvas canvas, TextBlock block, double x, double firstBaseline, double? bottom = null, int? maxLines = null)
    {
        var top = firstBaseline - FirstBaseline(block);
        var lineHeight = LineHeight(block);
        var lines = maxLines ?? int.MaxValue;
        if (bottom is { } b)
            lines = Math.Min(lines, Math.Max(1, (int)Math.Floor((b - top + 0.5) / lineHeight)));

        if (block.DesiredSize.Height > (lines * lineHeight) + 0.5)
        {
            block.Height = lines * lineHeight;
            block.ClipToBounds = true;
            block.Measure(new Size(double.IsNaN(block.Width) ? double.PositiveInfinity : block.Width, block.Height));
        }

        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, top);
        canvas.Children.Add(block);
        return block;
    }

    /// <inheritdoc cref="PutClipped(Canvas, TextBlock, double, double, double?, int?)"/>
    internal static TextBlock PutClipped(Canvas canvas, string? text, double x, double firstBaseline, double width, double bottom, double size, bool bold = false) =>
        PutClipped(canvas, PageDrawing.Text(text, size, bold, width), x, firstBaseline, bottom);

    /// <summary>The height of one line of <paramref name="block"/>'s font (the step between its wrapped lines).</summary>
    internal static double LineHeight(TextBlock block)
    {
        var oneLine = new TextBlock { Text = "Ag", FontFamily = block.FontFamily, FontSize = block.FontSize, FontWeight = block.FontWeight, FontStyle = block.FontStyle };
        oneLine.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return oneLine.DesiredSize.Height;
    }

    /// <summary>How far below the last box each line of the three-signatory block sits.</summary>
    private readonly record struct SignatoryRows(double Name, double Rule, double Role, double License, double Note, double NoteAfterLicense, double NoteStep, double Signature)
    {
        public static readonly SignatoryRows Standard = new(48.7, 54.4, 68.9, 83.9, 91.0, 106.0, 17.0, 40.0);

        /// <summary>A half page: closer under the box and tighter between the lines, still with room above the names for a signature.</summary>
        public static readonly SignatoryRows Half = new(34.0, 39.7, 53.0, 66.0, 72.0, 84.0, 14.0, 28.0);
    }

    /// <summary>Three signatories in equal columns under <paramref name="top"/>, then the two lines of the electronic-document note under them.</summary>
    internal static void PutThreeSignatories(Canvas canvas, PrintableReport report, double top, bool half = false)
    {
        var rows = half ? SignatoryRows.Half : SignatoryRows.Standard;
        const double gap = 10.0;
        const double width = ((ThreeRight - ThreeLeft) - (2 * gap)) / 3;
        const double size = 11.7;
        for (var i = 0; i < report.Signatories.Count && i < 3; i++)
        {
            var x = ThreeLeft + (i * (width + gap));
            PutSignature(canvas, report.Signatories[i], x, width, top + rows.Name - SignatureAboveName, rows.Signature);
            PutFit(canvas, report.Signatories[i].Name, x, top + rows.Name, width, size, bold: true, center: true);
            PageDrawing.PutRule(canvas, x, top + rows.Rule, width);
            PageDrawing.PutText(canvas, report.Signatories[i].Role.ToUpperInvariant(), x, top + rows.Role, size, bold: false, width: width, alignment: TextAlignment.Center);
            if (!string.IsNullOrWhiteSpace(report.Signatories[i].LicenseNo))
                PutFit(canvas, $"LICENSE NO: {report.Signatories[i].LicenseNo}", x, top + rows.License, width, size, bold: false, center: true);
        }

        // The note moves down only when a licence line was printed under the names.
        var y = top + (report.Signatories.Any(s => !string.IsNullOrWhiteSpace(s.LicenseNo)) ? rows.NoteAfterLicense : rows.Note);
        foreach (var line in report.FooterNote.Split('\n'))
        {
            PageDrawing.PutText(canvas, line, 50.3, y, ThreeSize, bold: false, width: 712.4, alignment: TextAlignment.Center);
            y += rows.NoteStep;
        }
    }

    /// <summary>
    /// The Remarks label and its box under <paramref name="top"/> (the bottom of the box above), on a half page: two lines tall; longer remarks
    /// are cut off. Returns the bottom of the box.
    /// </summary>
    internal static double PutHalfRemarks(Canvas canvas, PrintableReport report, double top)
    {
        PutLabel(canvas, "Remarks", 52.0, top + 14.0);
        var boxTop = top + 19.0;
        var bottom = boxTop + 36.0;
        PutRemarksText(canvas, report, 54.7, boxTop + 4.0, bottom - 1.0, Body);
        PageDrawing.PutRect(canvas, 51.7, boxTop, 712.0, bottom - boxTop, null, Brushes.Black, 1.4);
        return bottom;
    }

    /// <summary>
    /// The Remarks label and its box of the full-page forms, under <paramref name="top"/> (the bottom of the table above): the box is 42 pixels tall,
    /// room for two lines; longer remarks are cut off. Returns the bottom of the box.
    /// </summary>
    internal static double PutRemarks(Canvas canvas, PrintableReport report, double top)
    {
        PutLabel(canvas, "Remarks", 52.0, top + 24.2);
        var bottom = top + 71.8;
        PutRemarksText(canvas, report, 54.7, top + 32.7, bottom - 1.0, Body);
        PageDrawing.PutRect(canvas, 51.7, top + 29.7, 712.0, bottom - (top + 29.7), null, Brushes.Black, 1.4);
        return bottom;
    }

    /// <summary>The Remarks text with its top at <paramref name="textTop"/>, cut off above <paramref name="bottom"/>.</summary>
    internal static void PutRemarksText(Canvas canvas, PrintableReport report, double x, double textTop, double bottom, double size)
    {
        var block = PageDrawing.Text(report.ResultTexts.FirstOrDefault(t => t.Label == "Remarks")?.Text, size, bold: false, width: 700);
        PutClipped(canvas, block, x, textTop + FirstBaseline(block), bottom);
    }
}

/// <summary>
/// Fecalysis. The header, title bar, patient block and Remarks box are the same as on the other forms; the findings box follows the client's
/// hand-drawn form (macroscopic findings on the left, microscopic findings on the right). Three people sign, side by side, and the note
/// that the report is validated and electronically signed goes under them. It is printed on half a Letter sheet, in the compact half-page design.
/// </summary>
internal static class StoolFecalysisLayout
{
    private const double Left = 51.3;
    private const double Right = 763.3;
    private const double Divider = 407.3;
    private const double Top = PageDrawing.HalfTop;
    private const double Size = PageDrawing.Body;

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHalfHeader(canvas, report.Letterhead);
        PageDrawing.PutHalfPatientBlock(canvas, report, PageDrawing.PatientValues.Standard, report.Title.ToUpperInvariant());

        PageDrawing.PutText(canvas, "MACROSCOPIC FINDINGS", Left, Top + 14.5, Size, bold: true, width: Divider - Left, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "MICROSCOPIC FINDINGS", Divider, Top + 14.5, Size, bold: true, width: Right - Divider, alignment: TextAlignment.Center);

        // Six rows, 19 px apart; the last row of each half is Others and Ova/Parasite. Every value is one line; longer text is cut off.
        static double Row(int i) => Top + 36.0 + (19.0 * i);
        var bottom = Row(5) + 10.0;

        Field(canvas, report, "Color", 56.0, 150.0, Row(0), 245);
        Field(canvas, report, "Consistency", 56.0, 150.0, Row(1), 245);
        PageDrawing.PutLabel(canvas, "Others", 56.0, Row(5));
        PageDrawing.PutClipped(canvas, report.ResultTexts.FirstOrDefault(t => t.Label == "Others")?.Text, 110.0, Row(5), 285, bottom - 2.0, Size);

        Field(canvas, report, "WBC", 420.0, 528.0, Row(0), 90, "/hpf");
        Field(canvas, report, "RBC", 420.0, 528.0, Row(1), 90, "/hpf");
        Field(canvas, report, "Bacteria", 420.0, 528.0, Row(2), 228);
        Field(canvas, report, "Yeast Cells", 420.0, 528.0, Row(3), 228);
        Field(canvas, report, "Fat Globules", 420.0, 528.0, Row(4), 228);
        Field(canvas, report, "Ova/Parasite", 420.0, 528.0, Row(5), 228);

        PageDrawing.PutRect(canvas, Left, Top, Right - Left, bottom - Top, null, Brushes.Black, 1.33);
        PageDrawing.PutRule(canvas, Left, Top + 20.0, Right - Left);
        PageDrawing.PutVerticalRule(canvas, Divider, Top, bottom - Top);

        // Remarks, as on the other forms: a box of fixed size under the findings.
        var remarksBottom = PageDrawing.PutHalfRemarks(canvas, report, bottom);
        PageDrawing.PutThreeSignatories(canvas, report, remarksBottom, half: true);
    }

    /// <summary>A label, its value on the same line and an optional unit printed after the value ("WBC: 2-4 /hpf").</summary>
    private static void Field(Canvas canvas, PrintableReport report, string label, double labelX, double valueX, double baseline, double width, string? unit = null)
    {
        PageDrawing.PutLabel(canvas, label, labelX, baseline);
        var value = report.ResultLines.FirstOrDefault(l => l.Label == label)?.Value;
        PageDrawing.PutFit(canvas, value, valueX, baseline, width);
        if (unit is not null)
            PageDrawing.PutText(canvas, unit, valueX + width + 8.0, baseline, Size, bold: false);
    }
}

/// <summary>
/// Urinalysis. The header, patient block, title bar and footer are the same as on every form; the body is a table of eight rows in
/// two columns (the right column has six), then an "Others" row and the Remarks box. It is printed on half a Letter sheet, in the compact
/// half-page design: the columns of the client's printed form, with evenly spaced rows.
/// </summary>
internal static class UrinalysisLayout
{
    private const double Left = 51.3;
    private const double Right = 763.3;
    private const double Top = PageDrawing.HalfTop;
    private const double RowHeight = 19.0;

    private static readonly string[] LeftLabels = ["Color", "Appearance", "Reaction (PH)", "SP. Gravity", "Protein", "Glucose", "Pus Cells", "Red Cells"];
    private static readonly string[] RightLabels = ["Mucus Threads", "Epithelial Cells", "Amorphous Urates / PO4", "Bacteria", "Casts", "Crystals"];
    private const double TableBottom = Top + (8 * RowHeight);

    private static readonly PageDrawing.PatientValues PatientValues = new(188.7, 516.7, 694.0, 564.7);

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHalfHeader(canvas, report.Letterhead);
        PageDrawing.PutHalfPatientBlock(canvas, report, PatientValues, report.Title.ToUpperInvariant());

        string? ValueOf(string label) => report.ResultLines.FirstOrDefault(l => l.Label == label)?.Value;

        for (var row = 0; row < LeftLabels.Length; row++)
        {
            var baseline = Top + (row * RowHeight) + 14.0;
            PageDrawing.PutLabel(canvas, LeftLabels[row], 54.7, baseline);
            PageDrawing.PutFit(canvas, ValueOf(LeftLabels[row]), 220.0, baseline, 185);

            if (row < RightLabels.Length)
            {
                PageDrawing.PutLabel(canvas, RightLabels[row], 412.0, baseline);
                PageDrawing.PutFit(canvas, ValueOf(RightLabels[row]), 603.3, baseline, 158);
            }
        }

        // "Others": the label and its text share one line, as on the old form; longer text is cut off.
        var othersBaseline = TableBottom + 15.0;
        var othersBottom = TableBottom + 22.0;
        PageDrawing.PutLabel(canvas, "Others", 54.7, othersBaseline);
        PageDrawing.PutClipped(canvas, report.ResultTexts.FirstOrDefault(t => t.Label == "Others")?.Text, 183.0, othersBaseline, 578, othersBottom - 2.0, PageDrawing.Body);

        PageDrawing.PutRect(canvas, Left, Top, Right - Left, othersBottom - Top, null, Brushes.Black, 1.33);
        for (var row = 1; row <= LeftLabels.Length; row++)
            PageDrawing.PutRule(canvas, 51.7, Top + (row * RowHeight), 711.0);

        foreach (var x in new[] { 214.5, 407.0, 598.5 })
            PageDrawing.PutVerticalRule(canvas, x, Top, TableBottom - Top);

        var remarksBottom = PageDrawing.PutHalfRemarks(canvas, report, othersBottom);
        PageDrawing.PutFooter(canvas, report, remarksBottom, half: true);
    }
}
/// <summary>
/// Serology and Immunology share one page design: a box whose first row names the test, then the Result text, then the Remarks box.
/// It comes from a finer report design than the other forms (smaller type, 1 pixel lines). Positions are measured from the printed form.
/// </summary>
internal static class TestResultLayout
{
    private static readonly PageStyle Style = PageStyle.Fine;
    private static readonly PageDrawing.PatientValues PatientValues = new(188.7, 516.0, 692.7, 566.0);

    /// <summary>How much shorter the empty Result box is on half a sheet.</summary>
    private const double HalfResultSaving = 50.0;

    public static void Draw(Canvas canvas, PrintableReport report, bool half)
    {
        PageDrawing.PutHeader(canvas, report.Letterhead, Style);
        PageDrawing.PutTitleBar(canvas, report.Title, Style);
        PageDrawing.PutPatientBlock(canvas, report, PatientValues, Style);

        var testLine = report.ResultLines.FirstOrDefault(l => l.Label == "Test");
        var test = testLine?.Value;
        var size = Style.Body;

        // Without a test row (the pregnancy test) the Result starts in the first row and the box is one row shorter.
        var up = testLine is null ? 19.0 : 0.0;

        // The Result box has a fixed size; text that does not fit is cut off. On half a sheet it is 50 pixels shorter (two lines of result).
        var boxBottom = 371.5 - up - (half ? HalfResultSaving : 0);
        PageDrawing.PutClipped(canvas, report.ResultTexts.FirstOrDefault(t => t.Label == "Result")?.Text, 54.7, 299.9 - up, 700, boxBottom - 2.0, size);

        PageDrawing.PutRect(canvas, 51.3, 246.5, 712.0, boxBottom - 246.5, null, Brushes.Black, Style.Line);
        if (testLine is not null)
        {
            PageDrawing.PutRule(canvas, 51.7, 265.0, 711.0, Style.Line);
            PageDrawing.PutText(canvas, test, 47.0, 260.6, size, bold: false, width: 712.6, alignment: TextAlignment.Center);
        }

        PageDrawing.PutLabel(canvas, "Result", 54.7, 281.7 - up, size);

        var shift = boxBottom - 371.5;
        PageDrawing.PutLabel(canvas, "Remarks", 52.0, 395.7 + shift, size);
        var remarksTop = 401.2 + shift;
        var remarksBottom = remarksTop + 42.1;
        PageDrawing.PutClipped(canvas, report.ResultTexts.FirstOrDefault(t => t.Label == "Remarks")?.Text, 55.3, remarksTop + 15.4, 700, remarksBottom - 1.0, size);
        PageDrawing.PutRect(canvas, 51.7, remarksTop, 712.0, remarksBottom - remarksTop, null, Brushes.Black, Style.Line);

        PageDrawing.PutFooter(canvas, report, remarksBottom, Style);
    }
}
/// <summary>
/// Clinical Chemistry, from the client's hand-drawn form: ten tests, each with a result, a unit and a reference range in conventional units and in
/// S.I. units, then Remarks and three signatories (two medical technologists and the pathologist) with their licence numbers.
/// The header, title bar, patient block and Remarks box are the same as on the other forms; the rows flow down from the table.
/// </summary>
internal static class ClinicalChemistryLayout
{
    private const double Left = 51.3;
    private const double Right = 763.3;
    private const double Top = 246.5;
    private const double TestWidth = 150.0;
    private const double HeadingHeight = 21.0;
    private const double RowHeight = 22.0;
    private const double Size = 12.0;

    // The printed order of the six cells: result, unit and reference range, in conventional and then S.I. units.
    private static readonly string[] Cells = ["CResults", "CUnit", "CNValue", "SResults", "SUnit", "SNValue"];
    private static readonly string[] CellNames = ["Result", "Unit", "Reference Range", "Result", "Unit", "Reference Range"];

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHeader(canvas, report.Letterhead);
        PageDrawing.PutTitleBar(canvas, report.Title.ToUpperInvariant());
        PageDrawing.PutPatientBlock(canvas, report);

        var tests = ClinicalChemistryService.Tests;
        var cell = (Right - Left - TestWidth) / Cells.Length;
        var headerBottom = Top + (2 * HeadingHeight);
        var bottom = headerBottom + (tests.Length * RowHeight);
        var line = PageStyle.Standard.Line;

        PageDrawing.PutRect(canvas, Left, Top, Right - Left, bottom - Top, null, Brushes.Black, line);
        PageDrawing.PutRule(canvas, Left + TestWidth, Top + HeadingHeight, Right - Left - TestWidth, line);
        PageDrawing.PutRule(canvas, Left, headerBottom, Right - Left, line);
        for (var i = 1; i < tests.Length; i++)
            PageDrawing.PutRule(canvas, Left, headerBottom + (i * RowHeight), Right - Left, line);

        PageDrawing.PutVerticalRule(canvas, Left + TestWidth, Top, bottom - Top, line);
        PageDrawing.PutVerticalRule(canvas, Left + TestWidth + (3 * cell), Top, bottom - Top, line);
        foreach (var i in new[] { 1, 2, 4, 5 })
            PageDrawing.PutVerticalRule(canvas, Left + TestWidth + (i * cell), Top + HeadingHeight, bottom - Top - HeadingHeight, line);

        PageDrawing.PutText(canvas, "Test", Left, Top + HeadingHeight + 4.0, Size, bold: true, width: TestWidth, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "CONVENTIONAL UNITS", Left + TestWidth, Top + 15.0, Size, bold: true, width: 3 * cell, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "S.I. UNITS", Left + TestWidth + (3 * cell), Top + 15.0, Size, bold: true, width: 3 * cell, alignment: TextAlignment.Center);
        for (var i = 0; i < Cells.Length; i++)
            PageDrawing.PutFit(canvas, CellNames[i], Left + TestWidth + (i * cell) + 2.0, Top + HeadingHeight + 15.0, cell - 4.0, Size, bold: true, center: true);

        var fields = report.Fields ?? new Dictionary<string, string?>();
        for (var r = 0; r < tests.Length; r++)
        {
            var baseline = headerBottom + (r * RowHeight) + 15.0;
            PageDrawing.PutFit(canvas, tests[r].Label, Left + 4.0, baseline, TestWidth - 8.0, Size, bold: true);
            for (var i = 0; i < Cells.Length; i++)
            {
                fields.TryGetValue(tests[r].Name + Cells[i], out var value);
                PageDrawing.PutFit(canvas, value, Left + TestWidth + (i * cell) + 3.0, baseline, cell - 6.0, Size, center: true);
            }
        }

        // Remarks, as on the other forms: a box of fixed size under the table.
        var remarksBottom = PageDrawing.PutRemarks(canvas, report, bottom);

        PageDrawing.PutThreeSignatories(canvas, report, remarksBottom);
    }
}

/// <summary>
/// Clinical Chemistry 2: alkaline phosphatase and AST/SGOT, each with normal values, unit and results in conventional and in system units.
/// The client's printed form is titled "CLINICAL CHEMISTRY" (without the 2), so that is what is printed. Positions are measured from it.
/// </summary>
internal static class ClinicalChemistry2Layout
{
    private static readonly PageStyle Style = PageStyle.Fine;
    private static readonly PageDrawing.PatientValues PatientValues = new(186.5, 513.5, 685.5, 564.0);

    // The left edge of the text in each of the six cells (normal value, unit, results; conventional, then system units).
    private static readonly double[] CellX = [203.5, 301.7, 360.9, 485.9, 584.0, 643.2];
    private static readonly string[] Suffix = ["CNValue", "CUnit", "CResults", "SNValue", "SUnit", "SResults"];

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHeader(canvas, report.Letterhead, Style);
        PageDrawing.PutTitleBar(canvas, "CLINICAL CHEMISTRY", Style);
        PageDrawing.PutPatientBlock(canvas, report, PatientValues, Style);

        const double top = 246.5, bottom = 329.9;
        var line = Style.Line;
        PageDrawing.PutRect(canvas, 51.3, top, 712.0, bottom - top, null, Brushes.Black, line);

        // Rules: under "Conventional" / "System Unit", under the column names, between the two tests.
        PageDrawing.PutRule(canvas, 199.2, 265.5, 564.0, line);
        PageDrawing.PutRule(canvas, 51.7, 285.9, 711.0, line);
        PageDrawing.PutRule(canvas, 51.7, 308.7, 711.0, line);
        PageDrawing.PutVerticalRule(canvas, 198.9, top, bottom - top, line);
        PageDrawing.PutVerticalRule(canvas, 480.7, top, bottom - top, line);
        foreach (var x in new[] { 298.0, 357.2, 581.7, 639.5 })
            PageDrawing.PutVerticalRule(canvas, x, 265.7, bottom - 265.7, line);

        var size = Style.Body;
        PageDrawing.PutText(canvas, "Test", 51.3, 270.4, size, bold: true, width: 147.6, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "Conventional", 198.9, 260.3, size, bold: true, width: 281.8, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "System Unit", 480.7, 260.3, size, bold: true, width: 282.6, alignment: TextAlignment.Center);

        string[] names = ["Normal Values", "Unit", "Results", "Normal Values", "Unit", "Results"];
        for (var i = 0; i < names.Length; i++)
            PageDrawing.PutText(canvas, names[i], CellX[i], 281.5, size, bold: true);

        var fields = report.Fields ?? new Dictionary<string, string?>();
        (string Name, string Label, double LabelBaseline, double ValueBaseline)[] tests =
        [
            ("AlkalinePhosphatase", "Alkaline Phosphatase", 302.0, 301.9),
            ("ASTSGOT", "AST/SGOT", 324.7, 324.3),
        ];
        foreach (var (name, label, labelBaseline, valueBaseline) in tests)
        {
            PageDrawing.PutText(canvas, label, 54.3, labelBaseline, size, bold: true);
            for (var i = 0; i < CellX.Length; i++)
            {
                fields.TryGetValue(name + Suffix[i], out var value);
                var width = i switch { 0 or 3 => 94.0, 1 or 4 => 56.0, _ => 120.0 };
                PageDrawing.PutText(canvas, value, CellX[i], valueBaseline, size, bold: false, width: width);
            }
        }

        PageDrawing.PutFooter(canvas, report, bottom, Style);
    }
}
/// <summary>
/// The Medical Examination Report, printed as Page 2 of the Annual Physical Exam. Like the first APE page it has a centred letterhead and its own
/// person box, and no "computer generated" line; the laboratory/X-ray table and the classification sit side by side, then three text boxes
/// and the physician's signature block. Every position is measured from the client's printed form (one Letter page, Crystal Reports).
/// Every box has a fixed size: text that does not fit is cut off.
/// </summary>
internal static class MedicalExaminationLayout
{
    private static readonly FontFamily Calibri = new("Calibri");
    private static readonly FontFamily Arial = new("Arial");
    private static readonly FontFamily Wingdings = new("Wingdings");

    private const double Center = 425.7; // the letterhead and the title are centred here
    private static Dictionary<string, string?> _v = [];

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        _v = new Dictionary<string, string?>(report.Fields ?? new Dictionary<string, string?>());

        // ---- letterhead and title -------------------------------------------------------------------
        Centered(canvas, report.Letterhead.CompanyName, 42.9, 14, Arial, bold: true);
        Centered(canvas, report.Letterhead.Address, 59.1, 11.9, Arial, bold: false);
        Centered(canvas, report.Letterhead.ContactNumbers, 76.6, 11.9, Arial, bold: false);
        Centered(canvas, report.Letterhead.Email, 92.9, 11.9, Arial, bold: false);
        Centered(canvas, "MEDICAL EXAMINATION REPORT", 115.7, 12, Calibri, bold: true);

        Text(canvas, "Date:", 681.0, 135.9);
        Text(canvas, Value("Date"), 712.0, 135.9, 11.9, Arial, width: 63);
        Line(canvas, 712.0, 139.9, 775.7);

        // ---- person box ---------------------------------------------------------------------------------
        Box(canvas, 31.5, 142.7, 775.7, 184.7);
        Line(canvas, 31.0, 163.7, 776.5);
        Vertical(canvas, 395.9, 142.5, 184.7);
        Vertical(canvas, 145.5, 164.2, 185.0);
        Vertical(canvas, 255.3, 163.9, 184.7);

        Label(canvas, "Name", 36.2, 157.5, 53.5);
        Text(canvas, Value("Name"), 78.4, 157.5, 11.9, Arial, width: 312);
        Label(canvas, "Contact No.", 398.7, 157.5, 448.3);
        Text(canvas, Value("ContactNo"), 471.9, 157.5, 11.9, Arial, width: 300);
        Label(canvas, "Age", 36.7, 178.3, 53.5);
        Text(canvas, Value("Age"), 60.0, 178.3, 11.9, Arial, width: 84);
        Label(canvas, "Gender", 148.5, 178.3, 184.5);
        Text(canvas, Value("Sex"), 191.0, 178.3, 11.9, Arial, width: 62);
        Label(canvas, "Civil Status", 257.7, 178.3, 305.8);
        Text(canvas, Value("CivilStatus"), 313.0, 178.3, 11.9, Arial, width: 80);
        Label(canvas, "Company Name", 400.7, 178.3, 471.4);
        Text(canvas, Value("CompanyName"), 478.0, 178.3, 11.9, Arial, width: 296);

        // ---- laboratory / X-ray results (left) and classification (right) -----------------------------------
        Text(canvas, "V. LABORATORY / X-RAY RESULTS:", 32.5, 200.9);
        Text(canvas, "VI. CLASSIFICATION:", 493.3, 200.9, 12);

        Box(canvas, 33.7, 208.3, 479.8, 404.7);
        foreach (var y in new[] { 229.0, 251.0, 273.9, 296.3, 319.0, 363.0 })
            Line(canvas, 33.0, y, 479.0);

        foreach (var x in new[] { 159.7, 266.3, 373.3 })
            Vertical(canvas, x, 208.5, 405.0);

        (string Label, string? Label2, string Key, string N, string F, double LabelBaseline, double CheckBaseline)[] rows =
        [
            ("Chest X-Ray", null, "ChestXray", "Normal", "With Findings", 222.3, 222.3),
            ("CBC", null, "CBC", "Normal", "With Findings", 245.0, 245.0),
            ("Urinalysis", null, "Urinalysis", "Normal", "With Findings", 267.3, 267.3),
            ("Fecalysis", null, "Fecalysis", "Normal", "With Findings", 290.3, 290.9),
            ("HBsAg", null, "HBsAg", "Non-Reactive", "Reactive", 312.3, 312.3),
            ("Drug Test: METH/THC", "(2 Panel)", "DrugTest2Panel", "Negative", "Positive", 335.0, 335.0),
            ("Drug Test: COC/PCP", "(4 Panel) OPI, AMP", "DrugTest4Panel", "Negative", "Positive", 378.0, 378.6),
        ];
        foreach (var (label, label2, key, n, f, labelBaseline, checkBaseline) in rows)
        {
            Text(canvas, label, 36.7, labelBaseline);
            if (label2 is not null)
                Text(canvas, label2, 36.7, labelBaseline + 16.2);

            var state = Value(key);
            Tick(canvas, 164.2, checkBaseline, state == "N");
            Text(canvas, n, 184.3, labelBaseline);
            Tick(canvas, 272.3, checkBaseline, state == "F");
            Text(canvas, f, 293.7, labelBaseline);
            Text(canvas, Value(key + "Remarks"), 377.0, labelBaseline, 11.9, Arial, width: 100);
        }

        Box(canvas, 491.3, 208.3, 774.7, 404.7);
        foreach (var y in new[] { 249.3, 288.0, 324.7, 365.3 })
            Line(canvas, 491.0, y, 774.5);

        (string Code, string Line1, string? Line2, double Indent, double Baseline)[] classes =
        [
            ("Fit", "A - Fit for employment.", null, 0, 226.0),
            ("Fit2", "B - Fit for employment;", "with minor ailment/defect.", 534.0, 264.7),
            ("Acceptable", "C - Acceptable employment;", "defect may not be easily corrected.", 532.0, 302.0),
            ("Unfit", "D - Unfit for employment.", null, 0, 340.7),
            ("Pending", "PENDING - Incomplete medical laboratory", "exam.", 520.0, 380.0),
        ];
        foreach (var (code, line1, line2, indent, baseline) in classes)
        {
            Tick(canvas, 496.7, baseline, Value("Classification") == code);
            Text(canvas, line1, 520.0, baseline, 12);
            if (line2 is not null)
                Text(canvas, line2, indent, baseline + 16.2, 12);
        }

        // ---- the three text boxes (fixed size; text that does not fit is cut off) ------------------------------
        var shift = 0.0;
        shift += TextBox(canvas, "Medical/Surgical History:", report, "Medical/Surgical History", 430.2, 488.9, 39.2, shift);
        shift += TextBox(canvas, "Assessment:", report, "Assessment", 511.3, 627.3, 38.7, shift);
        shift += TextBox(canvas, "Remarks:", report, "Remarks", 649.7, 708.3, 37.0, shift);

        // ---- who did the assessment, and the physician -------------------------------------------------------
        var foot = 708.3 + shift + 21.4;
        Text(canvas, "Assessment Done By:", 42.7, foot);
        Text(canvas, Value("AssessmentDoneBy"), 162.1, foot, width: 330);
        Text(canvas, "Noted By:", 511.2, foot);

        const double signLeft = 511.2, signWidth = 262.0;
        // Between "Noted By:" and the physician's name (the licence and the line are under the name).
        PageDrawing.PutSignature(canvas, report.Signatories.FirstOrDefault(s => s.List == Application.Entries.EntryFields.Physician), signLeft, signWidth, foot + 31.0, 27.0);
        TextCentered(canvas, Value("PhysicianName"), signLeft, signWidth, foot + 33.5);
        TextCentered(canvas, Value("PhysicianLicense"), signLeft, signWidth, foot + 52.0);
        Line(canvas, signLeft, foot + 58.2, signLeft + signWidth);
        TextCentered(canvas, "Physician in Charge", signLeft, signWidth, foot + 72.8);
    }

    private static string? Value(string name) => _v.TryGetValue(name, out var value) ? value : null;

    /// <summary>
    /// One of the text boxes: the label above it and the box with its text, where it is measured; text that does not fit is cut off.
    /// Returns by how much it grew, which is always 0 (the boxes have a fixed size).
    /// </summary>
    private static double TextBox(Canvas canvas, string label, PrintableReport report, string key, double top, double bottom, double textX, double shift)
    {
        var y = top + shift;
        Text(canvas, label, 35.7, y - 7.5);

        var text = report.ResultTexts.FirstOrDefault(t => t.Label == key)?.Text;
        var block = Block(text, 11.9, Arial, bold: false, italic: false, width: 728);
        var end = bottom + shift;
        PageDrawing.PutClipped(canvas, block, textX, y + 16.7, end - 2.0);
        Box(canvas, 33.7, y, 774.7, end);
        return 0;
    }
    private static TextBlock Block(string? value, double size, FontFamily family, bool bold, bool italic, double? width)
    {
        var block = new TextBlock
        {
            Text = value ?? string.Empty,
            FontFamily = family,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = italic ? FontStyles.Italic : FontStyles.Normal,
            TextWrapping = width is null ? TextWrapping.NoWrap : TextWrapping.Wrap,
            Foreground = Brushes.Black,
        };
        if (width is { } w)
            block.Width = w;

        block.Measure(new Size(width ?? double.PositiveInfinity, double.PositiveInfinity));
        return block;
    }

    private static void Text(Canvas canvas, string? value, double x, double baseline, double size = 10.9, FontFamily? family = null, double? width = null)
    {
        if (string.IsNullOrEmpty(value))
            return;

        var block = Block(value, size, family ?? Calibri, bold: false, italic: false, width);
        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, baseline - PageDrawing.FirstBaseline(block));
        canvas.Children.Add(block);
    }

    private static void TextCentered(Canvas canvas, string? value, double left, double width, double baseline)
    {
        if (string.IsNullOrEmpty(value))
            return;

        var block = Block(value, 10.9, Calibri, bold: false, italic: false, width: width);
        block.TextAlignment = TextAlignment.Center;
        Canvas.SetLeft(block, left);
        Canvas.SetTop(block, baseline - PageDrawing.FirstBaseline(block));
        canvas.Children.Add(block);
    }

    private static void Centered(Canvas canvas, string? value, double baseline, double size, FontFamily family, bool bold)
    {
        if (string.IsNullOrEmpty(value))
            return;

        var block = Block(value, size, family, bold, italic: false, width: 560);
        block.TextAlignment = TextAlignment.Center;
        Canvas.SetLeft(block, Center - 280);
        Canvas.SetTop(block, baseline - PageDrawing.FirstBaseline(block));
        canvas.Children.Add(block);
    }

    /// <summary>A label with its colon drawn separately, where the form puts it.</summary>
    private static void Label(Canvas canvas, string label, double x, double baseline, double colonX)
    {
        Text(canvas, label, x, baseline);
        Text(canvas, ":", colonX, baseline);
    }

    /// <summary>The form's "[ ]" with a check mark inside when ticked.</summary>
    private static void Tick(Canvas canvas, double x, double baseline, bool ticked)
    {
        Text(canvas, "[", x, baseline, 12);
        Text(canvas, "]", x + 13.3, baseline, 12);
        if (!ticked)
            return;

        var mark = Block("ü", 12, Wingdings, bold: false, italic: false, width: null);
        Canvas.SetLeft(mark, x + 3.9);
        Canvas.SetTop(mark, baseline - 0.6 - mark.BaselineOffset);
        canvas.Children.Add(mark);
    }

    private static void Line(Canvas canvas, double x1, double y, double x2) =>
        PageDrawing.PutRect(canvas, x1, y - 0.5, x2 - x1, 1, Brushes.Black, null, 0);

    private static void Vertical(Canvas canvas, double x, double y1, double y2) =>
        PageDrawing.PutRect(canvas, x - 0.5, y1, 1, y2 - y1, Brushes.Black, null, 0);

    private static void Box(Canvas canvas, double x1, double y1, double x2, double y2) =>
        PageDrawing.PutRect(canvas, x1 - 0.5, y1 - 0.5, x2 - x1 + 1, y2 - y1 + 1, null, Brushes.Black, 1);
}
/// <summary>
/// Hematology, from the client's hand-drawn form: ten tests (the white cell differential indented under White Blood Cell Count), each with a result
/// and its reference values (free text, with the unit and any male/female values typed in), then Remarks and three signatories with their licence numbers.
/// The header, title bar, patient block and Remarks box are the same as on the other forms; the rows flow down from the table.
/// </summary>
internal static class HematologyLayout
{
    private const double Left = 51.3;
    private const double Right = 763.3;
    private const double Top = 246.5;
    private const double TestWidth = 200.0;
    private const double ResultWidth = 150.0;
    private const double RowHeight = 22.0;
    private const double Size = 12.0;

    // The white cell differential is written indented under "White Blood Cell Count".
    private static readonly HashSet<string> Indented = ["Neutrophils", "Lymphocytes", "Eosinophils", "Monocytes", "Basophils"];

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHeader(canvas, report.Letterhead);
        PageDrawing.PutTitleBar(canvas, report.Title.ToUpperInvariant());
        PageDrawing.PutPatientBlock(canvas, report);

        var tests = HematologyService.Tests;
        var headerBottom = Top + RowHeight;
        var bottom = headerBottom + (tests.Length * RowHeight);
        var line = PageStyle.Standard.Line;
        var resultX = Left + TestWidth;
        var referenceX = resultX + ResultWidth;

        PageDrawing.PutRect(canvas, Left, Top, Right - Left, bottom - Top, null, Brushes.Black, line);
        for (var i = 0; i < tests.Length; i++)
            PageDrawing.PutRule(canvas, Left, headerBottom + (i * RowHeight), Right - Left, line);

        PageDrawing.PutVerticalRule(canvas, resultX, Top, bottom - Top, line);
        PageDrawing.PutVerticalRule(canvas, referenceX, Top, bottom - Top, line);

        PageDrawing.PutText(canvas, "Tests", Left, Top + 15.0, Size, bold: true, width: TestWidth, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "Results", resultX, Top + 15.0, Size, bold: true, width: ResultWidth, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "Reference Values", referenceX, Top + 15.0, Size, bold: true, width: Right - referenceX, alignment: TextAlignment.Center);

        var fields = report.Fields ?? new Dictionary<string, string?>();
        for (var r = 0; r < tests.Length; r++)
        {
            var (name, label) = tests[r];
            var baseline = headerBottom + (r * RowHeight) + 15.0;
            var indent = Indented.Contains(name) ? 16.0 : 0.0;
            PageDrawing.PutFit(canvas, label, Left + 4.0 + indent, baseline, TestWidth - 8.0 - indent, Size, bold: true);

            fields.TryGetValue(name + "Result", out var result);
            fields.TryGetValue(name + "NormalValue", out var reference);
            PageDrawing.PutFit(canvas, result, resultX + 3.0, baseline, ResultWidth - 6.0, Size, center: true);
            PageDrawing.PutFit(canvas, reference, referenceX + 3.0, baseline, Right - referenceX - 6.0, Size, center: true);
        }

        // Remarks, as on the other forms: a box of fixed size under the table.
        var remarksBottom = PageDrawing.PutRemarks(canvas, report, bottom);

        PageDrawing.PutThreeSignatories(canvas, report, remarksBottom);
    }
}

/// <summary>
/// The annual physical exam ("Medical Examination Report"). Unlike the other forms it has a centred letterhead, no photo box or title bar,
/// and is built from boxed sections in Calibri. Every position, line and size is measured from the client's printed form (one Letter page).
/// Every box has a fixed size: text that does not fit is cut off.
/// </summary>
internal static class AnnualPhysicalExamLayout
{
    private static readonly FontFamily Calibri = new("Calibri");
    private static readonly FontFamily Arial = new("Arial");
    private static readonly FontFamily Wingdings = new("Wingdings");

    private const double Size = 13;
    private const double Small = 10;
    private const string Check = "ü"; // a check mark in Wingdings

    private static Dictionary<string, string?> _v = [];

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        _v = new Dictionary<string, string?>(report.Fields ?? new Dictionary<string, string?>());

        Header(canvas, report.Letterhead);
        PersonBox(canvas);

        // ---- past medical history -------------------------------------------------------------------
        Label(canvas, "PAST MEDICAL HISTORY:", 31.7, 231.4);
        Fill(canvas, 30.5, 212.4, 782.5, 215.1);
        Fill(canvas, 30.2, 237.2, 782.5, 238.5);

        string[,] history =
        {
            { "EYES, EARS, NOSE, THROAT", "ENT", "GASTROENTEROLOGY", "Gastroenterology" },
            { "RESPIRATORY", "Respiratory", "INTEGUMENTARY/SKIN", "IntegumentarySkin" },
            { "CARDIOLOGY", "Cardiology", "PSYCHOLOGY", "Psychology" },
            { "ENDOCRINOLOGY", "Endocrinology", "OB-GYNE/UROLOGY", "OBGyneUrology" },
            { "MUSCULOSKELETAL", "Muscoloskeletal", "INFECTIOUS/COMMUNICABLE", "InfectiousCommunicable" },
            { "NEUROLOGY", "Neurological", "SURGICAL", "Surgical" },
        };
        double[] historyBaselines = [253.5, 271.2, 289.7, 308.4, 327.2, 345.5];
        for (var i = 0; i < history.GetLength(0); i++)
        {
            Text(canvas, history[i, 0], 33.5, historyBaselines[i]);
            Text(canvas, Value(history[i, 1]), 216.9, historyBaselines[i] - 0.3, width: 188);
            Text(canvas, history[i, 2], 411.5, historyBaselines[i]);
            Text(canvas, Value(history[i, 3]), 598.3, historyBaselines[i] - 0.3, width: 182);
        }

        foreach (var y in new[] { 256.1, 275.1, 293.5, 311.7, 329.7, 348.1 })
            Fill(canvas, 30.2, y, 782.5, y + 1.3);

        foreach (var x in new[] { 213.3, 408.0, 596.7 })
            Fill(canvas, x, 238.7, x + 1.4, 348.7);

        // Others (fixed size: text that does not fit is cut off)
        Text(canvas, "OTHERS", 33.5, 363.1);
        var others = Wrapped(canvas, Value("OthersPast"), 79.3, 362.8, 700, Size, 384.2 - 3);
        var s1 = Math.Max(0, others - 384.2 + 3);
        Fill(canvas, 30.2, 237.9, 31.5, 385.2 + s1);
        Fill(canvas, 781.5, 237.2, 782.9, 384.5 + s1);
        Fill(canvas, 30.2, 384.2 + s1, 782.5, 385.5 + s1);

        // ---- medications / allergies / review of systems ----------------------------------------------
        var top2 = 387.1 + s1;
        Fill(canvas, 30.3, top2, 782.3, top2 + 1.3);
        Text(canvas, "MEDICATIONS", 33.5, 402.2 + s1);
        Text(canvas, "ALLERGIES", 411.5, 402.2 + s1);
        var meds = Wrapped(canvas, Value("Medications"), 33.5, 418.4 + s1, 368, Size, 421.4 + s1 - 3);
        var allergies = Wrapped(canvas, Value("Allergies"), 411.5, 418.4 + s1, 366, Size, 421.4 + s1 - 3);
        var s2 = Math.Max(0, Math.Max(meds, allergies) - (421.4 + s1) + 3);

        var mid = 421.4 + s1 + s2;
        Fill(canvas, 30.9, mid, 782.0, mid + 1.3);
        Fill(canvas, 408.0, top2 + 0.4, 409.3, mid + 0.1);

        Text(canvas, "REVIEW OF SYSTEMS", 33.5, 437.3 + s1 + s2);
        var ros = Wrapped(canvas, Value("ReviewOfSystems"), 149.3, 437.0 + s1 + s2, 630, Size, 461.7 + s1 + s2 - 3);
        var s3 = Math.Max(0, ros - (461.7 + s1 + s2) + 3);

        var bottom2 = 461.7 + s1 + s2 + s3;
        Fill(canvas, 30.2, bottom2, 782.3, bottom2 + 1.4);
        Fill(canvas, 30.2, top2 + 0.4, 31.5, bottom2 + 1.2);
        Fill(canvas, 781.5, top2 + 0.4, 782.9, bottom2 + 1.2);

        var S = s1 + s2 + s3;

        // ---- present medical history -------------------------------------------------------------------
        Fill(canvas, 30.2, 466.9 + S, 782.2, 469.5 + S);
        Label(canvas, "PRESENT MEDICAL HISTORY:", 31.7, 483.4 + S);
        Fill(canvas, 30.0, 488.5 + S, 781.8, 489.9 + S);
        Fill(canvas, 30.2, 489.5 + S, 31.5, 527.5 + S);
        Fill(canvas, 781.5, 489.4 + S, 782.9, 527.4 + S);
        Fill(canvas, 30.2, 506.7 + S, 782.0, 508.1 + S);
        Fill(canvas, 30.2, 526.4 + S, 782.0, 527.7 + S);

        Text(canvas, "Smoking:", 32.8, 504.2 + S);
        YesNo(canvas, Value("IsSmoking"), 504.2 + S, 505.9 + S);
        Text(canvas, "Since when:", 284.8, 504.2 + S);
        Text(canvas, Value("SmokingSinceWhen"), 352.0, 503.9 + S, width: 55);
        Text(canvas, "# of Sticks per day:", 413.5, 504.2 + S);
        Text(canvas, Value("NumberOfSticksPerDay"), 516.0, 503.9 + S, width: 60);

        Text(canvas, "Drinking (Alcoholic Beverages):", 32.8, 522.5 + S);
        YesNo(canvas, Value("IsDrinking"), 522.5 + S, 524.3 + S);
        Text(canvas, "Since when:", 284.8, 522.5 + S);
        Text(canvas, Value("DrinkingSinceWhen"), 352.0, 522.2 + S, width: 55);
        Text(canvas, "# of Bottles:", 413.5, 522.5 + S);
        Text(canvas, Value("NumberOfBottles"), 480.0, 522.2 + S, width: 80);
        Option(canvas, "Daily", 578.9, 522.5 + S, 524.3 + S, Value("DrinkingFrequency") == "Daily", 564.4);
        Option(canvas, "Weekly", 649.5, 522.5 + S, 524.3 + S, Value("DrinkingFrequency") == "Weekly", 635.0);
        Option(canvas, "Occasional", 721.5, 522.5 + S, 524.3 + S, Value("DrinkingFrequency") == "Occasional", 707.0);

        Text(canvas, "LMP (First day of last menstrual period):", 31.7, 541.7 + S);
        Text(canvas, Value("LMP"), 251.2, 541.4 + S, width: 138);
        Fill(canvas, 251.2, 545.5 + S, 392.2, 546.9 + S);
        Fill(canvas, 409.0, 545.5 + S, 425.0, 546.9 + S);
        Fill(canvas, 499.5, 545.5 + S, 515.5, 546.9 + S);
        Text(canvas, "Regular", 425.3, 541.7 + S);
        Text(canvas, "Irregular", 516.0, 541.7 + S);
        if (Value("LMPType") == "Regular")
            Mark(canvas, 410.5, 543.4 + S);
        else if (Value("LMPType") == "Irregular")
            Mark(canvas, 501.0, 543.4 + S);

        Fill(canvas, 30.2, 547.4 + S, 782.0, 548.7 + S);

        // ---- vital signs and visual acuity ---------------------------------------------------------------
        Fill(canvas, 30.2, 547.5 + S, 31.5, 630.2 + S);
        foreach (var x in new[] { 130.2, 345.5, 444.2, 781.5 })
            Fill(canvas, x, 547.5 + S, x + 1.4, 630.2 + S);

        Fill(canvas, 182.2, 548.2 + S, 183.5, 630.2 + S);
        Fill(canvas, 234.2, 548.2 + S, 235.5, 630.2 + S);
        Fill(canvas, 30.2, 565.1 + S, 782.0, 566.4 + S);
        Fill(canvas, 533.5, 565.7 + S, 534.9, 630.4 + S);
        Fill(canvas, 635.5, 565.7 + S, 636.9, 630.4 + S);
        Fill(canvas, 583.7, 566.2 + S, 585.0, 630.9 + S);
        Fill(canvas, 30.2, 587.4 + S, 346.7, 588.7 + S);
        Fill(canvas, 445.2, 587.4 + S, 637.0, 588.7 + S);
        Fill(canvas, 31.0, 628.7 + S, 782.0, 630.1 + S);

        Text(canvas, "Vital Signs", 32.2, 562.1 + S);
        Text(canvas, "1st", 134.9, 562.1 + S);
        Text(canvas, "2nd", 186.2, 562.1 + S);
        Text(canvas, "Measurements", 236.2, 562.1 + S);
        Text(canvas, "BMI Category", 347.5, 562.1 + S);
        Text(canvas, "Visual Acuity", 446.9, 562.1 + S);

        Text(canvas, "BP Reading (mm/Hg)", 32.2, 578.5 + S, Small);
        Text(canvas, Value("BP1st"), 134.9, 577.7 + S, Small, width: 45);
        Text(canvas, Value("BP2nd"), 185.3, 577.7 + S, Small, width: 45);
        Text(canvas, "Cardiac Rate (bpm)", 32.2, 601.8 + S, Small);
        Text(canvas, Value("CardiacRate1st"), 134.5, 600.9 + S, Small, width: 45);
        Text(canvas, Value("CardiacRate2nd"), 185.8, 601.1 + S, Small, width: 45);
        Text(canvas, "Height (feet):", 236.5, 578.5 + S, Small);
        Text(canvas, Value("Height"), 297.5, 577.7 + S, Small, width: 45);
        Text(canvas, "Weight (Kg):", 236.2, 601.8 + S, Small);
        Text(canvas, Value("Weight"), 298.5, 601.1 + S, Small, width: 45);
        Text(canvas, Value("BMICategory"), 348.8, 593.8 + S, Small, width: 93);

        Text(canvas, "Right Eye", 537.8, 577.1 + S, Small);
        Text(canvas, "Left Eye", 589.1, 577.1 + S, Small);
        Text(canvas, "Far w/ eyeglasses", 446.9, 601.7 + S, Small);
        Text(canvas, "Far w/o eyeglasses", 446.9, 620.4 + S, Small);
        Text(canvas, Value("VARightEyeWGlasses"), 538.5, 601.7 + S, Small, width: 44);
        Text(canvas, Value("VALeftEyeWGlasses"), 589.0, 601.7 + S, Small, width: 44);
        Text(canvas, Value("VARightEyeWOGlasses"), 538.5, 620.4 + S, Small, width: 44);
        Text(canvas, Value("VALeftEyeWOGlasses"), 589.0, 620.4 + S, Small, width: 44);

        Text(canvas, "Normal", 657.5, 578.7 + S, Small);
        Text(canvas, "EOR", 657.5, 594.7 + S, Small);
        Text(canvas, "Corrected with", 657.5, 610.0 + S, Small);
        Text(canvas, "eyeglasses/contact lenses", 657.5, 623.1 + S, Small);
        switch (Value("VisualAcuity"))
        {
            case "Normal":
                Mark(canvas, 639.5, 582.8 + S);
                break;
            case "EOR":
                Mark(canvas, 639.5, 598.8 + S);
                break;
            case "Corrected":
                Mark(canvas, 639.5, 614.1 + S);
                break;
        }

        // ---- physical examination -----------------------------------------------------------------------
        Label(canvas, "PHYSICAL EXAMINATION:", 31.7, 648.5 + S);
        Text(canvas, "N - Normal or None; F - With Findings, if with Findings, describe", 31.7, 666.5 + S);

        Fill(canvas, 30.2, 670.4 + S, 31.5, 785.2 + S);
        Fill(canvas, 30.2, 670.4 + S, 782.0, 671.7 + S);
        Fill(canvas, 781.5, 670.4 + S, 782.9, 785.2 + S);
        foreach (var x in new[] { 225.7, 251.5, 277.5, 481.5, 506.9, 533.5, 729.7, 755.7 })
            Fill(canvas, x, 671.1 + S, x + 1.4, 784.7 + S);

        foreach (var y in new[] { 689.1, 707.7, 727.1, 745.7, 764.4, 783.7 })
            Fill(canvas, 31.2, y + S, 781.9, y + 1.4 + S);

        double[] headerX = [234.1, 261.3, 490.1, 516.5, 738.1, 764.0];
        string[] headerText = ["N", "F", "N", "F", "N", "F"];
        for (var i = 0; i < headerX.Length; i++)
            Text(canvas, headerText[i], headerX[i], 685.7 + S);

        (string Label, string Field)[][] groups =
        [
            [("Skin", "Skin"), ("Head, Scalp", "HeadScalp"), ("Eyes", "Eyes"), ("Ears", "Ears"), ("Nose", "Nose")],
            [("Teeth, Tonsils, Throat, Pharynx", "TeethTonsilsThroatPharynx"), ("Neck, Lymph Nodes, Thyroid", "NeckLymphNodesThyroid"),
             ("Thorax, Breast", "ThoraxBreast"), ("Heart, Lungs", "HeartLungs"), ("Abdomen, Liver, Spleen", "AbdomenLiverSpleen")],
            [("Inguinal Area, Genitals, Anus", "InguinalAreaGenitalsAnus"), ("Extremities, Spine", "ExtremetiesSpine"), ("Tattoo", "Tattoo"),
             ("Mass, Cyst", "MassCyst"), ("Others", "OthersPE")],
        ];
        double[] labelX = [33.0, 281.0, 537.0];
        double[] nX = [232.0, 487.4, 736.1];
        double[] fX = [258.2, 514.0, 762.5];
        double[] rowText = [704.4, 723.5, 743.1, 761.1, 780.4];
        double[] rowMark = [706.2, 725.7, 744.7, 763.7, 782.7];
        for (var g = 0; g < groups.Length; g++)
        {
            for (var r = 0; r < groups[g].Length; r++)
            {
                Text(canvas, groups[g][r].Label, labelX[g], rowText[r] + S);
                var state = Value(groups[g][r].Field);
                if (state == "N")
                    Mark(canvas, nX[g], rowMark[r] + S);
                else if (state == "F")
                    Mark(canvas, fX[g], rowMark[r] + S);
            }
        }

        // ---- findings (fixed size: text that does not fit is cut off) ---------------------------------------
        Text(canvas, "Findings:", 33.3, 801.9 + S);
        var findings = Wrapped(canvas, Value("Findings"), 86.5, 801.6 + S, 690, Size, 827.9 + S - 6);
        var s4 = Math.Max(0, findings - (827.9 + S) + 6);
        PageDrawing.PutRect(canvas, 30.2, 787.2 + S, 752.7, 41.4 + s4, null, Brushes.Black, 1.33);
        var T = S + s4;

        // ---- consent, signatures, who took the measurements ----------------------------------------------------
        Italic(canvas, "I certify that the answers and statements I provided are all true and correct to the best of my knowledge, and I understand that ", 849.2 + T);
        Italic(canvas, "non-disclosure and/or misdeclaration of any of the above items from part of my application and/or may be use for any administrative ", 865.4 + T);
        Italic(canvas, "action, I also give my consent for a thorough physical examination.", 881.6 + T);
        Italic(canvas, $"I hereby authorized {report.Letterhead.CompanyName}, to share and transmit my medical record and results to our HR department/clinic.", 906.5 + T);

        Fill(canvas, 31.3, 942.5 + T, 346.0, 943.9 + T);
        Fill(canvas, 466.0, 945.2 + T, 780.7, 946.5 + T);
        Text(canvas, "Applicant’s/Employee’s Signature over Printed Name", 49.9, 957.9 + T);
        Text(canvas, "Physician", 599.0, 960.5 + T);

        Text(canvas, "Vital Signs Done By:", 31.3, 987.7 + T);
        Text(canvas, Value("VitalSignsBy"), 193.7, 987.4 + T, width: 159);
        Fill(canvas, 193.7, 990.0 + T, 352.9, 991.3 + T);
        Text(canvas, "Height and Weight Done By:", 31.3, 1006.7 + T);
        Text(canvas, Value("HeightWeightBy"), 193.7, 1006.4 + T, width: 159);
        Fill(canvas, 193.7, 1008.7 + T, 352.9, 1010.0 + T);
    }

    private static string? Value(string name) => _v.TryGetValue(name, out var value) ? value : null;

    private static void Header(Canvas canvas, ReportLetterhead letterhead)
    {
        Centered(canvas, letterhead.CompanyName, 42.7, 16, Arial, bold: true);
        Centered(canvas, letterhead.Address, 60.5, Size, Arial, bold: false);
        Centered(canvas, letterhead.ContactNumbers, 78.0, Size, Arial, bold: false);
        Centered(canvas, letterhead.Email, 94.3, Size, Arial, bold: false);
        Centered(canvas, "MEDICAL EXAMINATION REPORT", 123.4, 14, Calibri, bold: true);

        Text(canvas, "Date:", 686.0, 138.0);
        Text(canvas, Value("Date"), 717.0, 137.7, width: 64);
        Fill(canvas, 717.0, 142.7, 781.5, 144.1);
    }

    private static void PersonBox(Canvas canvas)
    {
        Fill(canvas, 30.5, 147.3, 782.5, 148.6);
        Fill(canvas, 30.2, 147.9, 31.5, 207.3);
        Fill(canvas, 345.9, 148.3, 347.2, 207.3);
        Fill(canvas, 548.2, 148.6, 549.5, 207.3);
        Fill(canvas, 781.5, 148.6, 782.9, 207.3);
        Fill(canvas, 30.5, 185.9, 782.5, 187.3);
        Fill(canvas, 103.9, 186.1, 105.2, 206.4);
        Fill(canvas, 233.9, 186.5, 235.2, 206.9);
        Fill(canvas, 30.5, 205.9, 782.5, 207.3);

        Text(canvas, "Name:", 32.7, 161.7);
        Text(canvas, Value("Name"), 74.5, 161.4, width: 268);
        Text(canvas, "Company Name:", 348.3, 161.7);
        Text(canvas, Value("CompanyName"), 348.3, 178.9, width: 196);
        Text(canvas, "Department/Agency:", 550.7, 161.7);
        Text(canvas, Value("DepartmentOrAgency"), 550.7, 178.9, width: 228);

        Text(canvas, "Age:", 32.0, 201.1);
        Text(canvas, (Value("Age") ?? string.Empty).Replace(" years old", string.Empty).Replace(" year old", string.Empty), 58.5, 200.8);
        Text(canvas, "Birth Date:", 108.0, 201.1);
        Text(canvas, Value("BirthDate"), 167.5, 201.4, width: 64);
        Text(canvas, "Gender:", 236.5, 201.1);
        Text(canvas, Value("Sex"), 281.5, 200.8, width: 62);
        Text(canvas, "Civil Status:", 348.3, 201.1);
        Text(canvas, Value("CivilStatus"), 413.9, 200.8, width: 132);
        Text(canvas, "Contact No.:", 550.0, 201.1);
        Text(canvas, Value("ContactNo"), 622.5, 200.8, width: 158);
    }

    // ---- small drawing helpers --------------------------------------------------------------------------

    private static void Fill(Canvas canvas, double x1, double y1, double x2, double y2) =>
        PageDrawing.PutRect(canvas, x1, y1, x2 - x1, y2 - y1, Brushes.Black, null, 0);

    private static TextBlock Block(string? value, double size, FontFamily family, bool bold, bool italic, double? width, TextAlignment alignment = TextAlignment.Left)
    {
        var block = new TextBlock
        {
            Text = value ?? string.Empty,
            FontFamily = family,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = italic ? FontStyles.Italic : FontStyles.Normal,
            TextAlignment = alignment,
            TextWrapping = width is null ? TextWrapping.NoWrap : TextWrapping.Wrap,
            Foreground = Brushes.Black,
        };
        if (width is { } w)
            block.Width = w;

        block.Measure(new Size(width ?? double.PositiveInfinity, double.PositiveInfinity));
        return block;
    }

    private static TextBlock Place(Canvas canvas, TextBlock block, double x, double baseline)
    {
        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, baseline - PageDrawing.FirstBaseline(block));
        canvas.Children.Add(block);
        return block;
    }

    private static void Text(Canvas canvas, string? value, double x, double baseline, double size = Size, double? width = null)
    {
        if (!string.IsNullOrEmpty(value))
            Place(canvas, Block(value, size, Calibri, bold: false, italic: false, width: width), x, baseline);
    }

    private static void Label(Canvas canvas, string value, double x, double baseline) => Text(canvas, value, x, baseline);

    private static void Italic(Canvas canvas, string value, double baseline) =>
        Place(canvas, Block(value, Size, Calibri, bold: false, italic: true, width: null), 31.3, baseline);

    private static void Centered(Canvas canvas, string? value, double baseline, double size, FontFamily family, bool bold)
    {
        if (!string.IsNullOrEmpty(value))
            Place(canvas, Block(value, size, family, bold, italic: false, width: ReportDocumentBuilder.PageWidth, alignment: TextAlignment.Center), 0, baseline);
    }

    /// <summary>
    /// Wrapped text whose first line sits on <paramref name="firstBaseline"/>, cut off at a whole line above <paramref name="bottom"/> (the boxes of the
    /// form have a fixed size); returns where its last line ends.
    /// </summary>
    private static double Wrapped(Canvas canvas, string? value, double x, double firstBaseline, double width, double size, double bottom)
    {
        if (string.IsNullOrWhiteSpace(value))
            return 0;

        var block = PageDrawing.PutClipped(canvas, Block(value, size, Calibri, bold: false, italic: false, width: width), x, firstBaseline, bottom);
        return Canvas.GetTop(block) + (double.IsNaN(block.Height) ? block.DesiredSize.Height : block.Height);
    }

    private static void Mark(Canvas canvas, double x, double baseline) =>
        Place(canvas, Block(Check, 16, Wingdings, bold: false, italic: false, width: null), x, baseline);

    private static void YesNo(Canvas canvas, string? answer, double textBaseline, double markBaseline)
    {
        Text(canvas, "No", 215.5, textBaseline);
        Text(canvas, "Yes", 254.7, textBaseline);
        if (answer == "No")
            Mark(canvas, 201.0, markBaseline);
        else if (answer == "Yes")
            Mark(canvas, 240.2, markBaseline);
    }

    private static void Option(Canvas canvas, string text, double x, double textBaseline, double markBaseline, bool selected, double markX)
    {
        Text(canvas, text, x, textBaseline);
        if (selected)
            Mark(canvas, markX, markBaseline);
    }
}/// <summary>
/// Physical Examination: the client's printed "LABORATORY RESULTS" sheet. A centred letterhead with the logo, the company, patient, age and sex lines,
/// then boxes placed as on the sheet: the complete blood count beside the blood typing, urinalysis beside fecalysis (each with its own date), the Others box
/// and the two signatories. The positions are scaled from a photo of the sheet (not a scan), so they are close but not exact; the labels are as printed.
/// </summary>
internal static class PhysicalExaminationLayout
{
    private static readonly PageStyle Style = PageStyle.Fine;
    private const double Left = 32.0;
    private const double Right = 784.0;
    private const double Size = 11.5;

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        var fields = report.Fields ?? new Dictionary<string, string?>();
        string? F(string name) => fields.TryGetValue(name, out var v) ? v : null;
        var line = Style.Line;

        PutLetterhead(canvas, report.Letterhead);

        // Company, patient, age and sex on their lines
        PageDrawing.PutText(canvas, "Company Name:", Left, 148.0, Size, bold: true);
        PageDrawing.PutRule(canvas, 150.0, 151.0, 320.0, line);
        PageDrawing.PutFit(canvas, PageDrawing.Line(report, "Company/Physician"), 154.0, 147.0, 312.0, Size);
        PageDrawing.PutText(canvas, "Patient Name:", Left, 166.0, Size, bold: true);
        PageDrawing.PutRule(canvas, 150.0, 169.0, 320.0, line);
        PageDrawing.PutFit(canvas, PageDrawing.Line(report, "Patient Name"), 154.0, 165.0, 312.0, Size);
        PageDrawing.PutText(canvas, "Age:", 484.0, 166.0, Size, bold: true);
        PageDrawing.PutRule(canvas, 516.0, 169.0, 80.0, line);
        PageDrawing.PutFit(canvas, PageDrawing.Line(report, "Age"), 520.0, 165.0, 74.0, Size);
        PageDrawing.PutText(canvas, "Sex:", 612.0, 166.0, Size, bold: true);
        PageDrawing.PutRule(canvas, 642.0, 169.0, 142.0, line);
        PageDrawing.PutFit(canvas, PageDrawing.Line(report, "Sex"), 646.0, 165.0, 134.0, Size);

        PageDrawing.PutText(canvas, report.Title.ToUpperInvariant(), Left, 204.0, 14.0, bold: true, width: Right - Left, alignment: TextAlignment.Center);

        DrawBloodCount(canvas, F, line);
        DrawBloodTyping(canvas, F, line);
        DrawUrinalysis(canvas, F, line);
        DrawFecalysis(canvas, F, line);

        // Others: a box of fixed size across the page; text that does not fit is cut off
        PageDrawing.PutRect(canvas, Left, 776.0, Right - Left, 62.0, null, Brushes.Black, line);
        PageDrawing.PutText(canvas, "OTHERS:", Left + 4.0, 791.0, Size, bold: true);
        PageDrawing.PutClipped(canvas, F("Others"), Left + 70.0, 791.0, Right - Left - 78.0, 776.0 + 62.0 - 3.0, Size);

        PutSignatories(canvas, report, line);
    }

    /// <summary>The logo and the company block, centred as on the sheet.</summary>
    private static void PutLetterhead(Canvas canvas, ReportLetterhead letterhead)
    {
        if (ImageLoader.FromBytes(letterhead.Logo) is { } logo)
        {
            var image = new Image { Source = logo, Width = 84, Height = 84, Stretch = Stretch.Uniform };
            Canvas.SetLeft(image, Left + 8.0);
            Canvas.SetTop(image, 34.0);
            canvas.Children.Add(image);
        }

        // The company block is centred in the space to the right of the logo; a long name is set smaller so it never runs into the logo.
        const double textLeft = Left + 104.0, width = Right - textLeft;
        PageDrawing.PutFit(canvas, letterhead.CompanyName, textLeft, 59.0, width, 20.0, bold: true, center: true);
        var y = 80.0;
        foreach (var text in new[] { letterhead.SubCompanyName, letterhead.Address, letterhead.ContactNumbers, letterhead.Email })
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;

            PageDrawing.PutFit(canvas, text, textLeft, y, width, 10.5, center: true);
            y += 15.0;
        }
    }

    /// <summary>A section's date strip: "Date:" and the date, and the section's name at the right when it has one.</summary>
    private static void PutDateStrip(Canvas canvas, double x, double y, double width, double height, string? date, string? title, double line)
    {
        PageDrawing.PutRect(canvas, x, y, width, height, null, Brushes.Black, line);
        PageDrawing.PutText(canvas, "Date:", x + 4.0, y + height - 6.0, Size, bold: true);
        PageDrawing.PutText(canvas, date, x + 40.0, y + height - 6.0, Size, bold: false);
        if (title is not null)
            PageDrawing.PutText(canvas, title, x, y + height - 6.0, Size, bold: true, width: width - 6.0, alignment: TextAlignment.Right);
    }

    private static void DrawBloodCount(Canvas canvas, Func<string, string?> f, double line)
    {
        const double x = Left, width = 340.0, resultX = 288.0, normalX = 150.0;
        PutDateStrip(canvas, x, 212.0, width, 19.0, f("CbcDate"), null, line);
        PageDrawing.PutRect(canvas, x, 231.0, width, 21.0, null, Brushes.Black, line);
        PageDrawing.PutText(canvas, "COMPLETE BLOOD COUNT", x, 246.0, 12.0, bold: true, width: width, alignment: TextAlignment.Center);

        // header: normal values and the patient result
        PageDrawing.PutRect(canvas, x, 252.0, width, 25.0, null, Brushes.Black, line);
        PageDrawing.PutVerticalRule(canvas, resultX, 252.0, 283.0, line);
        PageDrawing.PutText(canvas, "NORMAL VALUES", x, 268.0, 10.0, bold: false, width: resultX - x, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "PATIENT", resultX, 262.0, 9.5, bold: false, width: x + width - resultX, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "RESULT", resultX, 273.0, 9.5, bold: false, width: x + width - resultX, alignment: TextAlignment.Center);

        // One box for the table and a rule between the tests (a box around every row would draw the shared lines twice).
        const double tableTop = 277.0, tableBottom = 535.0;
        PageDrawing.PutRect(canvas, x, tableTop, width, tableBottom - tableTop, null, Brushes.Black, line);
        var y = tableTop;
        foreach (var (name, label, gendered) in PhysicalExaminationFields.CbcTests)
        {
            var rows = gendered ? 3 : (name == "WBCCount" ? 2 : 1);
            var height = gendered ? 52.0 : (name == "WBCCount" ? 32.0 : 20.3);
            if (y > tableTop)
                PageDrawing.PutRule(canvas, x, y, width, line);

            // the tests under WHITE BLOOD CELL COUNT are indented like Male / Female
            PageDrawing.PutText(canvas, label, x + (rows == 1 ? 24.0 : 3.0), y + (rows == 1 ? 14.0 : 13.0), 10.0, bold: false);
            var result = f(name + "Result");
            if (gendered)
            {
                PageDrawing.PutText(canvas, "Male:", x + 24.0, y + 30.0, 9.5, bold: false);
                PageDrawing.PutFit(canvas, f(name + "NValue"), normalX, y + 30.0, resultX - normalX - 4.0, 10.0);
                PageDrawing.PutText(canvas, "Female:", x + 24.0, y + 46.0, 9.5, bold: false);
                PageDrawing.PutFit(canvas, f(name + "FemaleNValue"), normalX, y + 46.0, resultX - normalX - 4.0, 10.0);
            }
            else if (name == "WBCCount")
            {
                PageDrawing.PutFit(canvas, f(name + "NValue"), x + 12.0, y + 28.0, resultX - x - 16.0, 10.0);
            }
            else
            {
                PageDrawing.PutFit(canvas, f(name + "NValue"), normalX, y + 14.0, resultX - normalX - 4.0, 10.0);
            }

            PageDrawing.PutFit(canvas, result, resultX + 3.0, y + (rows == 1 ? 14.0 : 15.0), x + width - resultX - 6.0, Size, center: true);
            y += height;
        }

        PageDrawing.PutVerticalRule(canvas, resultX, tableTop, tableBottom - tableTop, line);
    }

    private static void DrawBloodTyping(Canvas canvas, Func<string, string?> f, double line)
    {
        const double x = 382.0, width = 402.0;
        PutDateStrip(canvas, x, 212.0, width, 24.0, f("BloodTypingDate"), null, line);
        PageDrawing.PutRect(canvas, x, 238.0, width, 297.0, null, Brushes.Black, line);
        PageDrawing.PutRule(canvas, x, 285.0, width, line);
        PageDrawing.PutText(canvas, "Blood Typing:", x + 4.0, 256.0, Size, bold: false);
        PageDrawing.PutFit(canvas, f("BloodTyping"), x + 100.0, 256.0, width - 108.0, Size);
        PageDrawing.PutText(canvas, "Rh Typing:", x + 4.0, 276.0, Size, bold: false);
        PageDrawing.PutFit(canvas, f("RhTyping"), x + 100.0, 276.0, width - 108.0, Size);

        // The blood typing notes fill the unlabelled space under the rule (500 characters at most, so they stay inside the box).
        PageDrawing.PutFlow(canvas, f("BloodTypingNotes"), x + 4.0, 303.0, width - 8.0, Size);
    }

    private static void DrawUrinalysis(Canvas canvas, Func<string, string?> f, double line)
    {
        const double x = Left, width = 451.0, splitX = 258.0, top = 556.0, rowHeight = 22.0;
        PutDateStrip(canvas, x, top, width, 19.0, f("UrinalysisDate"), "URINALYSIS", line);
        var left = new (string Name, string Label)[]
        {
            ("UrineColor", "Color:"), ("UrineAppearance", "Appearance:"), ("UrineReaction", "Reaction:"), ("UrineSPGravity", "SP. Gravity:"),
            ("UrineAlbumin", "Albumin:"), ("UrineSugar", "Sugar:"), ("UrinePusCells", "Pus Cells:"), ("UrineRedCells", "Red Cells:"),
        };
        var right = new (string Name, string Label)[]
        {
            ("UrineMucusThreads", "Mucus Threads:"), ("UrineEpithelialCells", "Epithelial Cells:"), ("UrineAmorphousUratesPO4", "Amorphous Urates/PO4:"),
            ("UrineBacteria", "Bacteria:"), ("UrineCrystals", "Crystals:"), ("UrineCasts", "Casts:"),
        };

        var rowsTop = top + 19.0;
        PageDrawing.PutRect(canvas, x, rowsTop, width, left.Length * rowHeight, null, Brushes.Black, line);
        PageDrawing.PutVerticalRule(canvas, x + splitX, rowsTop, left.Length * rowHeight, line);
        for (var i = 1; i < left.Length; i++)
            PageDrawing.PutRule(canvas, x, rowsTop + (i * rowHeight), splitX, line);

        for (var i = 0; i < left.Length; i++)
        {
            var baseline = rowsTop + (i * rowHeight) + 15.0;
            PageDrawing.PutText(canvas, left[i].Label, x + 4.0, baseline, 10.5, bold: false);
            PageDrawing.PutFit(canvas, f(left[i].Name), x + 86.0, baseline, splitX - 90.0, Size);
        }

        for (var i = 1; i <= right.Length; i++)
            PageDrawing.PutRule(canvas, x + splitX, rowsTop + (i * rowHeight), width - splitX, line);

        for (var i = 0; i < right.Length; i++)
        {
            var baseline = rowsTop + (i * rowHeight) + 15.0;
            PageDrawing.PutText(canvas, right[i].Label, x + splitX + 4.0, baseline, 10.5, bold: false);
            PageDrawing.PutFit(canvas, f(right[i].Name), x + splitX + 124.0, baseline, width - splitX - 128.0, Size);
        }

        var othersTop = rowsTop + (right.Length * rowHeight);
        PageDrawing.PutText(canvas, "Others:", x + splitX + 4.0, othersTop + 15.0, 10.5, bold: false);
        PageDrawing.PutFlow(canvas, f("UrineOthers"), x + splitX + 56.0, othersTop + 15.0, width - splitX - 60.0, 10.5);
    }

    private static void DrawFecalysis(Canvas canvas, Func<string, string?> f, double line)
    {
        const double x = 493.0, width = 291.0, top = 556.0;
        PutDateStrip(canvas, x, top, width, 19.0, f("FecalysisDate"), "FECALYSIS", line);
        const double bottom = 575.0 + 176.0;
        PageDrawing.PutRect(canvas, x, 575.0, width, bottom - 575.0, null, Brushes.Black, line);
        PageDrawing.PutRule(canvas, x, 597.0, width, line);
        PageDrawing.PutRule(canvas, x, 619.0, width, line);
        PageDrawing.PutText(canvas, "Color:", x + 4.0, 590.0, 10.5, bold: false);
        PageDrawing.PutFit(canvas, f("FecalysisColor"), x + 90.0, 590.0, width - 96.0, Size);
        PageDrawing.PutText(canvas, "Consistency:", x + 4.0, 612.0, 10.5, bold: false);
        PageDrawing.PutFit(canvas, f("FecalysisConsistency"), x + 90.0, 612.0, width - 96.0, Size);
        PageDrawing.PutText(canvas, "RESULT:", x + 4.0, 634.0, 10.5, bold: false);
        PageDrawing.PutFlow(canvas, f("FecalysisResult"), x + 60.0, 634.0, width - 66.0, Size);
    }

    /// <summary>The two signatories: a line each with the name above it and the caption under it.</summary>
    private static void PutSignatories(Canvas canvas, PrintableReport report, double line)
    {
        var slots = new[] { (X: 40.0, Width: 290.0), (X: 457.0, Width: 298.0) };
        for (var i = 0; i < report.Signatories.Count && i < slots.Length; i++)
        {
            var (x, width) = slots[i];
            PageDrawing.PutSignature(canvas, report.Signatories[i], x, width, 899.0 - PageDrawing.SignatureAboveName, 40.0);
            PageDrawing.PutFit(canvas, report.Signatories[i].Name, x, 899.0, width, Size, bold: true, center: true);
            PageDrawing.PutRule(canvas, x, 905.0, width, line);
            PageDrawing.PutText(canvas, report.Signatories[i].Role, x, 920.0, 12.0, bold: false, width: width, alignment: TextAlignment.Center);
        }
    }
}
/// <summary>
/// Clinical Microscopy, from the client's hand-drawn form: a urine examination in three parts (physical, chemical, microscopic), each test with a result and a
/// reference range, then Remarks and three signatories with their licence numbers. The header, title bar, patient block and Remarks box are the same as on the
/// other forms; the part headings are bold rows of the table.
/// </summary>
internal static class ClinicalMicroscopyLayout
{
    private const double Left = 51.3;
    private const double Right = 763.3;
    private const double Top = 246.5;
    private const double TestWidth = 250.0;
    private const double ResultWidth = 190.0;
    private const double RowHeight = 20.0;
    private const double HeaderHeight = 21.0;
    private const double Size = 12.0;

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHeader(canvas, report.Letterhead);
        PageDrawing.PutTitleBar(canvas, report.Title.ToUpperInvariant());
        PageDrawing.PutPatientBlock(canvas, report);

        var sections = ClinicalMicroscopyFields.Sections;
        var rowCount = sections.Sum(s => s.Tests.Count + 1);
        var bottom = Top + HeaderHeight + (rowCount * RowHeight);
        var line = PageStyle.Standard.Line;
        var resultX = Left + TestWidth;
        var referenceX = resultX + ResultWidth;

        PageDrawing.PutRect(canvas, Left, Top, Right - Left, bottom - Top, null, Brushes.Black, line);
        PageDrawing.PutText(canvas, "Tests", Left, Top + 15.0, Size, bold: true, width: TestWidth, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "Result", resultX, Top + 15.0, Size, bold: true, width: ResultWidth, alignment: TextAlignment.Center);
        PageDrawing.PutText(canvas, "Reference Ranges", referenceX, Top + 15.0, Size, bold: true, width: Right - referenceX, alignment: TextAlignment.Center);
        PageDrawing.PutRule(canvas, Left, Top + HeaderHeight, Right - Left, line);
        PageDrawing.PutVerticalRule(canvas, resultX, Top, HeaderHeight, line);
        PageDrawing.PutVerticalRule(canvas, referenceX, Top, HeaderHeight, line);

        var fields = report.Fields ?? new Dictionary<string, string?>();
        var y = Top + HeaderHeight;
        foreach (var section in sections)
        {
            // the part heading is a row across the table, ruled above and below
            PageDrawing.PutText(canvas, "* " + section.Title, Left + 4.0, y + 14.0, Size, bold: true);
            y += RowHeight;
            PageDrawing.PutRule(canvas, Left, y, Right - Left, line);

            var testsTop = y;
            foreach (var test in section.Tests)
            {
                var baseline = y + 14.0;
                PageDrawing.PutFit(canvas, test.Label, Left + 24.0, baseline, TestWidth - 28.0, Size);
                fields.TryGetValue(test.ResultColumn, out var result);
                var reference = test.HasReference && fields.TryGetValue(test.ReferenceColumn, out var value) ? value : null;
                PageDrawing.PutFit(canvas, result, resultX + 3.0, baseline, ResultWidth - 6.0, Size, center: true);
                PageDrawing.PutFit(canvas, reference, referenceX + 3.0, baseline, Right - referenceX - 6.0, Size, center: true);
                y += RowHeight;
            }

            PageDrawing.PutVerticalRule(canvas, resultX, testsTop, y - testsTop, line);
            PageDrawing.PutVerticalRule(canvas, referenceX, testsTop, y - testsTop, line);
            if (y < bottom)
                PageDrawing.PutRule(canvas, Left, y, Right - Left, line);
        }

        // Remarks, as on the other forms: a box of fixed size under the table.
        var remarksBottom = PageDrawing.PutRemarks(canvas, report, bottom);

        PageDrawing.PutThreeSignatories(canvas, report, remarksBottom);
    }
}

/// <summary>
/// The Chest X-ray Radiologic Report, after the client's printed sheet: the letterhead and yellow title bar of the other forms, then the patient block of
/// the sheet (File No, Name, Company on the left; Date, Age and Sex on the right) closed by a rule, the centred FINDINGS heading, the examination, the
/// findings text, the impression, and the radiologist alone at the bottom right (name underlined, "Radiologist / Sonologist" under it; no licence and
/// no note). Always a whole Letter sheet, with the body set larger than on the other forms. Every box has a fixed size: text that does not fit is cut off.
/// </summary>
internal static class ChestXrayLayout
{
    private const double Left = 52.7;
    private const double Right = 762.7;
    private const double LabelSize = 14.0;
    private const double BodySize = 15.0;
    private const double TextLeft = 110.0;
    private const double FindingsBottom = 700.0;
    private const double ImpressionBaseline = 740.0;
    private const double ImpressionValueLeft = 290.0;
    private const double ImpressionBottom = 800.0;
    private const double SignatoryLeft = 440.0;
    private const double NameBaseline = 900.0;

    public static void Draw(Canvas canvas, PrintableReport report)
    {
        PageDrawing.PutHeader(canvas, report.Letterhead);
        PageDrawing.PutTitleBar(canvas, report.Title.ToUpperInvariant());

        var fields = report.Fields ?? new Dictionary<string, string?>();
        string? F(string name) => fields.TryGetValue(name, out var value) ? value : null;

        // ---- patient block: three rows, each value in its own column (set smaller, then cut off when too long) ----
        const double gap = 8.0, middle = 505.0;
        double[] rows = [266.0, 290.0, 314.0];
        PutPair(canvas, "FILE NO:", F(ChestXrayFields.FileNo), Left, 150.0, middle - gap, rows[0]);
        PutPair(canvas, "NAME:", PageDrawing.Line(report, "Patient Name"), Left, 150.0, middle - gap, rows[1]);
        PutPair(canvas, "COMPANY:", PageDrawing.Line(report, "Company/Physician"), Left, 150.0, middle - gap, rows[2]);
        PutPair(canvas, "DATE:", PageDrawing.Line(report, "Date Requested"), middle, 570.0, Right, rows[0]);
        PutPair(canvas, "AGE:", PageDrawing.Line(report, "Age"), middle, 570.0, 650.0 - gap, rows[1]);
        PutPair(canvas, "SEX:", PageDrawing.Line(report, "Sex"), 650.0, 700.0, Right, rows[1]);
        PageDrawing.PutRule(canvas, 50.3, 328.0, Right - 50.3, 2.0);

        // ---- findings ----
        PageDrawing.PutText(canvas, "FINDINGS", 50.3, 368.0, 16.0, bold: true, width: 712.4, alignment: TextAlignment.Center);

        var examination = F(ChestXrayFields.Examination);
        if (!string.IsNullOrWhiteSpace(examination) && !examination.TrimEnd().EndsWith(':'))
            examination = examination.TrimEnd() + ":";
        PageDrawing.PutFit(canvas, examination, TextLeft, 414.0, Right - TextLeft, BodySize, bold: true);

        PageDrawing.PutClipped(canvas, F(ChestXrayFields.Findings), TextLeft, 450.0, Right - TextLeft, FindingsBottom, BodySize);

        PageDrawing.PutText(canvas, "Impression:", TextLeft - 10.0, ImpressionBaseline, BodySize, bold: true);
        PageDrawing.PutClipped(canvas, F(ChestXrayFields.Impression), ImpressionValueLeft, ImpressionBaseline, Right - ImpressionValueLeft, ImpressionBottom, BodySize, bold: true);

        // ---- the radiologist, bottom right ----
        if (report.Signatories.FirstOrDefault() is { } radiologist)
        {
            const double width = Right - SignatoryLeft;
            PageDrawing.PutSignature(canvas, radiologist, SignatoryLeft, width, NameBaseline - PageDrawing.SignatureAboveName, 60.0);
            PutUnderlinedFit(canvas, radiologist.Name, SignatoryLeft, NameBaseline, width, BodySize);
            PageDrawing.PutText(canvas, radiologist.Role, SignatoryLeft, NameBaseline + 22.0, LabelSize, bold: false, width: width, alignment: TextAlignment.Center);
        }
    }

    /// <summary>A bold label and its value on one row; the value stays between <paramref name="valueX"/> and <paramref name="right"/>.</summary>
    private static void PutPair(Canvas canvas, string label, string? value, double x, double valueX, double right, double baseline)
    {
        PageDrawing.PutText(canvas, label, x, baseline, LabelSize, bold: true);
        PageDrawing.PutFit(canvas, value, valueX, baseline, right - valueX, LabelSize);
    }

    /// <summary>The radiologist's name, bold and underlined as on the sheet, centred in its column and set smaller (to 9 px) when it is too wide.</summary>
    private static void PutUnderlinedFit(Canvas canvas, string? text, double x, double baseline, double width, double size)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        while (size > 9.0 && PageDrawing.Text(text, size, bold: true).DesiredSize.Width > width)
            size -= 0.5;

        var block = PageDrawing.Text(text, size, bold: true, width, TextAlignment.Center);
        block.TextDecorations = TextDecorations.Underline;
        PageDrawing.PutClipped(canvas, block, x, baseline, maxLines: 1);
    }
}
