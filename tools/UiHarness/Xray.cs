using System.IO;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Wpf.ViewModels;

namespace UiHarness;

internal static partial class Program
{
    private static void XrayChecks()
    {
        CapturePreview.OutputFolder = _out;
        _main.WindowState = System.Windows.WindowState.Normal;
        _main.Width = 1366;
        _main.Height = 728;
        _main.Left = 0;
        _main.Top = 0;
        Pump(1000);

        Check("the Chest X-ray is in the menu", _mainVm.Menu.SelectMany(g => g.Items).Any(i => i.ModuleId == ModuleIds.ChestXray), "");

        var vm = Open<ChestXrayViewModel>(ModuleIds.ChestXray);
        Pump(1500);
        Check("a new form starts with the saved defaults (exam, normal findings, impression, radiologist)",
            vm.Examination.Value == "Chest X-ray PA" && vm.Findings?.StartsWith("Lung fields are clear.", StringComparison.Ordinal) == true && vm.Impression.Value == "NEGATIVE CHEST FINDINGS"
            && vm.Pathologist == "FELICITO C. SARMIENTO, M.D., FPCR" && vm.FileNo is null,
            $"{vm.Examination.Value}/{vm.Impression.Value}/{vm.Pathologist}");
        Check("the lists are loaded", vm.Radiologists.Contains("FELICITO C. SARMIENTO, M.D., FPCR") && vm.Examination.Items.Contains("Chest X-ray PA") && vm.Impression.Items.Contains("NEGATIVE CHEST FINDINGS"),
            $"{vm.Radiologists.Count}/{vm.Examination.Items.Count}/{vm.Impression.Items.Count}");
        Check("it starts clean", !vm.IsDirty, "");
        Snapshot("cx-1-new.png");

        Act(() =>
        {
            vm.PatientName = "Rosa Dimaano";
            vm.Age = "41 years old";
            vm.Sex = "Female";
            vm.CompanyOrPhysician = "ACME Manufacturing Corporation";
            vm.FileNo = "X-2026-0142";
        }, 800);
        Check("typing makes it changed", vm.IsDirty, "");
        Snapshot("cx-2-filled.png");
        foreach (var sv in Descendants<System.Windows.Controls.ScrollViewer>(_main))
            sv.ScrollToEnd();
        Pump(400);
        Snapshot("cx-3-bottom.png");
        foreach (var sv in Descendants<System.Windows.Controls.ScrollViewer>(_main))
            sv.ScrollToHome();

        Act(() => vm.SaveCommand.Execute(null), 2500);
        Check("it saves", vm.Id != 0 && !vm.IsError && !vm.IsDirty, vm.Message);
        Act(() => vm.NewRecordCommand.Execute(null), 800);
        Act(() => vm.ToggleSearchCommand.Execute(null));
        Act(() => vm.SearchCommand.Execute(null), 1500);
        Act(() => vm.SelectedItem = vm.Items.First(), 1800);
        Check("it reopens with every value", vm.FileNo == "X-2026-0142" && vm.Examination.Value == "Chest X-ray PA" && vm.Impression.Value == "NEGATIVE CHEST FINDINGS"
            && vm.Findings?.Contains("unremarkable", StringComparison.Ordinal) == true && vm.Pathologist == "FELICITO C. SARMIENTO, M.D., FPCR" && !vm.IsDirty, $"{vm.FileNo}/{vm.IsDirty}");
        Act(() => vm.ToggleSearchCommand.Execute(null));
        Act(() => vm.PrintCommand.Execute(null), 3000);
        Check("print opens the Radiologic Report on a whole sheet, signed by the radiologist alone",
            CapturePreview.Last is { Layout: ReportLayout.ChestXray } r && r.Signatories.Count == 1 && r.Signatories[0].Role == "Radiologist / Sonologist",
            CapturePreview.Last?.Layout.ToString() ?? "none");
        Keep("print-ChestXray.png", "print-ChestXray-normal.png");

        // Long values: the findings box, the impression and the names are cut off at their fixed size, never pushed into the radiologist.
        Act(() => vm.NewRecordCommand.Execute(null), 800);
        Act(() =>
        {
            vm.PatientName = "Maria Concepcion Dela Cruz-Villanueva Santos de los Reyes y Bautista";
            vm.Age = "41 years 11 months old";
            vm.Sex = "Female";
            vm.CompanyOrPhysician = "A very long company name Incorporated, Manufacturing and Logistics Division, Angeles City Branch";
            vm.FileNo = "X-2026-0142-ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            vm.Examination.Value = "Chest X-ray PA and Lateral, Apicolordotic and Oblique views";
            vm.Findings = string.Join("\r\n", Enumerable.Range(1, 14).Select(i => $"Line {i}: There is a hazy density in the right upper lung field, the heart is not enlarged and the costophrenic sulci are sharp."));
            vm.Impression.Value = "PULMONARY TUBERCULOSIS, RIGHT UPPER LOBE, ACTIVITY TO BE DETERMINED BY SERIAL STUDIES; CONSIDER SPUTUM AFB; CLINICAL CORRELATION IS SUGGESTED; FOLLOW-UP STUDY IN TWO WEEKS IS RECOMMENDED";
        }, 800);
        Act(() => vm.SaveCommand.Execute(null), 2500);
        Check("long values save", vm.Id != 0 && !vm.IsError, vm.Message);
        CapturePreview.Forget();
        Act(() => vm.PrintCommand.Execute(null), 3000);
        Check("long values print", CapturePreview.Last is { Layout: ReportLayout.ChestXray }, "");
        Keep("print-ChestXray.png", "print-ChestXray-long.png");
    }

    private static void Keep(string from, string to)
    {
        var source = Path.Combine(_out, from);
        if (File.Exists(source))
            File.Copy(source, Path.Combine(_out, to), overwrite: true);
    }
}
