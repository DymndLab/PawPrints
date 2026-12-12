using Blueprint.Rendering;
using Brutal.ImGuiApi;
namespace Blueprint;

public sealed partial class BlueprintMod
{
    static bool poseDialog;
    static bool poseKeepSymmetry = true;
    static bool poseUpdating;
    internal static bool PosePopupDrawn
    {
        get; private set;
    }
    static PoseControl[] poseChoices = [];
    static int poseIndex, poseScope, poseView, posePercent;
    static GimbalAngles poseAngles = new(0, 0);
    static readonly GimbalPad posePad = new();


    static PoseControl[] PoseChoices(uint? node, int part)
    {
        var source = sheet?.PoseSource;
        if (source == null || document == null)
            return [];
        var owner = document.Scene.Parts.FirstOrDefault(p => p.Id == part)?.NodeId;
        var hit = source.Controls.FirstOrDefault(c => c.Part == node);
        var selectedOwner = owner ?? hit?.Owner;
        return source.Controls.Where(c => (c.Owner == selectedOwner && selectedOwner.HasValue ||
            c.Owner == null && (c.Part == node || c.Part == owner)) && (c.Driver == null || c.Driver == c.Part)).ToArray();
    }


    static void BeginPose(uint? node, int part, int view)
    {
        poseChoices = PoseChoices(node, part);
        if (poseChoices.Length == 0)
            return;
        poseIndex = 0;
        poseScope = view >= 1000 ? 1 : 0;
        poseView = view;
        poseKeepSymmetry = true;
        poseDialog = true;
        poseUpdating = false;
        PosePopupDrawn = false;
        ReadPoseValue();
    }


    static void ReadPoseValue()
    {
        posePad.Reset();
        var c = poseChoices[poseIndex];
        var poses = document!.Scene.Poses;
        if (poseScope == 1 && document.Details.FirstOrDefault(d => d.ViewId == poseView)?.Magnification is { } lens)
            poses = PartPoses.InheritSourceView(poses, lens.Parent, poseView);
        var setting = PartPoses.Setting(poses, c, poseScope == 0 ? -1 : poseView);
        poseAngles = c.Gimbal is { } g ? g.InHelmFrame().Follow(g,setting?.Angles ?? g.Captured) : new(0,0);
        posePercent = setting?.Percent ?? c.CapturedPercent;
        if (posePercent < 0)
            posePercent = c.CapturedPercent;
    }


    static void QueuePose(PartPose[] poses)
    {
        if (busy || sheet == null || document == null)
            return;
        var current = sheet with
        {
            Scene = document.Scene,
            Labels = document.Labels,
            Details = document.Details
        };
        renderKeepsDocument = true;
        renderAdoptsHistory = false;
        composingLabels = true;
        progress = "Drawing part pose";
        StartRender(token => PosePainting.Rebuild(current, poses, token));
    }


