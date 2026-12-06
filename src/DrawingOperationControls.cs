using Blueprint.Rendering;
using Blueprint.Storage;
using Brutal.ImGuiApi;
using KSA;
using System.Runtime.CompilerServices;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    sealed class TreeIdentity { public Guid Id { get; } = Guid.NewGuid(); }
    static readonly ConditionalWeakTable<PartTree, TreeIdentity> treeIdentities = new();
    sealed record ActionKey(RenderRevision Drawing, Guid Tree, ulong History, int Count, bool Pending, int Reopen,
        string Craft, PrintOptions Options, long Target, string Profile);
    static ActionKey? OperationKey()
    {
        if (!enabled || !open || KSA.Program.Editor is not { } editor) return null;
        var craft = ObserveCraft(editor);
        return new(CurrentRenderRevision, craft is { } c ? treeIdentities.GetOrCreateValue(c.Tree).Id : Guid.Empty,
            craft?.History ?? 0, craft?.PartCount ?? 0, craft?.Pending ?? false, craft?.Reopen ?? 0,
            editor.EditingSpace.Id, Options, ExportTarget, KSA.Constants.DocumentsFolderPath);
    }

    sealed record DrawingAction(DrawingMemory Memory, ActionKey? Key, Action Retry, bool Automatic, CancellationTokenSource Lifetime);
    sealed record MemoryQuestion(DrawingAction Action, MemoryRefusal Refusal);
    static DrawingAction? issuing, sheetAction, pngAction, scopeAction, placementAction;
    static MemoryQuestion? memoryQuestion;
    static bool automaticDrawing, resumeLiveUpdatesForSession;
    static Guid? pausedDrawing;
    static bool LiveUpdatesPaused => pausedDrawing.HasValue && document?.Id == pausedDrawing;
    static DrawingIncidents? incidents;
    static OperationDiagnostics? machineLog;

    static void InitializeDrawingReports()
    {
        resumeLiveUpdatesForSession = false;
        pausedDrawing = null;
        machineLog = new(new MachineReadings(), PrintDiagnostics.Record, () => PrintDiagnostics.CurrentPath);
        incidents = new(Path.Combine(DrawingProfile().Root, "PawPrints", "Diagnostics"), PrintIdentity.Version, machineLog.Session);
        PrintDiagnostics.Terminating = error => incidents.CloseActive("terminating managed exception during operation", error);
        machineLog.Set(profileDefaults.DiagnosticChoice == 1, profileDefaults.ConsentGeneration);
        consentAsked = false;
    }

    static void CloseDrawingReports()
    {
        machineLog?.Set(false);
        CancelScan("orderly shutdown");
        incidents?.CloseActive("orderly shutdown");
        CancelMemoryQuestion("orderly shutdown");
        CloseDiagnosticDialogs();
        PrintDiagnostics.Terminating = null;
    }

    static void DuringAutomaticDrawing(Action work)
    {
        if (LiveUpdatesPaused) return;
        automaticDrawing = true;
        try { work(); }
        finally { automaticDrawing = false; }
    }

    static void SubmitDrawing(string kind, Action retry, Action start)
    {
        if (issuing != null) { start(); return; }
        var key = OperationKey();
        if (memoryQuestion is { } question)
        {
            if (automaticDrawing && question.Action.Key == key) return;
            CancelMemoryQuestion("superseded");
        }
        var store = incidents;
        var diagnostics = machineLog;
        var id = store?.Begin(kind) ?? Guid.Empty;
        PrintDiagnostics.Record($"operation.begin id={id:N} session={diagnostics?.Session:N} kind={kind}");
        string? stage = null;
        string? lastAdmission = null;
        long lastReading = 0;
        void Enter(string value)
        {
            if (stage == value) return;
            stage = value;
            PrintDiagnostics.Record($"operation.stage id={id:N} stage={value}");
            store?.Update(id, r => r with { Stage = value });
            diagnostics?.Stage(id, value);
        }
        var lifetime = new CancellationTokenSource();
        var policy = new DrawingMemory(kind) { Id = id, Lifetime = lifetime.Token,
            AllowAutomaticMemoryWarning = automaticDrawing && resumeLiveUpdatesForSession,
            StageChanged = Enter,
            StageCompleted = value => store?.Update(id, r => r with { LastCompletedStage = value }),
            Observer = (d, pressure) =>
            {
                // Geometry repeatedly checks growing allocations. Re-evaluate every
                // one, but only persist stage changes, refusals and periodic summaries.
                long now = Environment.TickCount64;
                if (d.Kind == AdmissionKind.Allowed && lastAdmission == d.Stage && now - lastReading < 1000) return;
                lastReading = now;
                lastAdmission = d.Stage;
                store?.Update(id, r => r with { Stage = d.Stage, Reason = d.Reason, Additional = d.Additional, Retained = d.Retained,
                    Total = d.Total });
                diagnostics?.Observe(id, pressure);
            },
            Census = (count, craft, templates) => store?.Update(id, r => r with { Primitives = count,
                Craft = DrawingIncidents.Clean(craft), Templates = DrawingIncidents.Clean(templates, 1000) })
        };
        diagnostics?.Begin(id);
        Enter("starting");
        ExecuteDrawing(new(policy, key, retry, automaticDrawing, lifetime), start);
    }

    static void ExecuteDrawing(DrawingAction action, Action start)
    {
        issuing = action;
        try
        {
            action.Memory.Run(() => { start(); return true; });
            if (pendingScan?.Action != action && sheetAction != action && pngAction != action && scopeAction != action && placementAction != action &&
                memoryQuestion?.Action != action) EndAction(action, "completed");
        }
        catch (MemoryRefusal refusal) { AskMemory(action, refusal); }
        catch (Exception error)
        {
            EndAction(action, "handled failure", error);
            PrintDiagnostics.Error("drawing operation", error);
            ReportFailure("Drawing operation failed. Review the local diagnostic report.");
        }
        finally { issuing = null; }
    }

    static void EndAction(DrawingAction? action, string outcome, Exception? error = null)
    {
        if (action == null || action.Lifetime.IsCancellationRequested) return;
        action.Lifetime.Cancel();
        action.Lifetime.Dispose();
        machineLog?.Finish(action.Memory.Id);
        incidents?.Update(action.Memory.Id, r =>
        {
            PrintDiagnostics.Record($"operation.end id={r.Id:N} outcome={outcome}");
            return r with { Outcome = outcome, Evidence = DrawingIncidents.Frames(error) };
        });
    }

    static void CancelMemoryQuestion(string outcome)
    {
        if (memoryQuestion is { } q)
        {
            EndAction(q.Action, outcome);
            if (outcome is "declined" or "policy refusal" && q.Action.Memory.Operation == "preview")
                KeepAcceptedPrintEditable();
        }
        memoryQuestion = null;
    }

    static void AskMemory(DrawingAction? action, MemoryRefusal refusal)
    {
        if (action == null) { ReportFailure(refusal.Message); return; }
        if (action.Key == null || action.Key != OperationKey()) { EndAction(action, "stale"); return; }
        CancelMemoryQuestion("superseded");
        memoryQuestion = new(action, refusal);
        PrintDiagnostics.Record($"operation.decision id={action.Memory.Id:N} reason={refusal.Decision.Reason} state=waiting");
        machineLog?.Suspend(action.Memory.Id);
        incidents?.Update(action.Memory.Id, r => r with { Outcome = "waiting for confirmation",
            Stage = refusal.Decision.Stage, Reason = refusal.Decision.Reason,
            ResourceUsed = refusal.Decision.ResourceUsed, ResourceLimit = refusal.Decision.ResourceLimit });
        status = action.Automatic ? "Live Preview Updates are paused." : refusal.Message;
    }

    static void DrawMemoryQuestion()
    {
        if (memoryQuestion is not { } q) return;
        bool live = q.Action.Automatic;
        string popup = live ? "Live preview paused" : "Drawing memory";
        if (q.Action.Key != OperationKey())
        {
            if (ImGui.IsPopupOpen(popup) && ImGui.BeginPopupModal(popup)) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); }
            CancelMemoryQuestion("stale");
            return;
        }
        if (!ImGui.IsPopupOpen(popup)) ImGui.OpenPopup(popup);
        ImGui.SetNextWindowViewport(ImGui.GetWindowViewport().ID);
        CenterDrawingDialog();
        ImGui.SetNextWindowSize(new(Math.Min(480, Math.Max(160, ImGui.GetWindowSize().X - 24)), 0), ImGuiCond.Always);
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize)) return;
        try
        {
            var decision = q.Refusal.Decision;
            bool headroom = decision.Kind == AdmissionKind.Headroom;
            if (live && headroom)
            {
                PrintUiText.Wrapped(decision.Headroom.HasValue ? "KSA may be low on memory." :
                    "PawPrints could not check how much memory is available.");
                PrintUiText.Wrapped("Keeping live updates on could cause the game to freeze or close. Resuming skips this warning for live updates until you restart KSA.");
            }
            else if (headroom)
            {
                PrintUiText.Wrapped(q.Refusal.Message);
                PrintUiText.Wrapped("Closing other programs can free up RAM for KSA. Choose Cancel to save your work and try again after freeing up memory. If you continue now, KSA could freeze or close.");
            }
            else PrintUiText.Wrapped(q.Refusal.Message);
            bool cancel = ImGui.Button(live ? "Keep paused" : "Cancel");
            ImGui.SetItemDefaultFocus();
            if (cancel || ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                if (live) pausedDrawing = document?.Id;
                CancelMemoryQuestion(live ? "kept paused" : "declined");
                ImGui.CloseCurrentPopup();
                return;
            }
            if (headroom)
            {
                ImGui.SameLine();
                if (!ImGui.Button(live ? "Resume live updates" : "Continue Anyway")) return;
                if (live)
                {
                    pausedDrawing = null;
                    livePreviewUpdates = true;
                    resumeLiveUpdatesForSession = true;
                }
                string choice = live ? "resume live updates for session" : "continue anyway";
                var policy = q.Action.Memory with { ApprovedAdditional = decision.Additional,
                    ApprovedShortfall = decision.Shortfall, ApprovedUnknown = decision.Headroom == null,
                    AllowAutomaticMemoryWarning = live };
                PrintDiagnostics.Record($"operation.decision id={policy.Id:N} choice={choice}");
                incidents?.Update(policy.Id, r => r with { Outcome = "running", Decision = choice });
                memoryQuestion = null;
                ImGui.CloseCurrentPopup();
                machineLog?.Stage(policy.Id, "retry");
                ExecuteDrawing(q.Action with { Memory = policy }, q.Action.Retry);
            }

        }
        finally { ImGui.EndPopup(); }
    }
}
