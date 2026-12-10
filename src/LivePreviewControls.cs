using Blueprint.Rendering;
using Brutal.ImGuiApi;
using System.Globalization;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static bool livePreviewUpdates, printStyleDirty, renderAppliesSettings;
    static readonly PreviewUpdateGate livePreviewGate = new();
    static bool PrintIsCurrent => sheet != null && sheet.Options == Options && !printStyleDirty;

    static Sheet PendingStyle(Sheet current)
    {
        if (!printStyleDirty || current.Scene == null)
            return current;
        return PrintStyles.Apply(current, (LeaderLine)defaultLine, (LeaderTip)defaultTip);
    }

    static void RefreshTitleBlock()
    {
        if (sheet == null || document == null) return;
        var current = sheet with { Scene = document.Scene, Labels = document.Labels, Details = document.Details };
        var main = sheet.PoseMain ?? basePrint ?? sheet;
        var desired = sheet.Options with { TitleBlockVisible = titleBlockVisible, ProjectionAngle = CurrentProjectionAngle };
        renderKeepsDocument = true;
        renderAdoptsHistory = false;
        renderAppliesSettings = true;
        composingLabels = true;
        StartRender(token => current.PoseSource == null
            ? PreviewUpdates.RenderBlank(current, desired, token)
            : PreviewUpdates.Render(current, main, desired, token));
    }

    static void PollLivePreview()
    {
        if (!livePreviewUpdates || !open || sheet == null || document == null || ShowingTemplates || setupStage != SetupStage.Editing)
            return;
        if (PrintIsCurrent)
        {
            livePreviewGate.Reset();
            return;
        }
        // Incomplete dates are ordinary typing states, not popup errors.
        bool datesReady = new[] { drawDate.ToString(), approvalDate.ToString() }
            .All(s => s.Length == 0 || DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
        var request = new PreviewRequest(Options, defaultLine, defaultTip, printStyleDirty);
        if (!livePreviewGate.Ready(request, Environment.TickCount64, livePreviewUpdates, busy,
            ControlsLocked || partMenuOpen || ImGui.IsMouseDown(ImGuiMouseButton.Left) || !datesReady))
            return;
        if (NeedsCaptureForSettings(request.Options)) return;
        StartSettingsPreview(request.Options);
    }

    static bool NeedsCaptureForSettings(PrintOptions desired) => sheet?.PoseSource == null &&
        (sheet?.Options.Page != desired.Page || desired.PartsTable || desired.FlagTable);

    static void StartSettingsPreview(PrintOptions desired)
    {
        if (sheet == null || document == null) return;
        var current = PendingStyle(sheet with { Scene = document.Scene, Labels = document.Labels, Details = document.Details });
        var main = sheet.PoseMain ?? basePrint ?? sheet;
        composingLabels = true;
        renderKeepsDocument = true;
        renderAdoptsHistory = false;
        renderAppliesSettings = true;
        progress = "Updating preview";
        PrintDiagnostics.Record("preview.live.begin");
        StartRender(token => current.PoseSource == null
            ? PreviewUpdates.RenderBlank(current, desired, token)
            : PreviewUpdates.Render(current, main, desired, token));
    }

    static (int Target, int Orientation, int Aspect, int Width, int Height, DesktopInsets Insets,
        DesktopIcons? Icons, int Labels, int Captions, int Title, bool Parts, bool Flags,
        bool Zones, int Theme, bool Grid, int Wear) LayoutValues(PrintOptions o) =>
        (o.OutputTarget == DrawingOutput.DesktopBackground ? 0 : 1, o.Orientation, o.Aspect,
        o.CustomWidth, o.CustomHeight, o.WallpaperInsets, o.WallpaperIcons, o.LabelPercent,
        o.CaptionPercent, o.TitlePercent, o.PartsTable, o.FlagTable, o.Zones, o.Theme, o.Grid,
        o.Archive ? o.WearLevel : 0);

    static void AdoptLayoutSettings(PrintOptions o)
    {
        if (wallpaperInsets != o.WallpaperInsets) sheetTaskbar.Reset();
        (outputTarget, pageOrientation, pageAspect, customWidth, customHeight, wallpaperInsets,
            wallpaperIcons, labelPercent, captionPercent, titlePercent, partsTable, flagTable,
            zones, theme, grid, archivalWear) = LayoutValues(o);
        customWidthEdit = customWidth;
        customHeightEdit = customHeight;
        if (o.OutputTarget == DrawingOutput.DesktopBackground && o.Orientation == 3)
        {
            desktopPreset = DesktopIndex(new(customWidth, customHeight));
            if (desktopPreset == DesktopSizes.Length) lastCustomDesktop = new(customWidth, customHeight);
        }
    }

    static void DrawDiscardLayoutChanges()
    {
        if (sheet == null) return;
        var applied = sheet.Options;
        bool pending = LayoutValues(Options) != LayoutValues(applied) ||
            customWidthEdit != customWidth || customHeightEdit != customHeight;
        ImGui.BeginDisabled(!pending);
        if (ImGui.Button("Discard layout changes"u8))
        {
            AdoptLayoutSettings(applied);
            livePreviewGate.Reset();
        }
        ImGui.EndDisabled();
        PrintUiStyle.Help("Restore the layout settings from the current drawing before leaving this tab.");
    }

    static void AdoptPrintSettings(PrintOptions o)
    {
        AdoptLayoutSettings(o);
        frontDirection = o.FrontDirection;
        projectionStyle = o.DrawingAngle == 1 ? 1 : 0;
        titleBlockVisible = o.TitleBlockVisible;
        view = o.View;
        emphasis = o.Emphasis >= 10 ? 2 : o.Emphasis >= 5 ? 1 : 0;
        layout = o.Layout; visibleViews = o.VisibleViews; captions = o.Captions;
        drawingSize = o.DrawingSize; brand = o.Brand; arrangement = o.Arrangement;
        boxLayout = o.Boxes ?? boxLayout; drawingPlacement = o.Drawing;
        if (o.TitleBlock is { } t)
        {
            companyText.SetValue(t.Company.AsSpan()); creatorText.SetValue(t.Creator.AsSpan());
            creatorInitials.SetValue(t.CreatorInitials.AsSpan()); drawDate.SetValue(t.DrawingDate.AsSpan());
            approverText.SetValue(t.Approver.AsSpan()); approverInitials.SetValue(t.ApproverInitials.AsSpan());
            approvalDate.SetValue(t.ApprovalDate.AsSpan()); drawingTitle.SetValue(t.Title.AsSpan());
            drawingSubtitle.SetValue(t.Subtitle.AsSpan()); drawingRevision.SetValue(t.Revision.AsSpan());
            calculateScale = string.IsNullOrWhiteSpace(t.Scale); drawingScale.SetValue(t.Scale.AsSpan());
            initialsChoice = Array.IndexOf(InitialsFont.Names, InitialsFont.Normalize(t.InitialsStyle));
            approverStyleChoice = Array.IndexOf(InitialsFont.Names, InitialsFont.Normalize(t.ApproverInitialsStyle, InitialsFont.ApproverFace));
            creatorInitialsSize = t.CreatorInitialsSize; approverInitialsSize = t.ApproverInitialsSize;
            creatorInitialsPixels = t.CreatorInitialsPixels; approverInitialsPixels = t.ApproverInitialsPixels;
            selectedLogo = t.Logo;
            logoName = selectedLogo == null ? "" : knownLogoNames.TryGetValue(selectedLogo, out var name) ? name : logoName;
        }
    }
}