    static void DrawPoseDialog()
    {
        if (poseDialog && !ImGui.IsPopupOpen("Part pose"u8))
            ImGui.OpenPopup("Part pose"u8);
        if (!ImGui.BeginPopupModal("Part pose"u8, ImGuiWindowFlags.AlwaysAutoResize))
            return;
        try
        {
            PosePopupDrawn = true;
            partMenuOpen = true;
            if (!poseDialog || document == null || sheet?.Options != Options)
            {
                poseDialog = false;
                ImGui.CloseCurrentPopup();
                return;
            }
            if (poseUpdating && !busy)
            {
                poseUpdating = false;
                ReadPoseValue();
            }
            PartPose[]? requested = null;
            ImGui.BeginDisabled(busy);
            try
            {
                if (poseChoices.Length > 1)
                {
                    ImGui.SetNextItemWidth(480);
                    if (ImGui.Combo("Control"u8, ref poseIndex, poseChoices.Select((c, i) => $"{c.Name} / {i + 1}").ToArray(), poseChoices.Length))
                        ReadPoseValue();
                }
                var control = poseChoices[poseIndex];
                ImGui.Text(control.Name);
                var linkedControls = PartPoses.Linked(sheet!.PoseSource!, control, true);
                int linked = linkedControls.Select(c => c.Owner ?? c.Part).Distinct().Count();
                ImGui.BeginDisabled(linked < 2);
                ImGui.Checkbox("Keep symmetry", ref poseKeepSymmetry);
                ImGui.EndDisabled();
                ImGui.Text(poseKeepSymmetry && linked > 1 ? $"Affects {linked} linked parts." : "Affects only this part.");
                if (ImGui.RadioButton("All views"u8, poseScope == 0))
                {
                    poseScope = 0;
                    ReadPoseValue();
                }
                ImGui.SameLine();
                if (ImGui.RadioButton("This view only"u8, poseScope == 1))
                {
                    poseScope = 1;
                    ReadPoseValue();
                }
                ImGui.Text(poseScope == 0 ? "Sets all main views and details; clears this part's individual overrides." : "Only " + document.Scene.Views.Single(v => v.Id == poseView).Name + " changes.");
                bool update = false;
                int scope = poseScope == 0 ? -1 : poseView;
                if (control.Gimbal is { } gimbal)
                {
                    var point = gimbal.ToPad(poseAngles);
                    var previous = point;
                    update = posePad.Draw(ref point, gimbal.LimitY > 0, gimbal.LimitZ > 0);
                    if (point != previous) poseAngles = gimbal.FromPad(point);
                    ImGui.Text($"Y (right) {poseAngles.Y:0.00}°    Z (up) {poseAngles.Z:0.00}°");
                    if (ImGui.Button("Neutral"u8))
                    {
                        poseAngles = new(0, 0);
                        update = true;
                    }
                    if (update)
                    {
                        requested = document.Scene.Poses;
                        foreach (var c in PartPoses.Linked(sheet!.PoseSource!, control, poseKeepSymmetry))
                        {
                            var angles = c.Gimbal!.Follow(gimbal.InHelmFrame(), poseAngles);
                            requested = PartPoses.Set(requested, c, scope, 0, angles);
                        }
                    }
                }
                else
                {
                    if (ImGui.Button(control.DeployRetract ? "Retracted"u8 : "Closed / start"u8))
                    {
                        posePercent = 0;
                        update = true;
                    }
                    ImGui.SameLine();
                    if (ImGui.Button(control.DeployRetract ? "Deployed"u8 : "Open / end"u8))
                    {
                        posePercent = 100;
                        update = true;
                    }
                    ImGui.SetNextItemWidth(480);
                    ImGui.SliderInt("Position"u8, ref posePercent, 0, 100, "%d%%"u8);
                    update |= ImGui.IsItemDeactivatedAfterEdit();
                    if (update) requested = Change(posePercent);
                }
                ImGui.Text("Print pose only. Your craft in the Vehicle Editor stays unchanged.");
                PartPose[] Change(int? percent) => PartPoses.SetLinked(sheet!.PoseSource!, document!.Scene.Poses, control, scope, percent, poseKeepSymmetry);
                if (ImGui.Button("Reset to captured"u8))
                    requested = Change(poseScope == 0 ? null : -1);
                if (poseScope == 1)
                {
                    ImGui.SameLine();
                    if (ImGui.Button("Inherit pose"u8))
                        requested = Change(null);
                }
            }
            finally { ImGui.EndDisabled(); }
            if (requested != null && !requested.SequenceEqual(document.Scene.Poses))
            {
                QueuePose(requested);
                poseUpdating = true;
            }
            ImGui.Text(busy ? "Updating pose preview..." : poseChoices[poseIndex].Gimbal != null
                ? "Drag the dot and release to apply. Ctrl+Z undoes the pose after closing."
                : "Release the slider to update. Ctrl+Z can undo changes after closing.");
            if (!busy && status.StartsWith("Preview failed:", StringComparison.Ordinal))
                PrintUiStyle.Warning(status);
            if (ImGui.Button("Done"u8))
            {
                poseDialog = false;
                ImGui.CloseCurrentPopup();
            }
        }
        finally { ImGui.EndPopup(); }
    }
}
