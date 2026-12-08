using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Billing;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.Entries;
using DiagnosticLabs.Application.Lookups;
using DiagnosticLabs.Application.Payments;
using DiagnosticLabs.Application.Refunds;
using DiagnosticLabs.Wpf.Printing;
using DiagnosticLabs.Wpf.Services;
using Microsoft.Extensions.Logging;

namespace DiagnosticLabs.Wpf.ViewModels;

/// <summary>
/// Refunds, laid out like Payments: find the registration (by code, or by typing a name), tick the tests that will not be done, and give back what each
/// came to after the discount (or less). The refunded tests leave Home and the result forms. A saved refund prints a slip for the patient to sign.
/// </summary>
public partial class RefundsViewModel(
    IServiceRunner runner,
    IDialogService dialogs,
    ICurrentUser user,
    IReportPreviewDialog preview,
    IEntryBuilderDialog entryBuilder,
    ILogger<RefundsViewModel> logger)
    : CrudViewModel<IRefundService, RefundListItem, RefundDetails, RefundInput>(
        runner, dialogs, user, ModuleIds.Refunds, "Refunds", "Refund", hasActiveFlag: false, logger)
{
    private static readonly LookupOption AnyCompany = new(0, "(any company)");

    private readonly ILogger _log = logger;
    private readonly IDialogService _dialogs = dialogs;

    // While true, field changes come from loading or resetting the form.
    private bool _loading;
    private int _suggestVersion;
    private int _registrationVersion;

    // The lines of the refund being shown, ticked once its registration has loaded.
    private IReadOnlyList<RefundLineInput> _savedLines = [];

    // ----- the registration -----
    [ObservableProperty]
    private string _findText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRegistration), nameof(CanChangeRegistration), nameof(AmountDue), nameof(Paid), nameof(RefundedBefore), nameof(RegistrationNote), nameof(CanRefund))]
    private RefundRegistration? _registration;

    [ObservableProperty]
    private RegistrationMatch? _selectedSuggestion;

    // ----- the refund -----
    [ObservableProperty]
    private DateTime? _refundDate = DateTime.Today;

    [ObservableProperty]
    private string _reason = string.Empty;

    [ObservableProperty]
    private string _number = string.Empty;

    // ----- list filters -----
    [ObservableProperty]
    private long _companyFilterId;

    [ObservableProperty]
    private DateTime? _dateFilter;

    public ObservableCollection<LookupOption> FilterCompanies { get; } = [];

    public ObservableCollection<RegistrationMatch> Suggestions { get; } = [];

    /// <summary>The registration's tests, each with a tick and the amount given back for it.</summary>
    public ObservableCollection<RefundTestRow> Tests { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    public bool HasRegistration => Registration is not null;

    /// <summary>A saved refund stays with its registration; a new one can be pointed at another.</summary>
    public bool CanChangeRegistration => IsNew && HasRegistration;

    /// <summary>A registration with a balance, charged to a company or not paid can not be refunded.</summary>
    public bool CanRefund => Registration is { Blocked: null };

    public decimal AmountDue => Registration?.AmountDue ?? 0m;

    public decimal Paid => Registration?.Paid ?? 0m;

    /// <summary>Given back by the other refunds on this registration.</summary>
    public decimal RefundedBefore => Registration?.RefundedBefore ?? 0m;

    public decimal Total => Tests.Where(t => t.IsSelected).Sum(t => BillingMath.Round(t.Amount));

    public string RegistrationNote => Registration?.Blocked ?? string.Empty;

    public bool CanPrintSlip => !IsNew && CurrentUser.Can(ModuleIds.Refunds, ModuleAction.Print);

    protected override string CurrentName => Registration is null ? "this refund" : $"the refund for {Registration.RegistrationCode}";

    protected override void OnRecordChanged()
    {
        OnPropertyChanged(nameof(CanChangeRegistration));
        OnPropertyChanged(nameof(CanPrintSlip));
        PrintSlipCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ reactions

    partial void OnFindTextChanged(string value)
    {
        if (!_loading)
            Fire(() => SuggestAsync(value));
    }

    partial void OnSelectedSuggestionChanged(RegistrationMatch? value)
    {
        if (value is not null)
            Fire(() => PickRegistrationAsync(value.Id));
    }

    partial void OnCompanyFilterIdChanged(long value) => SearchAgain();

    partial void OnDateFilterChanged(DateTime? value) => SearchAgain();

    private void SearchAgain()
    {
        if (!_loading)
            Fire(() => SearchCommand.ExecuteAsync(null));
    }

    protected override CrudSearch CreateSearch() => new RefundSearch(
        SearchText,
        CompanyFilterId == 0 ? null : CompanyFilterId,
        DateFilter is { } d ? DateOnly.FromDateTime(d) : null,
        Page,
        PageSize,
        IncludeInactive);

    // ------------------------------------------------------------------ the form <-> the service

    protected override RefundInput BuildInput() => new(
        Id,
        Registration?.RegistrationId ?? 0,
        DateOnly.FromDateTime(RefundDate ?? DateTime.Today),
        Reason,
        [.. Tests.Where(t => t.IsSelected).Select(t => new RefundLineInput(t.RegistrationServiceId, t.Amount))],
        RowVersion);

    protected override void ShowFields(RefundDetails d)
    {
        _loading = true;
        try
        {
            RefundDate = d.RefundDate.ToDateTime(TimeOnly.MinValue);
            Reason = d.Reason;
            Number = d.Number;
            RowVersion = d.RowVersion;
            _savedLines = d.Lines;
            ClearSuggestions();
        }
        finally
        {
            _loading = false;
        }

        // The registration's tests, without this refund counted as another one.
        Fire(() => LoadRegistrationAsync(d.RegistrationId, d.Id));
    }

    protected override void ResetFields()
    {
        _registrationVersion++;
        _loading = true;
        try
        {
            FindText = string.Empty;
            Registration = null;
            RefundDate = DateTime.Today;
            Reason = string.Empty;
            Number = string.Empty;
            _savedLines = [];
            SetTests([]);
            ClearSuggestions();
        }
        finally
        {
            _loading = false;
        }
    }

    protected override string SavedMessage(RefundDetails saved, bool wasNew) =>
        $"Saved as {saved.Number}. Give back {saved.Amount:N2} and print the slip for the patient to sign.";

    protected override async Task OnInitializeAsync()
    {
        var companies = await Call<IReferenceLookups, IReadOnlyList<LookupOption>>(s => s.GetCompaniesAsync());
        FilterCompanies.Clear();
        FilterCompanies.Add(AnyCompany);
        foreach (var company in companies)
            FilterCompanies.Add(company);
        await LoadReasonsAsync();
    }

    // ------------------------------------------------------------------ the reason list (entry builder)

    /// <summary>The reasons kept in the entry builder; one may be picked, another typed, or none given.</summary>
    public ObservableCollection<string> Reasons { get; } = [];

    public bool CanEditReasons => CurrentUser.Can(ModuleIds.Refunds, ModuleAction.Edit);

    [RelayCommand(CanExecute = nameof(CanEditReasons))]
    private Task EditReasonListAsync() => RunAsync(async () =>
    {
        if (entryBuilder.EditSingleLine(EntryFields.RefundReason, ModuleIds.Refunds))
            await LoadReasonsAsync();
    });

    private async Task LoadReasonsAsync()
    {
        var reasons = await Call<IEntryService, IReadOnlyList<string>>(s => s.GetChoicesAsync(EntryFields.RefundReason));
        Reasons.Clear();
        foreach (var reason in reasons)
            Reasons.Add(reason);
    }

    // ------------------------------------------------------------------ finding the registration

    /// <summary>Loads the registration whose code was typed (Enter in the find box).</summary>
    [RelayCommand]
    private Task FindAsync() => RunAsync(async () =>
    {
        var text = FindText;
        var result = await Call<IRefundService, Result<RefundRegistration>>(s => s.FindRegistrationAsync(text));
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        ClearSuggestions();
        _registrationVersion++;
        _savedLines = [];
        ApplyRegistration(result.Value);
        ClearMessage();
    });

    [RelayCommand]
    private void ChangeRegistration()
    {
        _registrationVersion++;
        _loading = true;
        try
        {
            FindText = string.Empty;
            Registration = null;
            _savedLines = [];
            SetTests([]);
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task SuggestAsync(string text)
    {
        var version = ++_suggestVersion;
        if (text.Trim().Length < PaymentService.MinSuggestionLength)
        {
            ClearSuggestions();
            return;
        }

        await Task.Delay(250); // wait for a pause in typing
        if (version != _suggestVersion)
            return;

        var result = await Call<IRefundService, Result<IReadOnlyList<RegistrationMatch>>>(s => s.SuggestRegistrationsAsync(text));
        if (version != _suggestVersion)
            return;

        Suggestions.Clear();
        if (result.IsSuccess)
        {
            foreach (var match in result.Value)
                Suggestions.Add(match);
        }

        OnPropertyChanged(nameof(HasSuggestions));
    }

    private void ClearSuggestions()
    {
        _suggestVersion++;
        Suggestions.Clear();
        OnPropertyChanged(nameof(HasSuggestions));
    }

    private async Task PickRegistrationAsync(long registrationId)
    {
        ClearSuggestions();
        SelectedSuggestion = null;
        _savedLines = [];
        await LoadRegistrationAsync(registrationId, 0);
        ClearMessage();
    }

    private async Task LoadRegistrationAsync(long registrationId, long exceptRefundId)
    {
        var version = ++_registrationVersion;
        var result = await Call<IRefundService, Result<RefundRegistration>>(s => s.GetRegistrationAsync(registrationId, exceptRefundId));
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        // The form was cleared or pointed elsewhere while this was loading: drop the stale answer.
        if (version == _registrationVersion)
            ApplyRegistration(result.Value);
    }

    /// <summary>Shows a registration's tests; those on the refund being shown are ticked with their saved amounts.</summary>
    private void ApplyRegistration(RefundRegistration registration)
    {
        // Loading the registration is not something typed into the form.
        var wasClean = !IsDirty;
        _loading = true;
        try
        {
            Registration = registration;
            FindText = registration.RegistrationCode;
            SetTests(registration.Tests.Select(t =>
            {
                var saved = _savedLines.FirstOrDefault(l => l.RegistrationServiceId == t.RegistrationServiceId);
                return new RefundTestRow(t, saved is not null, saved?.Amount ?? 0m, Changed);
            }));
        }
        finally
        {
            _loading = false;
        }

        ClearSuggestions();
        if (wasClean)
            MarkClean();
    }

    private void SetTests(IEnumerable<RefundTestRow> rows)
    {
        Tests.Clear();
        foreach (var row in rows)
            Tests.Add(row);

        Changed();
    }

    private void Changed() => OnPropertyChanged(nameof(Total));

    // ------------------------------------------------------------------ commands

    /// <summary>Loads the registration clicked in the type-ahead list.</summary>
    [RelayCommand]
    private void PickSuggestion(RegistrationMatch? match)
    {
        if (match is not null)
            Fire(() => PickRegistrationAsync(match.Id));
    }

    /// <summary>Saves, then shows an empty form ready for the next refund.</summary>
    [RelayCommand]
    private Task SaveAndNewAsync() => RunAsync(async () =>
    {
        if (await SaveCoreAsync())
            BeginNewRecord(keepMessage: true);
    });

    /// <summary>Prints the slip of the saved refund (what is on screen once it is saved).</summary>
    [RelayCommand(CanExecute = nameof(CanPrintSlip))]
    private Task PrintSlipAsync() => RunAsync(async () =>
    {
        if (IsDirty && !_dialogs.Confirm("This refund has changes that are not saved. Print it as it was saved?", "Print refund slip"))
            return;

        var id = Id;
        var result = await Call<IRefundService, Result<RefundSlipData>>(s => s.GetSlipAsync(id));
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        preview.Show(RefundSlipDocumentBuilder.Build(result.Value), "Refund Slip", $"Refund {result.Value.Number} {result.Value.PatientName}");
    });

    [RelayCommand]
    private void ClearFilters()
    {
        _loading = true;
        try
        {
            SearchText = string.Empty;
            CompanyFilterId = 0;
            DateFilter = null;
        }
        finally
        {
            _loading = false;
        }

        SearchAgain();
    }

    /// <summary>Runs a background lookup without blocking the form; a failure is logged and the form keeps working.</summary>
    private async void Fire(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Background lookup failed on the refunds screen");
        }
    }
}

/// <summary>
/// One test of the registration on the refund screen. Ticking it fills in what it came to after the discount (the most it gives back); the amount can be
/// lowered. A test already on another refund can not be ticked.
/// </summary>
public sealed partial class RefundTestRow : ObservableObject
{
    private readonly Action _changed;

    public RefundTestRow(RefundableTest test, bool isSelected, decimal amount, Action changed)
    {
        Test = test;
        _isSelected = isSelected;
        _amount = amount;
        _changed = changed;
    }

    public RefundableTest Test { get; }

    public long RegistrationServiceId => Test.RegistrationServiceId;

    public string ServiceName => Test.ServiceName;

    public decimal Price => Test.Price;

    /// <summary>What the test came to after the registration's discount.</summary>
    public decimal Value => Test.Value;

    public bool CanSelect => Test.RefundedOn is null;

    public bool HasStatus => !CanSelect;

    public string Status => Test.RefundedOn is { } other ? $"Refunded on {other}" : string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private decimal _amount;

    partial void OnIsSelectedChanged(bool value)
    {
        Amount = value ? Value : 0m;
        _changed();
    }

    partial void OnAmountChanged(decimal value) => _changed();
}
