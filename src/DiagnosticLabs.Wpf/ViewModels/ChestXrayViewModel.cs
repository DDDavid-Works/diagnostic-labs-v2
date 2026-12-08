using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.Entries;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Wpf.Services;
using Microsoft.Extensions.Logging;

namespace DiagnosticLabs.Wpf.ViewModels;

/// <summary>
/// The Chest X-ray Radiologic Report: the file number, the examination (picked from a list or typed), the findings (typed, or put in from saved
/// texts) and the impression (picked from a list or typed), signed by the radiologist alone. The examination, findings, impression and radiologist
/// have saved defaults, so a normal chest needs no typing. No Remarks, as on the client's sheet.
/// </summary>
public partial class ChestXrayViewModel(
    IServiceRunner runner,
    IDialogService dialogs,
    ICurrentUser user,
    IEntryBuilderDialog entryBuilder,
    IReportPreviewDialog preview,
    ILogger<ChestXrayViewModel> logger)
    : LabResultViewModel<IChestXrayService, ChestXrayDetails, ChestXrayInput>(
        runner, dialogs, user, entryBuilder, preview, ModuleIds.ChestXray, "Chest X-ray", logger)
{
    [ObservableProperty]
    private string? _fileNo;

    [ObservableProperty]
    private string? _findings;

    public ChoiceField Examination { get; } = new(ChestXrayFields.Examination, "Examination", EntryFields.ChestXrayExamination);

    public ChoiceField Impression { get; } = new(ChestXrayFields.Impression, "Impression", EntryFields.ChestXrayImpression);

    /// <summary>The saved findings texts (a normal chest, and whatever the client adds).</summary>
    public TemplateOptions FindingsTemplates { get; } = new();

    /// <summary>The Radiologist list; the one picked is saved as the header's Pathologist.</summary>
    public ObservableCollection<string> Radiologists { get; } = [];

    public string RadiologistRole => ChestXrayFields.RadiologistRole;

    protected override IEnumerable<ChoiceField> ChoiceFields => [Examination, Impression];

    protected override EntryField RemarksField => EntryFields.ChestXrayRemarks;

    protected override async Task OnInitializeAsync()
    {
        await base.OnInitializeAsync();
        await LoadOwnListsAsync();
    }

    protected override async Task ReloadChoicesAsync()
    {
        await base.ReloadChoicesAsync();
        await LoadOwnListsAsync();
    }

    private async Task LoadOwnListsAsync()
    {
        var radiologists = await Call<IEntryService, IReadOnlyList<SingleLineEntry>>(s => s.GetEntriesAsync(EntryFields.Radiologist));
        Replace(Radiologists, radiologists.Select(r => r.Value));

        FindingsTemplates.Apply ??= text => Findings = text;
        var findings = await Call<IEntryService, Result<MultiLineEntryList>>(s => s.GetMultiLineAsync(EntryFields.ChestXrayFindings, ModuleId));
        FindingsTemplates.Replace(findings.IsSuccess ? findings.Value.Items : []);
    }

    [RelayCommand(CanExecute = nameof(CanEditLists))]
    private Task EditRadiologistListAsync() => EditSingleLineAsync(EntryFields.Radiologist);

    [RelayCommand(CanExecute = nameof(CanEditLists))]
    private Task EditFindingsTemplatesAsync() => EditMultiLineAsync(EntryFields.ChestXrayFindings);

    protected override ChestXrayInput BuildInput()
    {
        var values = new Dictionary<string, string?>
        {
            [ChestXrayFields.FileNo] = FileNo,
            [ChestXrayFields.Examination] = Examination.Value,
            [ChestXrayFields.Findings] = Findings,
            [ChestXrayFields.Impression] = Impression.Value,
        };

        // The sheet prints no licence number, so none is saved with the radiologist.
        return new ChestXrayInput(Id, BuildHeader() with { PathologistLicense = null }, new ChestXrayData(values), RowVersion);
    }

    protected override void ShowFields(ChestXrayDetails d)
    {
        ShowHeader(d.Header, d.Photo);
        FileNo = d.Data.Value(ChestXrayFields.FileNo);
        Examination.Value = d.Data.Value(ChestXrayFields.Examination);
        Findings = d.Data.Value(ChestXrayFields.Findings);
        Impression.Value = d.Data.Value(ChestXrayFields.Impression);
        RowVersion = d.RowVersion;
    }

    protected override void ResetDetail()
    {
        FileNo = null;
        Findings = null;
    }

    // The file number is per person; the examination and impression are choice fields (their defaults come with them).
    protected override IEnumerable<DefaultField> ExtraDefaultFields() =>
        [new DefaultField(ChestXrayFields.Findings, () => Findings, v => Findings = v)];

    protected override Task<Result<PrintableReport>> GetPrintableAsync(long id) =>
        Call<IChestXrayService, Result<PrintableReport>>(s => s.GetPrintableAsync(id));
}
