using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Board;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.Lookups;
using DiagnosticLabs.Application.Registrations;
using DiagnosticLabs.Domain.Catalog;
using DiagnosticLabs.Wpf.Printing;
using DiagnosticLabs.Wpf.Services;
using Microsoft.Extensions.Logging;

namespace DiagnosticLabs.Wpf.ViewModels;

/// <summary>
/// One result form of a registration on the home screen: whether its result has been made, and a click that opens it. A service whose result
/// can go in more than one form (Urinalysis on its own form or on the Physical Examination sheet) always asks which, so a record can be made in both.
/// </summary>
public sealed class HomeChip(BoardService service, long registrationId, bool canUse, IReadOnlyList<BoardFormChoice> choices)
{
    public string Name { get; } = service.Name;

    public bool IsMade { get; } = service.ResultCount > 0;

    public int Count { get; } = service.ResultCount;

    public int? ModuleId { get; } = service.ModuleId;

    public long RegistrationId { get; } = registrationId;

    public long RegistrationServiceId { get; } = service.RegistrationServiceId;

    public long? LatestResultId { get; } = service.LatestResultId;

    /// <summary>The result the chip opens: the latest result, or the registration's sheet when this section is not on it yet (null: a new result).</summary>
    public long? OpenResultId { get; } = service.OpenResultId ?? service.LatestResultId;

    /// <summary>Set when the result goes in a section of the Physical Examination sheet.</summary>
    public FormSection? Section { get; } = service.Section;

    /// <summary>The forms this user can choose from (empty when there is no choice to make).</summary>
    public IReadOnlyList<BoardFormChoice> Choices { get; } = choices;

    /// <summary>A form that is not built yet, or one the user may not use, is shown but cannot be opened.</summary>
    public bool CanOpen { get; } = canUse && service.CanOpen;

    public string Caption => Count > 1 ? $"{Name}  x{Count}" : Name;

    private string Where => Section is null ? string.Empty : " on the Physical Examination sheet";

    public string ToolTip => !service.CanOpen
        ? (service.ModuleId is null ? "No result form for this service" : "This form is not available in the new app yet")
        : !CanOpen ? "You do not have access to this form"
        : Choices.Count > 1 ? (IsMade ? "Open the saved result or enter one in the other form: " : "Choose where to enter the result: ") + string.Join(" or ", Choices.Select(c => c.FormName))
        : IsMade ? "Open the result" + Where + (Count > 1 ? " (the latest of " + Count + ")" : string.Empty) : "Make the result" + Where;
}

/// <summary>One registration on the home screen.</summary>
public sealed class HomeRow(BoardItem item, IReadOnlyList<HomeChip> chips, bool canPay, bool canPrint = false)
{
    public long RegistrationId { get; } = item.RegistrationId;

    public string PatientName { get; } = item.PatientName;

    public string Code { get; } = item.RegistrationCode;

    public string DateText { get; } = item.Date.ToString("dd MMM yyyy");

    public string CompanyName { get; } = item.CompanyName ?? string.Empty;

    /// <summary>"(Batch: name)", shown after the company in a lighter text; empty without a batch.</summary>
    public string BatchText { get; } = string.IsNullOrWhiteSpace(item.BatchName) ? string.Empty : $"(Batch: {item.BatchName.Trim()})";

    /// <summary>The company and batch on one line (the tooltip of a line too long for the row).</summary>
    public string Details => string.Join(" ", new[] { CompanyName, BatchText }.Where(s => s.Length > 0));

    public IReadOnlyList<HomeChip> Chips { get; } = chips;

    // A registration charged to its company has nothing to pay at the counter, so its Pay button is hidden.
    public bool ShowPay { get; } = item.Payment.State != PaymentState.Charged;

    public bool CanPay { get; } = canPay && item.Payment.State != PaymentState.Charged;

    /// <summary>The registration slip (a receipt of the patient and the services), for people who may print on Patient Registration.</summary>
    public bool CanPrint { get; } = canPrint;

    public PaymentState PaymentState { get; } = item.Payment.State;

    public string PaymentText { get; } = item.Payment.State switch
    {
        PaymentState.Paid => "Paid",
        PaymentState.Charged => "Charged to company",
        PaymentState.Partial => $"Partial: {item.Payment.Paid:N2} of {item.Payment.Due:N2}",
        _ => $"Unpaid: {item.Payment.Due:N2}",
    };
}

