using Blueprint.Rendering;
using Blueprint.Storage;
using Brutal.ImGuiApi;
using System.Diagnostics;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static bool consentAsked, consentDialog, reportOpen, savedReport;
    static DrawingIncident[] reportHistory = [];
    static (string Name, string Directory)[] reportCrafts = [];
    static int reportCraftIndex;
    static bool includeCraftFile, resetReportDetails;
    static Task<string?>? reportSave;
    static bool reportNames, reportPc;
    static string reportText = "", reportStatus = "";
    static readonly ImInputString reportFile = new(1024);
    static Task<string?>? reportPicker;
    static bool manualDestination;
    static bool pcDetailsOffNotice;

    static void CloseDiagnosticDialogs()
    {
        pcDetailsOffNotice = false;
        consentDialog = reportOpen = false;
        reportHistory = [];
        reportCrafts = [];
        reportSave = null;
        reportPicker = null;
        reportText = "";
    }

    static void DrawDiagnosticPreferences()
    {
        bool grant = machineLog?.Granted == true;
        if (ImGui.Checkbox("Include PC details in local logs", ref grant))
        {
            if (grant)
            {
                consentDialog = true;
            }
            else
            {
                SaveConsent(false);
                pcDetailsOffNotice = true;
            }
        }
        if (ImGui.Button("Export diagnostics report...")) OpenReport(null);
        PrintUiText.Wrapped("Save recent drawing activity as a ZIP. Choose which details and saved craft to share.");
        if (incidents?.StorageIssue is { } issue) PrintUiText.Wrapped(issue);
    }

    static void SaveConsent(bool grant)
    {
        if (!grant)
        {
            machineLog?.Set(false);
            PrintDiagnostics.BasicSegment();
            reportPc = false;
            reportText = "";
            profileDefaults = profileDefaults with { DiagnosticChoice = -1 };
        }
        if (SaveProfileSettings(profileDefaults with { DiagnosticChoice = grant ? 1 : -1, ConsentGeneration = grant ? Guid.NewGuid() : Guid.Empty }))
            machineLog?.Set(grant, profileDefaults.ConsentGeneration);
        else
        {
            machineLog?.Set(false);
            profileMessage = "Could not save the diagnostic choice. PC details are off for this session. An older saved preference may apply next launch.";
        }
    }

    static void OpenReport(DrawingIncident? record)
    {
        reportHistory = incidents?.History() ?? [];
        if (record != null && !reportHistory.Any(r => r.Id == record.Id))
            reportHistory = [record, .. reportHistory];
        reportCrafts = KSA.VehicleSaves.AsSpan().ToArray().OfType<KSA.UncompressedVehicleSave>()
            .Select(s => (Name: s.Id, Directory: s.Directory.FullName))
            .Where(s => DrawingIncidents.SavedVehicleFile(KSA.VehicleSaves.SaveFolderPath, s.Directory) != null)
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var craft = record?.Craft ?? KSA.Program.Editor?.EditingSpace.Id;
        reportCraftIndex = Array.FindIndex(reportCrafts, c => c.Name == craft);
        reportOpen = resetReportDetails = true;
        reportNames = true;
        reportPc = machineLog?.Granted == true;
        includeCraftFile = reportCraftIndex >= 0;
        savedReport = manualDestination = false;
        reportPicker = null;
        reportStatus = "";
        RefreshReport();
    }

    static void RefreshReport()
    {
        reportText = string.Join("\n\n", reportHistory.Select(r =>
            DrawingIncidents.Report(r, reportNames) +
            (reportPc && machineLog?.Granted == true ? machineLog.Report(r.Id, r.Session) : "")));
        if (reportText.Length == 0) reportText = "No recorded drawing operations.";
    }

    static void SaveReportFile(string path, bool overwrite)
    {
        if (reportSave != null) return;
        if (reportPc && machineLog?.Granted != true) { reportPc = false; RefreshReport(); return; }
        if (includeCraftFile && reportCraftIndex < 0) { reportStatus = "Choose a saved craft first."; return; }
        string? directory = includeCraftFile ? reportCrafts[reportCraftIndex].Directory : null;
        string vehicles = KSA.VehicleSaves.SaveFolderPath;
        string text = reportText;
        savedReport = false;
        reportStatus = "Saving ZIP...";
        reportSave = Task.Run<string?>(() =>
        {
            try
            {
                DrawingIncidents.SaveReport(path, text, overwrite, vehicles, directory);
                return null;
            }
            catch (FileNotFoundException) when (directory != null)
            {
                return "The saved craft is unavailable. Choose another craft or clear Include craft file.";
            }
            catch { return "Could not save the ZIP. Choose a writable .zip file and try again."; }
        });
    }

    static void PollReportSave()
    {
        if (reportSave?.IsCompleted == true)
        {
            var error = reportSave.GetAwaiter().GetResult();
            savedReport = error == null;
            reportStatus = error ?? "ZIP saved. You can attach it to a bug report.";
            reportSave = null;
        }
    }

    static void DrawReport()
    {
        PollReportSave();
        bool busySaving = reportPicker != null || reportSave != null;
        ImGui.BeginDisabled(busySaving);
        PrintUiText.Wrapped("Save recent drawing activity as a ZIP to share with a bug report.");
        bool changed = ImGui.Checkbox("Include craft names and part template IDs", ref reportNames);
        ImGui.BeginDisabled(machineLog?.Granted != true);
        changed |= ImGui.Checkbox("Include recorded PC details", ref reportPc);
        ImGui.EndDisabled();
        if (machineLog?.Granted != true)
            PrintUiStyle.Help("Enable PC details in Preferences to record them for future drawings.");
        ImGui.BeginDisabled(reportCrafts.Length == 0);
        bool craftChanged = ImGui.Checkbox("Include craft file", ref includeCraftFile);
        ImGui.EndDisabled();
        if (reportCrafts.Length == 0)
            PrintUiStyle.Help("Save a craft in this KSA profile to attach it.");
        if (includeCraftFile)
        {
            string selected = reportCraftIndex >= 0 ? reportCrafts[reportCraftIndex].Name : "Choose a saved craft";
            if (ImGui.BeginCombo("Saved craft", selected))
            {
                for (int i = 0; i < reportCrafts.Length; i++)
                {
                    if (ImGui.Selectable(reportCrafts[i].Name + "##craft" + i, i == reportCraftIndex))
                    {
                        reportCraftIndex = i;
                        craftChanged = true;
                    }
                }
                ImGui.EndCombo();
            }
            PrintUiText.Wrapped("Attaches the last saved vehicle.xml, including its design and part IDs.");
        }
        if (changed) RefreshReport();
        if (changed || craftChanged) { savedReport = false; reportStatus = ""; }
        if (resetReportDetails) { ImGui.SetNextItemOpen(false); resetReportDetails = false; }
        if (ImGui.CollapsingHeader("Report details"))
        {
            ImGui.BeginChild("Report preview", new(490, Math.Min(215, ImGui.GetIO().DisplaySize.Y * .3f)));
            PrintUiText.Wrapped(reportText);
            ImGui.EndChild();
        }
        ImGui.BeginDisabled(includeCraftFile && reportCraftIndex < 0);
        if (PrintUiStyle.YellowButton("Save report"))
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    using var process = Process.GetCurrentProcess();
                    reportPicker = LogoPicker.ChooseReport(process.MainWindowHandle);
                }
                else if (File.Exists("/usr/bin/zenity")) reportPicker = LinuxReportDestination();
                else manualDestination = true;
            }
            catch { manualDestination = true; }
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if (reportPicker?.IsCompleted == true)
        {
            try { if (reportPicker.GetAwaiter().GetResult() is { } path) SaveReportFile(path, true); }
            catch { manualDestination = true; }
            reportPicker = null;
        }
        if (manualDestination && reportSave == null)
        {
            SetupInput("New ZIP file path", reportFile);
            if (ImGui.Button("Save ZIP")) SaveReportFile(reportFile.ToString(), false);
        }
        if (reportStatus.Length > 0) PrintUiText.Wrapped(reportStatus);
        if (savedReport && ImGui.Button("Report a bug"))
        {
            try { Process.Start(new ProcessStartInfo("https://github.com/DymndLab/PawPrints/issues") { UseShellExecute = true }); }
            catch { reportStatus = "Open github.com/DymndLab/PawPrints/issues to send your report."; }
        }
        if (reportSave == null && reportPicker == null && (ImGui.Button("Close report") || ImGui.IsKeyPressed(ImGuiKey.Escape)))
        {
            reportOpen = false;
            reportPicker = null;
            ImGui.CloseCurrentPopup();
        }
    }

    static async Task<string?> LinuxReportDestination()
    {
        var info = new ProcessStartInfo("/usr/bin/zenity") { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var arg in new[] { "--file-selection", "--save", "--confirm-overwrite", "--filename=PawPrints-report.zip" })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException();
        string path = (await process.StandardOutput.ReadToEndAsync()).TrimEnd('\r', '\n');
        await process.WaitForExitAsync();
        return process.ExitCode switch { 0 => path, 1 => null, _ => throw new IOException() };
    }

    static bool DrawDrawingDialogs()
    {
        if (!consentAsked && machineLog != null)
        {
            consentAsked = true;
            consentDialog = profileDefaults.DiagnosticChoice == 0;
        }
        var incident = incidents?.PendingNotice;
        string? popup = consentDialog ? "Include PC details in local logs?" : pcDetailsOffNotice ? "PC logging turned off" : reportOpen ? "Export diagnostics report" :
            incident != null ? (incident.Outcome switch
            {
                "interrupted" or "terminating managed exception during operation" => "Previous drawing interrupted",
                "ended while awaiting a decision" => "Previous drawing ended while awaiting a decision",
                _ => "Previous drawing details unavailable"
            }) + "###PreviousDrawingNotice" : null;
        if (popup == null)
        {
            if (memoryQuestion != null) DrawMemoryQuestion();
            return memoryQuestion != null;
        }
        if (!ImGui.IsPopupOpen(popup)) ImGui.OpenPopup(popup);
        ImGui.SetNextWindowViewport(ImGui.GetWindowViewport().ID);
        CenterDrawingDialog();
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize)) return true;
        try
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 530);
            try
            {
                if (consentDialog)
                {
                    PrintUiText.Wrapped("PC and memory details help diagnose slow drawings and crashes. You can change this setting later in Preferences.");
                    ImGui.Spacing();
                    PrintUiText.Wrapped("Reports stay on your computer unless you share them yourself.");
                    bool off = ImGui.Button("Keep PC details off");
                    ImGui.SetItemDefaultFocus();
                    ImGui.SameLine();
                    bool on = ImGui.Button("Include PC details");
                    if (off || on || ImGui.IsKeyPressed(ImGuiKey.Escape))
                    {
                        if (off || on) SaveConsent(on);
                        consentDialog = false;
                        ImGui.CloseCurrentPopup();
                    }
                }
                else if (pcDetailsOffNotice)
                {
                    PrintUiText.Wrapped("Existing logs keep previously recorded PC details.");
                    bool dismiss = ImGui.Button("OK");
                    ImGui.SetItemDefaultFocus();
                    if (dismiss || ImGui.IsKeyPressed(ImGuiKey.Escape))
                    {
                        pcDetailsOffNotice = false;
                        ImGui.CloseCurrentPopup();
                    }
                }
                else if (reportOpen) DrawReport();
                else if (incident != null)
                {
                    PrintUiText.Wrapped($"Last completed stage: {incident.LastCompletedStage ?? "None recorded"}");
                    PrintUiText.Wrapped($"{incident.Updated.ToLocalTime():MMMM d, yyyy 'at' h:mm tt}");
                    bool review = ImGui.Button("Export diagnostics report...");
                    ImGui.SameLine();
                    if (ImGui.Button("Dismiss") || review)
                    {
                        incidents!.Acknowledge(incident.Id);
                        ImGui.CloseCurrentPopup();
                        if (review) OpenReport(incident);
                    }
                }
                if (profileMessage != null) PrintUiText.Wrapped(profileMessage);
            }
            finally { ImGui.PopTextWrapPos(); }
        }
        finally { ImGui.EndPopup(); }
        return true;
    }
}
