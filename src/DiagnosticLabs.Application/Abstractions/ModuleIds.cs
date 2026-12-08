namespace DiagnosticLabs.Application.Abstractions;

/// <summary>Ids of the rows seeded in the Modules table that screens are permission-checked against.</summary>
public static class ModuleIds
{
    public const int PatientRegistrations = 1;
    public const int Patients = 2;
    public const int Companies = 3;
    public const int Payments = 4;
    public const int StoolFecalysis = 5;
    public const int Urinalysis = 6;
    public const int Hematology = 7;
    public const int Immunology = 8;
    public const int Serology = 9;
    public const int PregnancyTest = 10;
    public const int ClinicalChemistry = 11;
    public const int ClinicalChemistry1 = 12;
    public const int ClinicalChemistry2 = 13;
    public const int MedicalExamination = 14;
    public const int MedicalExaminationPage2 = 15;
    public const int AnnualPhysicalExam = 16;
    /// <summary>No longer a screen of its own: Page 2 is the second tab of the Annual Physical Exam (the module stays, hidden, for old permissions).</summary>
    public const int AnnualPhysicalExamPage2 = 17;
    public const int Departments = 18;
    public const int Services = 19;
    public const int Packages = 20;
    public const int Items = 21;
    public const int ItemLocations = 22;
    public const int Discounts = 23;
    public const int SalesReport = 24;
    public const int StatementOfAccounts = 25;
    public const int CompanySetup = 26;
    public const int Users = 27;

    /// <summary>The printed "Laboratory Results" sheet, called Physical Examination in the app (added after the legacy modules).</summary>
    public const int PhysicalExamination = 29;

    /// <summary>The Clinical Microscopy form (added after the legacy modules).</summary>
    public const int ClinicalMicroscopy = 30;

    /// <summary>Batch Print under Reports: the saved results of one service for the patients of a company's batch, printed in one go (added after the legacy modules).</summary>
    public const int BatchPrint = 31;

    /// <summary>The Custom Lab Form designer, where the client makes its own result forms (added after the legacy modules).</summary>
    public const int FormDesigner = 32;

    /// <summary>
    /// Physical Examination (Walk-In): the two-page Medical Examination Report, which still prints under that title (added after the legacy modules;
    /// not the same as Page 2 of the Annual Physical Exam, nor as Physical Examination, module 29).
    /// </summary>
    public const int MedicalExamReport = 33;

    /// <summary>The Stations screen (administration): which version each PC runs and when it was last seen (added after the legacy modules).</summary>
    public const int Stations = 34;

    /// <summary>The Signatures screen (administration): the scanned signature of each medical technologist, pathologist and physician (added after the legacy modules).</summary>
    public const int Signatures = 35;

    /// <summary>The Chest X-ray Radiologic Report, signed by the radiologist (added after the legacy modules; the Apicolordotic view will be a form of its own).</summary>
    public const int ChestXray = 36;

    /// <summary>Refunds under Sales: money given back for tests of a registration that will not be done (added after the legacy modules).</summary>
    public const int Refunds = 37;

    /// <summary>The Refunds Report under Reports: the refunds given in a period (added after the legacy modules).</summary>
    public const int RefundsReport = 38;

    /// <summary>Modules of the forms made in the Custom Lab Form designer take ids from here up, so they never meet an id added later for a built-in module.</summary>
    public const int FirstCustomForm = 1000;

    /// <summary>Change Password is available to every signed-in user from the header, so it is not a permission module.</summary>
    public const int ChangePassword = 28;
}