/// <summary>
/// The first screen after signing in: today's registrations (or any day, company, name or status), each with its payment state and the
/// result forms its services call for, so the next step of a visit is one click away. Paged, newest first.
/// </summary>
public partial class HomeViewModel(
    IServiceRunner runner,
    ICurrentUser user,
    INavigationService navigation,
    IDialogService dialogs,
    IReportPreviewDialog preview,
    ILogger<HomeViewModel> logger) : ViewModelBase(logger)
{
    private static readonly LookupOption AnyCompany = new(0, "(all companies)");

    private int _searchVersion;
    private bool _loadingFilters;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private long _companyId;

    [ObservableProperty]
    private DateTime? _dateFrom = DateTime.Today;

    [ObservableProperty]
    private DateTime? _dateTo = DateTime.Today;

    [ObservableProperty]
    private StatusChoice _status = StatusChoices[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDisplay), nameof(CanGoPrevious), nameof(CanGoNext))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDisplay), nameof(CanGoNext))]
    private int _totalPages = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDisplay), nameof(HasNoRows))]
    private int _totalCount;

    [ObservableProperty]
    private int _pageSize = 20;

    public static IReadOnlyList<StatusChoice> StatusChoices { get; } =
    [
        new(BoardStatus.All, "All registrations"),
        new(BoardStatus.Unpaid, "Unpaid"),
        new(BoardStatus.ResultsPending, "Results pending"),
    ];

    public IReadOnlyList<int> PageSizes { get; } = [10, 20, 50, 100];

    public ObservableCollection<LookupOption> Companies { get; } = [];

    public ObservableCollection<HomeRow> Rows { get; } = [];

    public string PageDisplay => $"Page {Page} of {TotalPages} ({TotalCount} registration{(TotalCount == 1 ? string.Empty : "s")})";

    public bool CanGoPrevious => Page > 1;

    public bool CanGoNext => Page < TotalPages;

    public bool HasNoRows => TotalCount == 0;

    public string EmptyText => DateFrom == DateTime.Today && DateTo == DateTime.Today && string.IsNullOrWhiteSpace(SearchText) && CompanyId == 0 && Status.Value == BoardStatus.All
        ? "No registrations yet today."
        : "No registration matches. Widen the dates or clear the filters.";

    // Typing in the search box searches after a short pause; the other filters search at once.
    partial void OnSearchTextChanged(string value)
    {
        if (_loadingFilters)
            return;

        var version = ++_searchVersion;
        _ = DebouncedSearchAsync(version);
    }

    private async Task DebouncedSearchAsync(int version)
    {
        await Task.Delay(350).ConfigureAwait(false);
        if (version != _searchVersion)
            return;

        // The list belongs to the screen, so the search always runs on the UI thread.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
            await SearchAsync();
        else
            await dispatcher.InvokeAsync(() => SearchAsync()).Task.Unwrap();
    }

    partial void OnCompanyIdChanged(long value) => SearchNow();

    partial void OnDateFromChanged(DateTime? value) => SearchNow();

    partial void OnDateToChanged(DateTime? value) => SearchNow();

    partial void OnStatusChanged(StatusChoice value) => SearchNow();

    partial void OnPageSizeChanged(int value) => SearchNow();

    private void SearchNow()
    {
        if (_loadingFilters)
            return;

        _searchVersion++;
        _ = SearchAsync();
    }

    [RelayCommand]
    private async Task InitializeAsync()
    {
        var companies = await runner.RunAsync<IReferenceLookups, IReadOnlyList<LookupOption>>(s => s.GetCompaniesAsync());
        Companies.Clear();
        Companies.Add(AnyCompany);
        foreach (var company in companies)
            Companies.Add(company);

        await SearchAsync();
    }

    /// <summary>Searches again from the first page (also used to refresh after a result or a payment was saved elsewhere).</summary>
    [RelayCommand]
    private Task SearchAsync() => RunAsync(() =>
    {
        Page = 1;
        return LoadPageAsync();
    });

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(LoadPageAsync);

    [RelayCommand]
    private Task NextPageAsync() => RunAsync(() =>
    {
        if (CanGoNext)
            Page++;
        return LoadPageAsync();
    });

    [RelayCommand]
    private Task PreviousPageAsync() => RunAsync(() =>
    {
        if (CanGoPrevious)
            Page--;
        return LoadPageAsync();
    });

    /// <summary>Back to today's registrations with no other filter.</summary>
    [RelayCommand]
    private void Today()
    {
        _loadingFilters = true;
        try
        {
            SearchText = string.Empty;
            CompanyId = 0;
            DateFrom = DateTime.Today;
            DateTo = DateTime.Today;
            Status = StatusChoices[0];
        }
        finally
        {
            _loadingFilters = false;
        }

        SearchNow();
    }

    /// <summary>Every day (no date limit).</summary>
    [RelayCommand]
    private void AllDays()
    {
        _loadingFilters = true;
        try
        {
            DateFrom = null;
            DateTo = null;
        }
        finally
        {
            _loadingFilters = false;
        }

        SearchNow();
    }

    [RelayCommand]
    private void OpenChip(HomeChip? chip)
    {
        if (chip is not { CanOpen: true })
            return;

        if (chip.Choices.Count > 0)
            ChooseAndOpen(chip);
        else if (chip.ModuleId is { } moduleId)
            navigation.OpenResult(moduleId, chip.RegistrationId, chip.OpenResultId, chip.Section);
    }

    // Urinalysis and Fecalysis go on their own form or on the Physical Examination sheet, and a record may be wanted in both, so the chip always
    // asks: each answer opens the result saved in that form, or starts one there. Nothing is kept about the choice.
    private void ChooseAndOpen(HomeChip chip)
    {
        var choices = chip.Choices;
        var choice = choices[0];
        if (choices.Count > 1)
        {
            int suggested;
            if (choices.Any(c => c.ResultId is not null))
            {
                // the form with the latest saved result: opening it is the usual reason to click
                suggested = choices.ToList().FindIndex(c => c.ResultId == choices.Max(x => x.ResultId));
            }
            else
            {
                var row = Rows.FirstOrDefault(r => r.RegistrationId == chip.RegistrationId);
                var sheetInUse = choices.Any(c => c.SheetId is not null)
                    || (row?.Chips.Any(c => c.Section is not null && c.ModuleId is not null && c.Choices.Count == 0) ?? false);
                suggested = sheetInUse ? Math.Max(0, choices.ToList().FindIndex(c => c.Section is not null)) : 0;
            }

            var picked = dialogs.Choose(
                chip.IsMade
                    ? $"The {chip.Name} result is saved. Open it, or enter one in the other form as well?"
                    : $"Where do you want to enter the {chip.Name} result?",
                chip.Name,
                [.. choices.Select(c => new ChoiceOption(c.FormName, c.ResultId is not null, c.ResultId is not null ? "Open the saved result" : "Enter a result here"))],
                suggested);
            if (picked is not { } index)
                return;

            choice = choices[index];
        }

        navigation.OpenResult(choice.ModuleId, chip.RegistrationId, choice.OpenResultId, choice.Section);
    }

    [RelayCommand]
    private void Pay(HomeRow? row)
    {
        if (row is { CanPay: true })
            navigation.OpenPayment(row.RegistrationId);
    }

    /// <summary>Prints the registration slip (the same receipt as on Patient Registration).</summary>
    [RelayCommand]
    private Task PrintSlipAsync(HomeRow? row) => RunAsync(async () =>
    {
        if (row is not { CanPrint: true })
            return;

        var id = row.RegistrationId;
        var result = await runner.RunAsync<IRegistrationService, Result<RegistrationSlipData>>(s => s.GetSlipAsync(id));
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        preview.Show(RegistrationSlipDocumentBuilder.Build(result.Value), "Registration Slip", $"Registration {result.Value.RegistrationCode} {result.Value.PatientName}");
    });

    private async Task LoadPageAsync()
    {
        var search = new BoardSearch(
            SearchText,
            CompanyId == 0 ? null : CompanyId,
            DateFrom is { } from ? DateOnly.FromDateTime(from) : null,
            DateTo is { } to ? DateOnly.FromDateTime(to) : null,
            Status.Value,
            Page,
            PageSize);

        var result = await runner.RunAsync<IRegistrationBoardService, Result<PagedResult<BoardItem>>>(s => s.SearchAsync(search));
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        var paged = result.Value;
        if (paged.Page > paged.TotalPages)
        {
            // e.g. the last page emptied after a refresh
            Page = paged.TotalPages;
            await LoadPageAsync();
            return;
        }

        ClearMessage();
        Rows.Clear();
        var canPay = user.Can(ModuleIds.Payments, ModuleAction.Create) || user.Can(ModuleIds.Payments, ModuleAction.Edit);
        var canPrint = user.Can(ModuleIds.PatientRegistrations, ModuleAction.Print);
        foreach (var item in paged.Items)
        {
            var chips = item.Services.Select(s =>
            {
                // opening a saved result needs access to its form; starting one needs "create" (or "edit" to add a section to a sheet that exists)
                var choices = (s.Choices ?? []).Where(c => c.ResultId is not null ? user.CanAccess(c.ModuleId) : CanStart(c.ModuleId, c.SheetId)).ToList();
                return new HomeChip(s, item.RegistrationId, s.NeedsChoice ? choices.Count > 0 : CanUse(s), choices);
            }).ToList();
            Rows.Add(new HomeRow(item, chips, canPay, canPrint));
        }

        TotalCount = paged.TotalCount;
        TotalPages = paged.TotalPages;
        Page = paged.Page;
        OnPropertyChanged(nameof(EmptyText));
    }

    // Starting a result needs "create" in that form; opening one that was made needs only access to it, and entering a section on a sheet
    // that exists needs "edit".
    private bool CanUse(BoardService service) =>
        service.ModuleId is { } id && (service.ResultCount > 0 ? user.CanAccess(id) : CanStart(id, service.OpenResultId));

    private bool CanStart(int moduleId, long? existingSheetId) =>
        user.Can(moduleId, existingSheetId is null ? ModuleAction.Create : ModuleAction.Edit);
}

public sealed record StatusChoice(BoardStatus Value, string Name);
