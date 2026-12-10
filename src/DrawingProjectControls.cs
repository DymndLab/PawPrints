using Blueprint.Rendering;
using Blueprint.Storage;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static Guid savedProjectDocument;
    static long savedProjectRevision;
    static string? savedProjectName, pendingProjectOpen;
    static string[]? projectsToOpen;
    static string? projectToOpen;
    static bool DrawingHasUnsavedChanges => document != null &&
        (document.Id != savedProjectDocument || document.Revision != savedProjectRevision || !PrintIsCurrent);

    static ProfileStorage DrawingProfile() => ProfileStorage.FromResolvedProfile(KSA.Constants.DocumentsFolderPath);

    static void MarkProjectSaved(string name)
    {
        savedProjectDocument = document!.Id;
        savedProjectRevision = document.Revision;
        savedProjectName = name;
    }

    static readonly ImInputString drawingFileInput = new(512);
    static Guid? namingDocument;
    static string? drawingFileError;
    static bool HasDrawingFilename => document != null && savedProjectDocument == document.Id && savedProjectName != null;

    static void BeginDrawingName()
    {
        if (document == null || sheet == null) return;
        string title = sheet.Options.TitleBlock?.Title ?? "";
        string stem = HasDrawingFilename ? Path.GetFileNameWithoutExtension(savedProjectName!) :
            PrintFiles.SafeStem(string.IsNullOrWhiteSpace(title) ? sheet.Title : title);
        drawingFileInput.SetValue(stem.AsSpan());
        drawingFileError = null;
        namingDocument = document.Id;
    }

    static bool SaveDrawingProject() => WriteDrawingProject(null);

    static bool WriteDrawingProject(string? newName)
    {
        if (busy || sheet == null || document == null || !PrintIsCurrent || ExportRefreshBlock != null)
            return false;
        try
        {
            var logo = document.Scene.Options.TitleBlock?.Logo;
            string? file = logo != null && knownLogoNames.TryGetValue(logo, out var known) ? known : null;
            var project = DrawingProject.Capture(sheet, document, file);
            var name = new DrawingProjectStore(DrawingProfile()).Save(project,
                newName == null && HasDrawingFilename ? savedProjectName : null, newName);
            MarkProjectSaved(name);
            AddActivity("project.saved", "Editable drawing saved.", notify: true);
            return true;
        }
        catch (Exception e)
        {
            if (newName != null) drawingFileError = e.Message;
            else ReportFailure("Could not save drawing: " + e.Message);
            return false;
        }
    }

    static bool DrawDrawingNameDialog()
    {
        if (namingDocument == null) return false;
        if (namingDocument != document?.Id) { namingDocument = null; return false; }
        const string popup = "Save drawing as";
        if (!ImGui.IsPopupOpen(popup)) ImGui.OpenPopup(popup);
        CenterDrawingDialog();
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize)) return false;
        try
        {
            annotationKeysActive = false;
            ImGui.InputText("Filename (.pawprint)", drawingFileInput);
            if (drawingFileError != null) PrintUiText.Wrapped(drawingFileError);
            if (PrintUiStyle.PrimaryButton("Save") && WriteDrawingProject(drawingFileInput.ToString()))
            {
                namingDocument = null;
                ImGui.CloseCurrentPopup();
                return true;
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) { namingDocument = null; ImGui.CloseCurrentPopup(); }
        }
        finally { ImGui.EndPopup(); }
        return false;
    }

    static void RequestOpenDrawing()
    {
        projectToOpen = null;
        try { projectsToOpen = new DrawingProjectStore(DrawingProfile()).List(); }
        catch (Exception e) { ReportFailure("Could not list drawings: " + e.Message); }
    }

    static void OpenDrawingProject(VehicleEditor editor, string name) => OpenProjectOnVehicle(editor, name, false);

    static void OpenProjectOnVehicle(VehicleEditor editor, string name, bool matchEdited)
    {
        try
        {
            var profile = DrawingProfile();
            if (issuing == null)
            {
                var project = new DrawingProjectStore(profile).Read(name, out string digest);
                SubmitDrawing("open drawing", ProjectRetry(name, digest, matchEdited), () => RenderProject(editor, profile, project, name, matchEdited));
                return;
            }
        }
        catch (Exception e) { ReportFailure("Could not open drawing: " + e.Message); }
    }

    static Action ProjectRetry(string name, string digest, bool matchEdited) => () =>
    {
        var profile = DrawingProfile();
        var project = new DrawingProjectStore(profile).Read(name, out string current);
        if (current != digest)
        {
            EndAction(issuing, "stale");
            ReportFailure("This drawing file changed. Open it again to review the current version.");
            return;
        }
        RenderProject(KSA.Program.Editor!, profile, project, name, matchEdited);
    };

    static void RenderProject(VehicleEditor editor, ProfileStorage profile, DrawingProject project, string name, bool matchEdited, CapturedCraft? capture = null)
    {
        try
        {
            var revision = ObserveCraft(editor);
            PoseSource? source = null;
            bool includeInternal = project.Content.Details.Any(d => d.IncludeInternal);
            if (project.Source is { } binding)
            {
                if (capture == null && acceptedCraft == revision && ReferenceEquals(sourceEditor, editor))
                    source = sheet?.PoseSource;
                if ((capture?.Assembly?.Topology?.Binding ?? source?.Assembly.Topology?.Binding) != binding && project.Vehicle == null)
                    throw new InvalidOperationException("This early preview file needs its original capture. Re-save it with vehicle matching data from that capture.");
                if (capture == null && (source == null || includeInternal))
                {
                    if (revision is not { PartCount: > 0 })
                    {
                        EndAction(issuing, "handled failure");
                        OfferDrawingVehicle(name);
                        return;
                    }
                    QueueScan(editor, project.Content.Options.Page, includeInternal, value => RenderProject(editor, profile, project, name, matchEdited, value));
                    return;
                }
            }
            string? logoPath = project.Logo is { } logo ? System.IO.Path.Combine(profile.Logos, logo.FileName) : null;
            var model = sheet?.Scene?.KittenModel;
            string? kittenPath = model == null && project.Content.Kittens.Any(k => k.Kind == ScaleReferenceKind.Kitten)
                ? ModLibrary.Get<Gltf2Reference>("KittenGlb").Source?.Value?.ModPath : null;
            renderKeepsDocument = false;
            renderAdoptsHistory = true;
            progress = "Opening editable drawing";
            sourceEditor = editor;
            sourceCraft = editor.EditingSpace.Id;
            observedCraft = revision;
            capturedCraft = capture == null ? null : revision;
            StartRender(token =>
            {
                var detached = source;
                if (capture != null)
                {
                    var maps = new Dictionary<string, Texture>();
                    foreach (var entry in capture.Textures)
                    {
                        token.ThrowIfCancellationRequested();
                        maps.Add(entry.Key, entry.Value.Decode(token));
                    }
                    detached = new(capture.Assembly!, capture.Poses, capture.Geometry.Meshes.Length,
                        CraftCapture.LabelParts(capture), maps, capture.Performance) { DetachedGeometryBytes = capture.DetachedGeometryBytes };
                }
                var image = logoPath == null ? null : CompanyLogo.Load(logoPath);
                var kitten = model ?? (kittenPath == null ? null : KittenModel.Load(kittenPath));
                return project.Render(detached, image, kitten, token, matchEdited);
            });
            pendingProjectOpen = name;
            pendingProjectLogo = project.Logo?.FileName;
        }
        catch (MemoryRefusal refusal) { capturedCraft = null; AskMemory(issuing, refusal); }
        catch (Exception e) { EndAction(issuing, "handled failure", e); capturedCraft = null; ReportFailure("Could not open drawing: " + e.Message); }
    }

    static string? pendingProjectLogo;

    static string? drawingNeedingVehicle, selectedVehicleSave, vehicleLoadError;
    static PartTree? loadingDrawingTree;

    static void OfferDrawingVehicle(string name)
    {
        drawingNeedingVehicle = name;
        loadingDrawingTree = null;
        selectedVehicleSave = vehicleLoadError = null;
        try { VehicleSaves.Refresh(); }
        catch (Exception e) { vehicleLoadError = "Could not list saved vehicles: " + e.Message; }
    }

    static bool DrawDrawingVehicleRecovery(VehicleEditor editor, IGameViewport viewport)
    {
        if (drawingNeedingVehicle is not { } name) return false;
        annotationKeysActive = false;
        if (loadingDrawingTree != null)
        {
            if (!ReferenceEquals(editor.EditingSpace.Parts, loadingDrawingTree))
            {
                loadingDrawingTree = null;
                vehicleLoadError = "The active vehicle changed. Choose the vehicle for this drawing.";
            }
            else
            {
                if (ObserveCraft(editor) is not { Pending: false } || busy) return true;
                loadingDrawingTree = null;
                drawingNeedingVehicle = null;
                OpenDrawingProject(editor, name);
                return true;
            }
        }
        const string title = "Load vehicle for drawing";
        if (!ImGui.IsPopupOpen(title)) ImGui.OpenPopup(title);
        CenterDrawingDialog();
        ImGui.SetNextWindowSize(new float2(Math.Min(550, ImGui.GetWindowSize().X - 32), 0), ImGuiCond.Always);
        if (!ImGui.BeginPopupModal(title, ImGuiWindowFlags.AlwaysAutoResize)) return true;
        try
        {
            PrintUiText.Wrapped("Choose the original vehicle, or try the active edited vehicle if every saved part and attachment still matches.");
            if (ObserveCraft(editor) is { PartCount: > 0 } && ImGui.Button("Match drawing to active vehicle"))
            {
                drawingNeedingVehicle = null;
                ImGui.CloseCurrentPopup();
                OpenProjectOnVehicle(editor, name, true);
                return true;
            }
            var saves = VehicleSaves.AsSpan();
            if (saves.IsEmpty) PrintUiText.Wrapped("No saved vehicles were found in this profile.");
            VehicleSave? selected = null;
            ImGui.BeginChild("Vehicle saves", new float2(0, 180));
            try
            {
                foreach (var save in saves)
                {
                    ImGui.PushID(save.Id);
                    if (ImGui.Selectable(save.Id, selectedVehicleSave == save.Id)) selectedVehicleSave = save.Id;
                    ImGui.PopID();
                    if (selectedVehicleSave == save.Id) selected = save;
                }
            }
            finally { ImGui.EndChild(); }
            if (vehicleLoadError != null) PrintUiText.Wrapped(vehicleLoadError);
            ImGui.BeginDisabled(selected == null);
            if (PrintUiStyle.PrimaryButton("Load vehicle and open drawing") && selected != null)
            {
                try
                {
                    var tree = selected.Load(viewport) ?? throw new InvalidOperationException("KSA could not load this vehicle.");
                    editor.LoadVehicle(tree);
                    editor.SetFocusedTree(tree);
                    loadingDrawingTree = tree;
                    ImGui.CloseCurrentPopup();
                }
                catch (Exception e) { vehicleLoadError = e.Message; }
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                drawingNeedingVehicle = null;
                ImGui.CloseCurrentPopup();
            }
        }
        finally { ImGui.EndPopup(); }
        return true;
    }

    static void DrawOpenDrawing(VehicleEditor editor)
    {
        const string popup = "Open editable drawing";
        if (projectsToOpen == null) return;
        if (!ImGui.IsPopupOpen(popup)) ImGui.OpenPopup(popup);
        CenterDrawingDialog();
        ImGui.SetNextWindowSize(new float2(Math.Min(590, ImGui.GetWindowSize().X - 32), 0), ImGuiCond.Always);
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize)) return;
        try
        {
            annotationKeysActive = false;
            if (DrawingHasUnsavedChanges)
            {
                PrintUiText.Wrapped("The current drawing has unsaved changes. Opening another drawing replaces it after loading succeeds.");
                ImGui.BeginDisabled(!PrintIsCurrent || ExportRefreshBlock != null);
                if (ImGui.Button("Save current drawing"))
                {
                    if (HasDrawingFilename) SaveDrawingProject();
                    else BeginDrawingName();
                }
                ImGui.EndDisabled();
                DrawDrawingNameDialog();
            }
            if (projectsToOpen.Length == 0) PrintUiText.Wrapped("No editable drawings saved in this profile.");
            ImGui.BeginChild("Saved drawings", new float2(0, 200));
            try
            {
                foreach (string name in projectsToOpen)
                    if (ImGui.Selectable(name, projectToOpen == name)) projectToOpen = name;
            }
            finally { ImGui.EndChild(); }
            ImGui.BeginDisabled(projectToOpen == null);
            if (PrintUiStyle.PrimaryButton(DrawingHasUnsavedChanges ? "Open without saving" : "Open drawing") && projectToOpen is { } selected)
            {
                OpenDrawingProject(editor, selected);
                projectsToOpen = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                projectsToOpen = null;
                ImGui.CloseCurrentPopup();
            }
        }
        finally { ImGui.EndPopup(); }
    }
}
