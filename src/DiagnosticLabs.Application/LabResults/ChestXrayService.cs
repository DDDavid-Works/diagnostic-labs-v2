using System.Reflection;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.Entries;
using DiagnosticLabs.Domain.Lab;
using DiagnosticLabs.Domain.Lab.Reports;

namespace DiagnosticLabs.Application.LabResults;

/// <summary>
/// The fields of the Chest X-ray Radiologic Report, described once: the service saves and validates them, the screen and its saved defaults use the
/// same names, and the page design reads them by name. Each name is a column of <see cref="ChestXrayReport"/>.
/// </summary>
public static class ChestXrayFields
{
    public const string FileNo = nameof(ChestXrayReport.FileNo);
    public const string Examination = nameof(ChestXrayReport.Examination);
    public const string Findings = nameof(ChestXrayReport.Findings);
    public const string Impression = nameof(ChestXrayReport.Impression);

    /// <summary>What the radiologist is called under the name on the printout.</summary>
    public const string RadiologistRole = "Radiologist / Sonologist";

    /// <summary>Every field with its longest value.</summary>
    public static readonly IReadOnlyList<(string Name, string Label, int MaxLength)> All =
    [
        (FileNo, "File No", 50),
        (Examination, "Examination", 100),
        (Findings, "Findings", 2000),
        (Impression, "Impression", 300),
    ];
}

/// <summary>The values of a Chest X-ray by column name (<c>FileNo</c>, <c>Findings</c>...); a value that is not listed is empty.</summary>
public sealed record ChestXrayData(IReadOnlyDictionary<string, string?> Values)
{
    public static ChestXrayData Empty { get; } = new(new Dictionary<string, string?>());

    public string? Value(string column) => Values.TryGetValue(column, out var value) ? value : null;
}

public sealed record ChestXrayDetails(long Id, LabResultHeader Header, ChestXrayData Data, byte[]? Photo, byte[] RowVersion) : IHasId;

public sealed record ChestXrayInput(long Id, LabResultHeader Header, ChestXrayData Data, byte[]? RowVersion) : ICrudInput;

public interface IChestXrayService : ICrudService<LabResultListItem, ChestXrayDetails, ChestXrayInput>, ILabResultPrinting;

/// <summary>
/// The Chest X-ray Radiologic Report: a file number, the examination, the findings and the impression, signed by the radiologist alone (the header's
/// Pathologist, picked from the Radiologist list). As on the client's sheet there is no Remarks, no licence number and no note under the name.
/// A form of its own, billed through the Chest X-ray service.
/// </summary>
public sealed class ChestXrayService(IAppDbContext db, ICurrentUser currentUser, IClock clock)
    : LabResultService<ChestXrayInput, ChestXrayDetails, ChestXrayReport>(db, currentUser, clock, ModuleIds.ChestXray, "Chest X-ray", LabReportType.ChestXray),
      IChestXrayService
{
    private static readonly Dictionary<string, PropertyInfo> Columns = ChestXrayFields.All
        .ToDictionary(f => f.Name, f => typeof(ChestXrayReport).GetProperty(f.Name)!);

    protected override string Title => "Radiologic Report";

    protected override string ResultName => "Chest X-ray";

    protected override ReportLayout Layout => ReportLayout.ChestXray;

    protected override string FooterText => string.Empty;

    protected override LabResultHeader HeaderOf(ChestXrayInput input) => input.Header;

    protected override IEnumerable<string> ValidateDetail(ChestXrayInput input)
    {
        var errors = new List<string>();
        foreach (var (name, label, max) in ChestXrayFields.All)
            Max(errors, input.Data.Value(name), max, label);

        return errors;
    }

    protected override void ApplyDetail(ChestXrayReport e, ChestXrayInput input)
    {
        foreach (var (column, property) in Columns)
            property.SetValue(e, Clean(input.Data.Value(column)));
    }

    private static Dictionary<string, string?> ValuesOf(ChestXrayReport e) => Columns.ToDictionary(c => c.Key, c => (string?)c.Value.GetValue(e));

    protected override ChestXrayDetails BuildDetails(LabReport report, LabResultHeader header, ChestXrayReport e) =>
        new(report.Id, header, new ChestXrayData(ValuesOf(e)), report.Photo?.Content, report.RowVersion);

    // Only the radiologist signs, and the sheet prints no licence number.
    protected override IReadOnlyList<PrintSignatory> Signatories(LabReport report, ChestXrayReport detail) =>
        [new PrintSignatory(ChestXrayFields.RadiologistRole, report.Pathologist, null, EntryFields.Radiologist)];

    // The page places every value at its own spot, so it reads them by name.
    protected override IReadOnlyList<PrintLine> ResultLines(ChestXrayReport detail) => [];

    protected override IReadOnlyList<PrintText> ResultTexts(ChestXrayReport detail) => [];

    protected override IReadOnlyDictionary<string, string?> PrintFields(LabReport report, ChestXrayReport e) => ValuesOf(e);
}
