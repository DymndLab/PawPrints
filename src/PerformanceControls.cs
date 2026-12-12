using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Vec = System.Numerics.Vector2;
namespace Blueprint;

public sealed partial class BlueprintMod
{
    static SpecBlock? specDraft, dragSpec;
    static float specOptionsHeight = 660;
    static bool specResize;
    static bool? dragSpecSocket;
    static (RenderScene? Scene, SpecBlock? Block, PartLabel[]? Labels, Vec[] Path) selectedSpecRoute;
    static Vec specPress;
    static int selectedSpec = -1, hoveredSpec = -1;


    static void DeleteSpec(int id)
    {
        if (!CanEditAnnotations || document == null)
            return;
        selectedSpec = -1;
        QueueSpecs(document.Scene.Specs.Where(s => s.Id != id).ToArray());
    }
    static string specError = "";
    static readonly ImInputString specVehicleName = new(512);
    internal static bool SpecPopupDrawn
    {
        get; private set;
    }
    static readonly string[] SpecFormats = ["Compact table", "Stacked metrics"];
    static readonly string[] SpecBarModes = ["Value inside bar", "Value before bar", "Value only"];


    static bool SpecChoices(string label, ref int selected, string[] choices)
    {
        var style = ImGui.GetStyle();
        float width = ImGui.GetContentRegionAvail().X;
        float used = ImGui.CalcTextSize(label).X;
        int before = selected;
        ImGui.PushID(label);
        ImGui.Text(label);
        for (int i = 0; i < choices.Length; i++)
        {
            float buttonWidth = ImGui.CalcTextSize(choices[i]).X + 2 * style.FramePadding.X;
            if (used + style.ItemSpacing.X + buttonWidth <= width)
            {
                ImGui.SameLine();
                used += style.ItemSpacing.X + buttonWidth;
            }
            else used = buttonWidth;
            bool active = before == i;
            if (active)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, 0xFFFFFFFFu);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, 0xFFFFFFFFu);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, 0xFFFFFFFFu);
                ImGui.PushStyleColor(ImGuiCol.Text, 0xFF202020u);
            }
            if (ImGui.Button(choices[i])) selected = i;
            if (active) ImGui.PopStyleColor(4);
        }
        ImGui.PopID();
        return before != selected;
    }

    static uint? SpecOwner(int part) => document?.Scene.Parts.FirstOrDefault(p => p.Id == part)?.NodeId is { } node
        && document.Scene.Performance?.Kinds(node).Any() == true ? node : null;


    static void QueueSpecs(SpecBlock[] specs)
    {
        if (busy || sheet == null || document == null)
            return;
        var current = sheet with
        {
            Scene = document.Scene.WithSpecs(specs)
        };
        var labels = document.Labels.Select(l => l with { ManualPlacement = true }).ToArray();
        renderKeepsDocument = true;
        renderAdoptsHistory = false;
        composingLabels = true;
        progress = "Drawing performance blocks";
        StartRender(token => AnnotationPainting.Compose(current, labels, token) with { Notice = "Performance updated. Drag a heading to move, corner to resize; right-click for options." });
    }


    static IEnumerable<Box> SpecObstacles(int id) => PanelNeighbors(-1000 - id).Concat(document!.Scene.Dimensions.Select(d => HeightDimensions.Place(document.Scene, d).Bounds));


    static SpecBlock? FitSpec(SpecBlock block)
    {
        var scene = document!.Scene;
        var data = scene.Performance!;
        var area = FrameLayout.Area(scene.Options);
        bool existing = scene.Specs.Any(b => b.Id == block.Id);
        if (block.Kind == PartSpecKind.Parachute && block.HiddenMetrics.Length == 0 &&
            block.AdditionalKinds.Length == 0 && ChuteDiagram.GroupCount(data,block) == 1)
        {
            float contentWidth = 0;
            ChuteDiagram.Layout(data,block,block.Bounds.Width-24,block.FontSize,
                text: (value,position,size) => contentWidth = Math.Max(contentWidth,value.Length*NativeText.MonoWidth(size)),
                marker: ChuteDiagram.Marker(scene,document.Labels));
            if (block.Shows(SpecField.Name))
                contentWidth = Math.Max(contentWidth,SpecMetrics.Title(data,block).Length*NativeText.MonoWidth(block.FontSize+2));
            if (block.Reference)
                contentWidth = Math.Max(contentWidth,SpecMetrics.Basis(data,block).Length*NativeText.MonoWidth(block.FontSize));
            block = block with { Bounds = block.Bounds with { Width = Math.Clamp(MathF.Ceiling(contentWidth)+24,300,Math.Max(300,block.Bounds.Width)) } };
        }
        if (existing)
        {
            float height = PerformancePainting.Height(data,block,block.FontSize,scene.Options.TitleBlock?.Title, scene.Options.FlagTable);
            block = block with { Bounds = block.Bounds with { Height = Math.Max(150,MathF.Ceiling(height)) } };
        }
        if (existing && block.Bounds.X >= area.X && block.Bounds.Y >= area.Y && block.Bounds.Right <= area.Right && block.Bounds.Bottom <= area.Bottom
            && SpecObstacles(block.Id).All(o => !o.Overlaps(block.Bounds)) && PerformancePainting.Font(data, block, scene.Options.TitleBlock?.Title, scene.Options.FlagTable) > 0)
            return block;
        var wanted = block.Bounds with
        {
            Height = Math.Max(block.Bounds.Height, PerformancePainting.Height(data, block, block.FontSize, scene.Options.TitleBlock?.Title, scene.Options.FlagTable))
        };
        // Prefer the requested size. When a long block cannot fit, try wider
        // columns before reducing type to the existing table minimum.
        foreach (float width in new[] { wanted.Width, Math.Min(area.Width, 900), Math.Min(area.Width, 1200), area.Width }.Distinct())
        {
            var candidate = block with
            {
                Bounds = wanted with
                {
                    Width = width
                }
            };
            var box = FrameLayout.Clamp(candidate.Bounds with
            {
                Height = Math.Min(area.Height, Math.Max(150, PerformancePainting.Height(data, candidate, candidate.FontSize, scene.Options.TitleBlock?.Title, scene.Options.FlagTable)))
            }, scene.Options, 300, 150);
            var clear = (existing ? null : ClearPanelPlacement(box, SpecObstacles(block.Id).Concat(scene.Visible.Values.Select(v => v.Bounds)).Concat(scene.Captions.Select(c => c.Bounds)), area, false, 300, 150, FrameLayout.Gap, b => PerformancePainting.Font(data, candidate with { Bounds = b }, scene.Options.TitleBlock?.Title, scene.Options.FlagTable) > 0, boundary: PageLayout.TitleBounds(Options)))
                ?? ClearPanelPlacement(box, SpecObstacles(block.Id), area, false, 300, 150, snapPanels ? FrameLayout.Gap : 0, b => PerformancePainting.Font(data, candidate with { Bounds = b }, scene.Options.TitleBlock?.Title, scene.Options.FlagTable) > 0, boundary: PageLayout.TitleBounds(Options));
            if (clear is { } found)
                return block with
                {
                    Bounds = found
                };
        }
        return null;
    }


    static void BeginSpec(int part, int view, bool vehicle = false)
    {
        if (document?.Scene.Performance == null)
            return;
        if (document.Scene.Specs.Length >= 12)
        {
            ReportFailure("This print supports up to 12 performance blocks.");
            return;
        }
        uint? owner = vehicle ? null : SpecOwner(part);
        if (!vehicle && owner == null)
            return;
        var area = FrameLayout.Area(document.Scene.Options);
        int id = document.Scene.Specs.Select(b => b.Id).DefaultIfEmpty(0).Max() + 1;
        var b = new SpecBlock(id, new(area.Right - 650, area.Y, 650, 150), Vehicle: vehicle, EnginePart: owner, ViewId: view, Leader: !vehicle, Line: LeaderLine.Dotted, Tip: defaultTip == (int)LeaderTip.None ? LeaderTip.Dot : (LeaderTip)defaultTip);
        if (vehicle)
            b = b with
            {
                Fields = SpecField.Name | SpecField.Quantity | SpecField.Thrust | SpecField.Isp | SpecField.LoadedMass | SpecField.DryMass | SpecField.FuelMass | SpecField.Twr
            };
        if (owner is { } partId) b = b with { Kind = document.Scene.Performance.Kinds(partId).First() };
        specDraft = b;
        specError = "";
        SpecPopupDrawn = false;
    }


    static bool DrawSpecCanvas(Vec point, float factor, float2 origin, bool hovered, bool editable)
    {
        if (!editable || document?.Scene.Performance == null)
        {
            dragSpec = null; dragSpecSocket = null;
            return false;
        }
        void Outline(Box b, uint color) => ImGui.GetWindowDrawList().AddRect(origin + new float2(b.X * factor, b.Y * factor), origin + new float2(b.Right * factor, b.Bottom * factor), color, 0, ImDrawFlags.None, 2);
        if (dragSpecSocket.HasValue && dragSpec is { } pinned)
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { dragSpec = null; dragSpecSocket = null; return true; }
            if (Vec.Distance(point,specPress) * factor < 2)
            {
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    dragSpec = null;
                    dragSpecSocket = null;
                }
                return true;
            }
            var moved = pinned;
            if (dragSpecSocket.Value)
                moved = SpecLeaderRouting.PinBoxEnd(pinned,point);
            else if (document.Scene.Parts.FirstOrDefault(p => p.NodeId == pinned.EnginePart && document.Scene.Visible.ContainsKey((pinned.ViewId,p.Id))) is { } owner)
            {
                var bounds = document.Scene.Visible[(pinned.ViewId,owner.Id)].Bounds;
                moved = pinned with { LeaderContact = new((point.X-bounds.X)/Math.Max(1,bounds.Width),(point.Y-bounds.Y)/Math.Max(1,bounds.Height)) };
            }
            var path = SpecLeaderRouting.Route(document.Scene,moved,document.Labels);
            for(int i=1;i<path.Length;i++) ImGui.GetWindowDrawList().AddLine(origin+new float2(path[i-1].X,path[i-1].Y)*factor,origin+new float2(path[i].X,path[i].Y)*factor,0xFF8EDD8E,2);
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                dragSpec = null; dragSpecSocket = null;
                if (path.Length >= 2) QueueSpecs(document.Scene.Specs.Select(b => b.Id == pinned.Id ? moved : b).ToArray());
            }
            return true;
        }
        if (dragSpec is { } dragging)
        {
            ImGui.SetMouseCursor(specResize ? ImGuiMouseCursor.ResizeNWSE : ImGuiMouseCursor.ResizeAll);
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                dragSpec = null;
                return true;
            }
            var delta = point - specPress;
            var box = specResize ? dragging.Bounds with
            {
                Width = dragging.Bounds.Width + delta.X,
                Height = dragging.Bounds.Height + delta.Y
            } : dragging.Bounds with
            {
                X = dragging.Bounds.X + delta.X,
                Y = dragging.Bounds.Y + delta.Y
            };
            box = SnapPanel(box, -1000 - dragging.Id, specResize, factor);
            box = specResize ? FrameLayout.Resize(box, Options, 300, 150) : FrameLayout.Clamp(box, Options, 300, 150);
            box = ClearPanelPlacement(box, SpecObstacles(dragging.Id), FrameLayout.Area(Options), specResize, 300, 150, snapPanels ? FrameLayout.Gap : 0, b => PerformancePainting.Font(document.Scene.Performance, dragging with { Bounds = b }, document.Scene.Options.TitleBlock?.Title, document.Scene.Options.FlagTable) > 0, boundary: PageLayout.TitleBounds(Options)) ?? dragging.Bounds;
            if (!specResize)
                box = CanvasMotion.KeepOnPage(box, Options);
            Outline(box, 0xFF8EDD8E);
            PanelGrip(box, factor, origin);
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                dragSpec = null;
                if (box != dragging.Bounds)
                    QueueSpecs(document.Scene.Specs.Select(b => b.Id == dragging.Id ? b with { Bounds = box } : b).ToArray());
            }
            return true;
        }
        if (ControlsLocked || dragTable >= 0 || DetailGesture || partMenuOpen)
            return false;
        foreach (var b in document.Scene.Specs.Reverse())
        {
            bool corner = Vec.Distance(point, new(b.Bounds.Right, b.Bounds.Bottom)) * factor < 18, over = b.Bounds.Contains(point);
            if (b.Id == selectedSpec || hovered && (over || corner))
            {
                Outline(b.Bounds, 0xFF88D8FF);
                PanelGrip(b.Bounds, factor, origin);
            }
            if (b.Id == selectedSpec && b.Leader && !b.Vehicle)
            {
                if (selectedSpecRoute.Scene != document.Scene || selectedSpecRoute.Block != b || selectedSpecRoute.Labels != document.Labels)
                    selectedSpecRoute = (document.Scene,b,document.Labels,SpecLeaderRouting.Route(document.Scene,b,document.Labels));
                var path = selectedSpecRoute.Path;
                if (path.Length >= 2)
                    foreach (bool socket in new[]{true,false})
                    {
                        var end = socket ? path[0] : path[^1];
                        ImGui.GetWindowDrawList().AddCircle(origin+new float2(end.X,end.Y)*factor,5,0xFF88D8FF);
                        if (hovered && Vec.Distance(point,end)*factor <= 8 && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        { specPress = point; dragSpec = b; dragSpecSocket = socket; return true; }
                    }
            }
            if (!hovered || canvasTarget?.Kind != DrawingObjectKind.Performance || canvasTarget?.Id != b.Id || !over && !corner)
                continue;
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                specDraft = b;
                specError = "";
                SpecPopupDrawn = false;
            }
            hoveredSpec = b.Id;
            if (corner || over)
            {
                ImGui.SetMouseCursor(corner ? ImGuiMouseCursor.ResizeNWSE : ImGuiMouseCursor.ResizeAll);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    dragSpec = b;
                    specResize = corner;
                    specPress = point;
                    SelectLabel(-1);
                    selectedSpec = b.Id;
                    selectedDetail = selectedTable = -1;
                }
            }
            return true;
        }
        return false;
    }


    static void DrawSpecDialog()
    {
        if (specDraft != null && !ImGui.IsPopupOpen("Performance block"u8))
            ImGui.OpenPopup("Performance block"u8);
        if (!ImGui.BeginPopupModal("Performance block"u8, ImGuiWindowFlags.AlwaysAutoResize))
            return;
        try
        {
            partMenuOpen = true;
            if (specDraft is not { } b || document?.Scene.Performance is not { } data)
            {
                ImGui.CloseCurrentPopup();
                return;
            }
            string? drawingName = document.Scene.Options.TitleBlock?.Title;
            if (!SpecPopupDrawn)
                specVehicleName.SetValue(SpecMetrics.VehicleName(data, b, drawingName).AsSpan());
            SpecPopupDrawn = true;
            bool narrow = b.Kind == PartSpecKind.Parachute && ((b.ChuteFields & 3) != 3 ||
                SpecMetrics.Equipment(data,b).Rows.Count(r => r.Key.EndsWith("/TYPE")) == 1);
            ImGui.BeginChild("Performance options"u8, new float2(Math.Min(narrow ? 325 : 610, Math.Max(240, ImGui.GetIO().DisplaySize.X - 64)), Math.Min(Math.Max(120, ImGui.GetIO().DisplaySize.Y - 95), specOptionsHeight)));
            try
            {
                if (!b.Vehicle && b.EnginePart is { } part)
                {
                    var choices = data.Kinds(part).OrderBy(k => k == PartSpecKind.Communications ? 0 : 1).ToArray();
                    if (choices.Length > 1)
                    {
                        foreach (var kind in choices)
                        {
                            bool included = b.Kind == kind || b.AdditionalKinds.Contains(kind);
                            string label = kind == PartSpecKind.Tank ? "Tanks" : kind.ToString();
                            var pos = ImGui.GetCursorScreenPos();
                            var pen = ImGui.GetWindowDrawList();
                            float size = ImGui.GetFontSize();
                            var col = ImGui.GetColorU32(ImGuiCol.Text);
                            void IconLine(float x,float y,float u,float v) => pen.AddLine(pos+new float2(x,y)*size,pos+new float2(u,v)*size,col,1.25f);
                            if (kind == PartSpecKind.Communications)
                                CommsDiagram.Draw(CommsArtwork.Signal,new(0,0,size,size),true,12,
                                    (a,z,w) => pen.AddLine(pos+new float2(a.X,a.Y),pos+new float2(z.X,z.Y),col,w));
                            else if (kind == PartSpecKind.Tank)
                            {
                                pen.AddRect(pos+new float2(.1f,.16f)*size,pos+new float2(.6f,.88f)*size,col);
                                IconLine(.15f,.46f,.55f,.46f); IconLine(.6f,.4f,.82f,.65f);
                                IconLine(.82f,.65f,.9f,.36f); IconLine(.9f,.36f,.74f,.19f);
                            }
                            else if (kind == PartSpecKind.Parachute)
                            {
                                IconLine(.05f,.45f,.3f,.15f); IconLine(.3f,.15f,.7f,.15f); IconLine(.7f,.15f,.95f,.45f);
                                IconLine(.05f,.45f,.95f,.45f); IconLine(.05f,.45f,.5f,.95f); IconLine(.95f,.45f,.5f,.95f);
                            }
                            else
                            {
                                IconLine(.32f,.12f,.68f,.12f); IconLine(.32f,.12f,.4f,.43f); IconLine(.68f,.12f,.6f,.43f);
                                IconLine(.4f,.43f,.15f,.87f); IconLine(.6f,.43f,.85f,.87f); IconLine(.15f,.87f,.85f,.87f);
                            }
                            ImGui.Dummy(new float2(size,size)); ImGui.SameLine();
                            if (!ImGui.Checkbox(label,ref included)) continue;
                            var selected = choices.Where(k => k == kind ? included : k == b.Kind || b.AdditionalKinds.Contains(k)).ToArray();
                            if (selected.Length > 0)
                                b = b with { Kind = selected[0], AdditionalKinds = selected.Skip(1).ToArray(), HiddenMetrics = [] };
                        }
                    }
                }
                PrintUiText.Wrapped(SpecMetrics.Title(data, b, drawingName));
                if (b.Vehicle)
                {
                    bool followsTitle = b.VehicleName == null;
                    if (ImGui.Checkbox("Use title-block title", ref followsTitle))
                    {
                        b = b with
                        {
                            VehicleName = followsTitle ? null : specVehicleName.ToString()
                        };
                        specVehicleName.SetValue(SpecMetrics.VehicleName(data, b, drawingName).AsSpan());
                    }
                    if (followsTitle)
                        specVehicleName.SetValue(SpecMetrics.VehicleName(data, b, drawingName).AsSpan());
                    ImGui.BeginDisabled(followsTitle);
                    ImGui.SetNextItemWidth(420);
                    bool renamed = ImGui.InputText("Vehicle name", specVehicleName);
                    specVehicleName.EvaluateLength();
                    if (renamed)
                        b = b with
                        {
                            VehicleName = specVehicleName.ToString()
                        };
                    ImGui.EndDisabled();
                    PrintUiText.Wrapped(followsTitle
                        ? "Follows the drawing title; uses the captured craft name when the title is blank."
                        : "This name applies only to this performance block.");
                }
                int format = b.Format;
                if (b.Kind is not (PartSpecKind.Communications or PartSpecKind.Parachute) && SpecChoices("Format", ref format, SpecFormats))
                    b = b with
                    {
                        Format = format
                    };
                if (b.Kind == PartSpecKind.Parachute)
                {
                    var roles = SpecMetrics.Equipment(data,b).Rows.Where(r => r.Key.EndsWith("/TYPE")).Select(r => r.Text).ToHashSet();
                    var draft = b;
                    void Toggle(string label,int bit)
                    {
                        bool on = (draft.ChuteFields & bit) != 0;
                        if (ImGui.Checkbox(label,ref on))
                            draft = draft with { ChuteFields = draft.ChuteFields ^ bit, HiddenMetrics = [] };
                    }
                    if (roles.Contains("Main")) Toggle("Main",1);
                    if (roles.Count > 1) ImGui.SameLine();
                    if (roles.Contains("Drogue")) Toggle("Drogue",2);
                    var style = ImGui.GetStyle();
                    float available = ImGui.GetContentRegionAvail().X;
                    float CheckboxWidth(string label) => ImGui.GetFrameHeight() + style.ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;
                    bool inline = CheckboxWidth("Deployment") + CheckboxWidth("Hardware Details") +
                        CheckboxWidth("Limits") + 2 * style.ItemSpacing.X <= available;
                    Toggle("Deployment", ChuteDiagram.Deployment);
                    if (inline) ImGui.SameLine();
                    Toggle("Hardware Details", ChuteDiagram.Hardware);
                    if (inline) ImGui.SameLine();
                    Toggle("Limits", ChuteDiagram.Limits);

                    int arrangement = draft.ChuteCrown ? 0 : 1;
                    if (SpecChoices("Canopy Display", ref arrangement, ["Crown", "Staggered"]))
                        draft = draft with { ChuteCrown = arrangement == 0, HiddenMetrics = [] };
                    int columns = (roles.Contains("Main") && (draft.ChuteFields & 1)!=0 ? 1 : 0) +
                        (roles.Contains("Drogue") && (draft.ChuteFields & 2)!=0 ? 1 : 0);
                    b = draft;
                    if (!document.Scene.Specs.Any(s => s.Id == b.Id))
                        b = b with { Bounds = b.Bounds with { Width = columns == 2 ? 880 : 440 } };
                    if (columns == 0) ImGui.Text("Select Main or Drogue to place this block.");
                    else if (b.HiddenMetrics.Length == 0)
                    {
                        ImGui.Separator();
                        ImGui.Text("Preview");
                        var pos = ImGui.GetCursorScreenPos();
                        var draw = ImGui.GetWindowDrawList();
                        int f = (int)Math.Ceiling(ImGui.GetFontSize());
                        float w = Math.Min(columns == 2 ? 550 : 275, ImGui.GetContentRegionAvail().X);
                        float h = ChuteDiagram.Layout(data,b,w,f,
                            (a,z,ink) => draw.AddLine(pos+new float2(a.X,a.Y),pos+new float2(z.X,z.Y),ImGui.GetColorU32(ImGuiCol.Text,ink),1),
                            (s,p,size) =>
                            {
                                var at = pos + new float2(p.X,p.Y);
                                uint ink = ImGui.GetColorU32(ImGuiCol.Text);
                                draw.AddText(ImGui.GetFont(),size,at,ink,s);
                                if (ChuteDiagram.IsHeading(s))
                                    draw.AddText(ImGui.GetFont(),size,at+new float2(.8f,0),ink,s);
                                string marker = ChuteDiagram.Marker(document.Scene,document.Labels);
                                if (s.EndsWith(" " + marker,StringComparison.Ordinal))
                                {
                                    float offset = ImGui.CalcTextSize(s[..^marker.Length]).X * size / ImGui.GetFontSize();
                                    draw.AddText(ImGui.GetFont(),size,at+new float2(offset+.8f,0),ink,marker);
                                }
                            },
                            ChuteDiagram.Marker(document.Scene, document.Labels));
                        ImGui.Dummy(new float2(w,h));
                        if (!document.Scene.Options.FlagTable && ChuteDiagram.ShowsDeviation(data,b))
                            ImGui.Text("*" + ChuteDiagram.DeviationNote);
                    }
                }
                else if (b.IsEquipment)
                {
                    if (b.Kind == PartSpecKind.Communications)
                    {
                        int role = (int)b.CommsArt;
                        if (SpecChoices("Artwork", ref role, ["SIGNAL", "RELAY", "GROUND"]))
                            b = b with { CommsArt = (CommsArtwork)role, CommsStandard = b.CommsStandard ?? false };
                        int layout = CommsDiagram.Used(b) ? (b.CommsStandard == true ? 1 : 0) : 2;
                        string[] layouts = layout == 2 ? ["COMPACT", "FULL", "Stacked metrics"] : ["COMPACT", "FULL"];
                        if (SpecChoices("Layout", ref layout, layouts))
                            b = b with { CommsStandard = layout == 1, Format = 0 };
                    }
                    ImGui.Text("Show fields");
                    bool showName = b.Shows(SpecField.Name);
                    if (ImGui.Checkbox("NAME", ref showName))
                        b = b with { Fields = showName ? b.Fields | SpecField.Name : b.Fields & ~SpecField.Name };
                    foreach (var metric in SpecMetrics.Equipment(data, b).Rows)
                    {
                        bool show = !b.HiddenMetrics.Contains(metric.Key);
                        if (ImGui.Checkbox(metric.Label + "##" + metric.Key, ref show))
                            b = b with { HiddenMetrics = show ? b.HiddenMetrics.Where(k => k != metric.Key).ToArray() : [.. b.HiddenMetrics, metric.Key] };
                    }
                }
                else
                {
                    bool vac = (b.Environment & 1) != 0, asl = (b.Environment & 2) != 0;
                    if (ImGui.Checkbox("VAC", ref vac) && (!vac && asl || vac))
                        b = b with
                        {
                            Environment = vac ? b.Environment | 1 : b.Environment & ~1
                        };
                    ImGui.SameLine();
                    if (ImGui.Checkbox("ASL", ref asl) && (!asl && vac || asl))
                        b = b with
                        {
                            Environment = asl ? b.Environment | 2 : b.Environment & ~2
                        };
                    if (b.Vehicle)
                    {
                        string[] scopes = ["All installed engines", .. data.Stages.Select(s => "Stage " + s.Number + " / KSA " + s.Environment), "Custom engine group"];
                        int scope = b.Stage >= 0 ? Array.FindIndex(data.Stages, s => s.Number == b.Stage) + 1 : b.SelectedEngines != null ? scopes.Length - 1 : 0;
                        if (SpecChoices("Scope", ref scope, scopes))
                            b = b with
                            {
                                Stage = scope > 0 && scope < scopes.Length - 1 ? data.Stages[scope - 1].Number : -1,
                                SelectedEngines = scope == scopes.Length - 1 ? data.Engines.Select(e => e.Id).ToArray() : null
                            };
                        if (b.SelectedEngines != null)
                            foreach (var e in data.Engines)
                            {
                                bool yes = b.SelectedEngines.Contains(e.Id);
                                if (ImGui.Checkbox(e.Name + " / " + e.Id, ref yes))
                                    b = b with
                                    {
                                        SelectedEngines = yes ? [.. b.SelectedEngines, e.Id] : b.SelectedEngines.Where(id => id != e.Id).ToArray()
                                    };
                            }
                        PrintUiText.Wrapped("Installed/custom engine totals use captured whole-vehicle mass. Stage uses its initial active engine set and mass. Burn time and delta-v follow KSA's staged fuel-feed estimate and its labeled VAC/ASL environment; no estimate is invented for custom groups.");
                    }
                    else
                    {
                        bool group = b.Identical, combined = b.Combined;
                        if (ImGui.Checkbox("Group identical engines", ref group))
                            b = b with
                            {
                                Identical = group
                            };
                        if (ImGui.Checkbox("Combined group ratings", ref combined))
                            b = b with
                            {
                                Combined = combined
                            };
                        ImGui.Text(SpecMetrics.Engines(data, b).Select(e => e.Part).Distinct().Count() + " engine part(s)");
                    }
                    ImGui.Separator();
                    ImGui.Text("Show fields");
                    void Field(SpecField field, string title)
                    {
                        bool value = b.Shows(field);
                        if (ImGui.Checkbox(title, ref value))
                            b = b with
                            {
                                Fields = value ? b.Fields | field : b.Fields & ~field
                            };
                    }
                    Field(SpecField.Name, "Name");
                    Field(SpecField.Quantity, "Engine quantity");
                    Field(SpecField.Thrust, "Thrust");
                    Field(SpecField.Isp, "Specific impulse");
                    Field(SpecField.Propellants, "Propellants");
                    Field(SpecField.Throttle, "Throttle range");
                    Field(SpecField.Gimbal, "Gimbal range / angle diagram");
                    Field(SpecField.Flow, "Propellant flow");
                    Field(SpecField.DryMass, "Dry mass");
                    if (b.Vehicle)
                    {
                        Field(SpecField.LoadedMass, "Loaded mass");
                        Field(SpecField.FuelMass, "Stored mass (stage: propellant)");
                        Field(SpecField.Twr, "TWR (Earth g0)");
                        Field(SpecField.BurnTime, "Estimated burn time");
                        Field(SpecField.DeltaV, "Estimated delta-v");
                        Field(SpecField.Dimensions, "Craft dimensions");
                        Field(SpecField.PartCount, "Part count");
                        Field(SpecField.Loading, "Loading by substance");
                    }
                }
                if (CommsDiagram.Used(b))
                {
                    ImGui.Separator();
                    ImGui.Text("Preview");
                    var pos = ImGui.GetCursorScreenPos();
                    var draw = ImGui.GetWindowDrawList();
                    int size = (int)Math.Ceiling(ImGui.GetFontSize());
                    float width = Math.Min(ImGui.GetContentRegionAvail().X, Math.Min(550, (b.Bounds.Width - 24) * size / b.FontSize));
                    float bandTop = -1, bandBottom = -1;
                    uint PreviewColor(float y) => ImGui.GetColorU32(y >= bandTop && y < bandBottom ? ImGuiCol.WindowBg : ImGuiCol.Text);
                    float h = CommsDiagram.Layout(data,b,width,size,
                        (s,p,f) => draw.AddText(ImGui.GetFont(),f,pos+new float2(p.X,p.Y),ImGui.GetColorU32(ImGuiCol.Text),s),
                        (a,z,w) => draw.AddLine(pos+new float2(a.X,a.Y),pos+new float2(z.X,z.Y),ImGui.GetColorU32(ImGuiCol.Text),w),
                        (s,p,f) =>
                        {
                            var at = pos+new float2(p.X,p.Y);
                            uint ink = PreviewColor(p.Y);
                            draw.AddText(ImGui.GetFont(),f,at,ink,s);
                            draw.AddText(ImGui.GetFont(),f,at+new float2(.8f,0),ink,s);
                        },
                        (top,bottom,span) =>
                        {
                            bandTop = top;
                            bandBottom = bottom;
                            draw.AddRectFilled(pos + new float2(0,top),pos + new float2(span,bottom),ImGui.GetColorU32(ImGuiCol.Text));
                        });
                    ImGui.Dummy(new float2(width,h));
                }
                if (b.Format == 1 && !CommsDiagram.Used(b))
                {
                    ImGui.Separator();
                    int mode = b.BarMode;
                    if (SpecChoices("Numeric style", ref mode, SpecBarModes))
                        b = b with
                        {
                            BarMode = mode
                        };
                    if (ImGui.CollapsingHeader("Individual metric styles"u8))
                    {
                        string[] choices = ["Use block style", .. SpecBarModes];
                        foreach (var row in SpecMetrics.Rows(data, b).Where(r => r.Text == null && !r.Angle))
                        {
                            var old = b.Styles?.FirstOrDefault(s => s.Key == row.Key);
                            int choice = old == null ? 0 : old.Mode + 1;
                            float max = (float)(old?.Maximum ?? 0);
                            bool changed = SpecChoices(row.Label, ref choice, choices);
                            changed |= ImGui.InputFloat("Bar maximum##" + row.Key, ref max);
                            if (changed)
                                b = b with
                                {
                                    Styles = [.. (b.Styles ?? []).Where(s => s.Key != row.Key), .. (choice == 0 ? Array.Empty<MetricStyle>() : [new MetricStyle(row.Key, choice - 1, float.IsFinite(max) ? Math.Max(0, max) : 0)])]
                                };
                        }
                        PrintUiText.Wrapped("Maximum 0 chooses a labeled automatic range. Values use the units printed on the metric.");
                    }
                }
                ImGui.Separator();
                int font = b.FontSize;
                if (ImGui.SliderInt("Text size"u8, ref font, 14, 40))
                    b = b with
                    {
                        FontSize = font
                    };
                bool border = b.Border, fill = b.Fill, reference = b.Reference;
                if (ImGui.Checkbox("Border", ref border))
                    b = b with
                    {
                        Border = border
                    };
                if (!Options.FreeLayout && ImGui.Checkbox("Paper background", ref fill))
                    b = b with
                    {
                        Fill = fill
                    };
                if (ImGui.Checkbox("Calculation basis / reference notes", ref reference))
                    b = b with
                    {
                        Reference = reference
                    };
                if (!b.Vehicle)
                {
                    int line = b.Leader ? (int)b.Line + 1 : 0;
                    if (SpecChoices("Leader", ref line, ["None", .. LineNames]))
                        b = b with
                        {
                            Leader = line != 0,
                            Line = line == 0 ? b.Line : (LeaderLine)(line - 1),
                            Tip = b.Tip == LeaderTip.None ? LeaderTip.Dot : b.Tip
                        };
                    if (b.Leader)
                    {
                        int tip = (int)b.Tip;
                        if (SpecChoices("Endpoint", ref tip, TipNames[..3]))
                            b = b with { Tip = (LeaderTip)tip };
                    }
                }
            }
            finally { specOptionsHeight = Math.Max(150, ImGui.GetCursorPosY() + 16); ImGui.EndChild(); }
            specDraft = b;
            if (specError.Length > 0)
                PrintUiText.Wrapped(specError);
            bool noChutes = b.Kind == PartSpecKind.Parachute && !SpecMetrics.Equipment(data,b).Rows.Any(r =>
                r.Key.EndsWith("/TYPE") && (b.ChuteFields & (r.Text == "Drogue" ? 2 : 1)) != 0);
            ImGui.BeginDisabled(noChutes);
            bool apply = ImGui.Button("Apply block"u8);
            ImGui.EndDisabled();
            if (apply)
            {
                var fitted = FitSpec(b);
                if (fitted == null)
                    ReportFailure("No clear room for this block. Hide fields or move/resize another table or detail, then try again.");
                else
                {
                    specDraft = null;
                    ImGui.CloseCurrentPopup();
                    if (document.Scene.Specs.Any(s => s.Id == b.Id))
                        QueueSpecs([.. document.Scene.Specs.Where(s => s.Id != b.Id), fitted]);
                    else
                        PlaceSpec(fitted);
                }
            }
            if (document.Scene.Specs.Any(s => s.Id == b.Id))
            {
                ImGui.SameLine();
                if (ImGui.Button("Remove block"u8))
                {
                    specDraft = null;
                    ImGui.CloseCurrentPopup();
                    QueueSpecs(document.Scene.Specs.Where(s => s.Id != b.Id).ToArray());
                }
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"u8))
            {
                specDraft = null;
                ImGui.CloseCurrentPopup();
            }
        }
        finally { ImGui.EndPopup(); }
    }
}
