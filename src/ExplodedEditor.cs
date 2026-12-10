using System.Diagnostics;
using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.GlfwApi;
using Brutal.Numerics;
using Vec = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static uint? partMenuNode;
    static bool detailScopeOpen, detailCommitQueued;
    static int selectedDetail = -1, detailCaptionMenuId = -1, detailFontSize;
    static ExplodedDetail? pendingDetail, dragDetail, detailEdit;
    static uint? dragGroup, selectedGroup;
    static readonly Dictionary<(bool Single, bool Slide), Dictionary<uint, V3>> groupDragModes = [];
    static Dictionary<int, uint> groupDragParts = [];
    static (bool Single, bool Slide)? groupDragMode;
    static bool resizeDetail;
    static Vec detailPress, detailOffset;
    static readonly ImInputString detailCaption = new(256);


    static bool UpdateDetailSelection(Vec point, float factor, bool hovered)
    {
        if (selectedDetail < 0 && dragDetail == null)
            return false;
        if (dragDetail == null && hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var selected = document?.Details.FirstOrDefault(d => d.Id == selectedDetail);
            var rendered = sheet?.Scene?.Details.FirstOrDefault(d => d.Definition.Id == selectedDetail);
            bool overHandle = selected != null && (rendered?.CaptionBounds.Contains(point) == true || Vec.Distance(point, new(selected.Bounds.Right, selected.Bounds.Bottom)) * factor < 18);
            bool overPart = selected != null && document?.Scene.Pick(point)?.View == selected.ViewId;
            if (!overHandle && !overPart)
                SelectDetail(-1);
        }
        return false;
    }
    static bool DetailGesture => pendingDetail != null || dragDetail != null || detailScopeOpen || dragTable >= 0;


    static void ResetDetailEditor()
    {
        viewSizeDialog = false;
        CancelDetailGesture();
        selectedDetail = -1;
        detailEdit = null;
        selectedGroup = null;
        selectedTable = -1;
    }


    static void CancelDetailGesture()
    {
        circleResize = null;
        pendingDetail = null;
        dragDetail = null;
        dragGroup = null;
        groupDragModes.Clear();
        groupDragMode = null;
        groupDragParts.Clear();
        detailScopeOpen = false;
        ClearScope();
        dragTable = -1;
    }


    static void SelectDetail(int id)
    {
        if (id >= 0)
            selectedTable = selectedHeight = -1;
        selectedDetail = id;
        selectedLabel = -1;
        detailEdit = document?.Details.FirstOrDefault(d => d.Id == id);
        if (detailEdit != null)
            listedObject = new(DrawingObjectKind.View, detailEdit.ViewId);
        else if (listedObject is { Kind: DrawingObjectKind.View, Id: >= 1000 })
            listedObject = null;
        detailCaption.SetValue((detailEdit?.Caption ?? "").AsSpan());
        selectedGroup = null;
    }


    static void BeginExplodedPlacement()
    {
        if (document == null)
            return;
        if (document.Details.Length >= ExplodedPainting.Limit)
        {
            ReportFailure($"Up to {ExplodedPainting.Limit} exploded details per sheet.");
            return;
        }
        if (sheet?.PoseSource == null)
        {
            if (KSA.Program.Editor is { } editor && !busy)
            {
                captureForDetail = true;
                Generate(editor);
                if (pendingScan == null && renderTask == null)
                    captureForDetail = false;
            }
            return;
        }
        pickingPartTool = false;
        BeginDetail(ExplodedPainting.WholeCraftRoot(sheet.PoseSource.Assembly));
    }


    static ExplodedDetail NewDetail(uint scope, uint seed, string caption)
    {
        int id = Enumerable.Range(1, ExplodedPainting.Limit).First(i => !document!.Details.Any(d => d.Id == i));
        var area = PageLayout.Drawing(Options);
        var frame = ExplodedPainting.ClampFrame(new(area.X, area.Y, Math.Min(900, area.Width), Math.Min(800, area.Height)), Options);
        return new(id, scope, frame, caption, Seed: seed, GuideLine: (LeaderLine)defaultLine);
    }


    static void QueueDetails(ExplodedDetail[] details, RenderedDetail? prepared = null)
    {
        if (busy || basePrint?.DetailSource == null || sheet == null || document == null)
            return;
        var original = sheet.PoseMain ?? basePrint;
        original = original with
        {
            Options = sheet.Options,
            Scene = original.Scene!.WithOptions(sheet.Options)
        };
        var current = sheet;
        var labels = document.Labels;
        var tables = document.Tables;
        composingLabels = true;
        renderKeepsDocument = true;
        detailCommitQueued = true;
        progress = "Drawing exploded detail";
        status = progress;
        StartRender(token =>
        {
            long started = Stopwatch.GetTimestamp();
            var result = ExplodedPainting.Compose(original, current, details, labels, token, true, tables, placement: prepared);
            PrintDiagnostics.Record($"drawing.exploded.edit details={details.Length} page_pixels={(long)result.PixelWidth * result.PixelHeight} compose_ms={(long)Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
            return result with { Notice = "Exploded detail updated. Drag its caption to move; drag the lower-right corner to resize." };
        }, prepared == null ? 0 : prepared.Pixels.Ink.LongLength + 4L * prepared.Pixels.MeshOwners.LongLength);
    }


    static void QueueDetail(ExplodedDetail detail) => QueuePreparedDetail(detail, null);

    static void QueuePreparedDetail(ExplodedDetail detail, RenderedDetail? prepared)
    {
        selectedDetail = detail.Id;
        var old = document!.Details.FirstOrDefault(d => d.Id == detail.Id);
        detail = DetailFrames.PrepareEdit(old, detail, Options);
        var existing = document!.Details;
        QueueDetails(existing.Any(d => d.Id == detail.Id) ? existing.Select(d => d.Id == detail.Id ? detail : d).ToArray() : [.. existing, detail], prepared);
    }


    static void DeleteDetail(int? requested = null) => DeleteDetailCore(requested, confirmed: false);

    static void DeleteDetailCore(int? requested, bool confirmed)
    {
        int id = requested ?? selectedDetail;
        if (!CanEditAnnotations || id < 0)
            return;
        if (!confirmed && document!.Details.Any(d => d.Id == id && d.SourceIssue != DetailSourceIssue.None))
        {
            missingDetailDelete = id;
            return;
        }
        QueueDetails(document!.Details.Where(d => d.Id != id && d.Magnification?.Parent != 1000 + id).ToArray());
        selectedDetail = -1;
        detailEdit = null;
    }


    static void DrawDetailControls()
    {
        if (document == null || basePrint?.DetailSource == null)
            return;
        ImGui.Separator();
        ImGui.Text("Detail views");
        if (document.Details.Length == 0)
        {
            PrintUiText.Wrapped("Choose Place > Exploded View to open the exploded view creator, or right-click a part and choose Add exploded detail view.");
            return;
        }
        var names = new[] { "Select detail..." }.Concat(document.Details.Select(d => string.IsNullOrEmpty(d.Caption) ? d.Heading : $"{d.Heading} / {d.Caption}")).ToArray();
        int index = Array.FindIndex(document.Details, d => d.Id == selectedDetail) + 1;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##Choose detail"u8, ref index, names, names.Length))
            SelectDetail(index == 0 ? -1 : document.Details[index - 1].Id);
        if (detailEdit == null)
            return;
        if (detailEdit.Magnification != null)
        {
            ImGui.BeginDisabled(ControlsLocked || sheet?.Options != Options);
            if (ImGui.Button("Adjust detail scale")) BeginViewSize(detailEdit.ViewId);
            if (ImGui.Button("Delete detail")) DeleteDetail();
            ImGui.EndDisabled();
            return;
        }
        if (detailEdit.SourceIssue != DetailSourceIssue.None)
        {
            DrawUnresolvedDetail(detailEdit);
            return;
        }
        ImGui.BeginDisabled(ControlsLocked || sheet?.Options != Options);
        try
        {
            ImGui.Text("Detail caption");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##Detail caption"u8, detailCaption);
            detailCaption.EvaluateLength();
            int direction = detailEdit.View - 1;
            ImGui.Text("View");
            ImGui.SetNextItemWidth(-1);
            string[] directions = ["Front", "Side", "Top", "Isometric"];
            if (ImGui.Combo("##Detail view"u8, ref direction, directions, directions.Length))
                detailEdit = detailEdit with
                {
                    View = direction + 1,
                    Camera = null
                };
            var sizing = detailEdit.Sizing ?? sheet?.Scene?.Details.FirstOrDefault(d => d.Definition.Id == detailEdit.Id)?.Sizing;
            if (sizing != null)
            {
                float ratio = sizing.Ratio;
                ImGui.Text("Part scale 1 :");
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputFloat("##Detail part scale"u8, ref ratio))
                    detailEdit = detailEdit with
                    {
                        Sizing = sizing with
                        {
                            Ratio = ratio
                        }
                    };
                if (ImGui.IsItemHovered())
                    PrintUiText.Tooltip(Options.FreeLayout ? "Smaller numbers make parts larger. The frame follows the assembly; drag its corner to scale the whole view."
                        : "Smaller numbers make parts larger without moving their centres. Resize the box to change their spread.");
            }
            float separation = detailEdit.Separation;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.SliderFloat("##Separation"u8, ref separation, 0, 3, "Separation %.2f"u8))
                detailEdit = detailEdit with
                {
                    Separation = separation,
                    Camera = null
                };
            int axis = detailEdit.Axis;
            string[] axes = ["Auto X / Y / Z", "Root X axis", "Root Y axis", "Root Z axis"];
            ImGui.Text("Separation axis");
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##Spread axis"u8, ref axis, axes, axes.Length))
                detailEdit = detailEdit with
                {
                    Axis = axis,
                    Camera = null
                };
            bool guides = detailEdit.Guides;
            if (ImGui.Checkbox("Assembly guide lines", ref guides))
                detailEdit = detailEdit with
                {
                    Guides = guides
                };
            if (ImGui.Button("Apply detail settings"u8))
                QueueDetail(detailEdit with
                {
                    Caption = AnnotationText.Clean(detailCaption.ToString(), 60)
                });
            if (ImGui.Button("Edit exploded view"u8))
                BeginDetail(detailEdit.Seed ?? detailEdit.Scope, detailEdit.Id);
            if (ImGui.Button("Fit parts to box"u8))
                QueueDetail(detailEdit with
                {
                    Camera = null,
                    Sizing = null
                });
            var source = basePrint.DetailSource.Assembly;
            var groupIds = AssemblyGraph.Groups(source, detailEdit);
            if (groupIds.Length > 0)
            {
                ImGui.Text("Assembly group");
                int group = selectedGroup.HasValue ? Array.IndexOf(groupIds, selectedGroup.Value) : 0;
                if (group < 0)
                    group = 0;
                var groupNames = groupIds.Select(id => source.Nodes.First(n => n.Id == id).Name + $" [#{id}]").ToArray();
                ImGui.SetNextItemWidth(-1);
                ImGui.Combo("##Detail group"u8, ref group, groupNames, groupNames.Length);
                selectedGroup = groupIds[group];
                uint id = selectedGroup.Value;
                var setting = (detailEdit.Groups ?? []).FirstOrDefault(g => g.Node == id) ?? new(id, V3.Zero);
                bool anchored = id == (sheet?.Scene?.Details.FirstOrDefault(d => d.Definition.Id == detailEdit.Id)?.Anchor ?? detailEdit.Scope);
                bool mounted = source.Mounts?.ContainsKey(id) == true;
                ImGui.BeginDisabled(anchored || mounted);
                int groupAxis = setting.Axis;
                string[] groupAxes = ["Use separation axis", "Root X axis", "Root Y axis", "Root Z axis"];
                ImGui.Text("Group movement axis");
                ImGui.SetNextItemWidth(-1);
                if (ImGui.Combo("##Group movement axis"u8, ref groupAxis, groupAxes, groupAxes.Length))
                    QueueDetail(WithGroup(detailEdit, setting with
                    {
                        Axis = groupAxis,
                        Offset = V3.Zero
                    }) with
                    {
                        Camera = null
                    });
                ImGui.EndDisabled();
                if (mounted)
                    PrintUiText.Wrapped("Movement follows the attachment. Shift moves one part. Alt slides surface mounts along their host.");
                if (anchored)
                    PrintUiText.Wrapped(id == detailEdit.Scope ? "Assembly root stays fixed." : "Central body stays fixed as the base of this assembly.");
                bool hidden = setting.Hidden;
                if (ImGui.Checkbox("Hide this group", ref hidden))
                    QueueDetail(WithGroup(detailEdit, setting with
                    {
                        Hidden = hidden
                    }) with
                    {
                        Camera = null
                    });
                bool canExpand = source.Nodes.Any(n => n.Parent == id && n.Subpart) && !(detailEdit.Expanded ?? []).Contains(id);
                ImGui.BeginDisabled(!canExpand);
                if (ImGui.Button("Expand model components"u8))
                {
                    var expanded = detailEdit with
                    {
                        Expanded = [.. detailEdit.Expanded ?? [], id],
                        Camera = null
                    };
                    foreach (var child in source.Nodes.Where(n => n.Parent == id && n.Subpart))
                        expanded = WithGroup(expanded, new(child.Id, setting.Offset));
                    QueueDetail(expanded);
                }
                ImGui.EndDisabled();
                if (ImGui.Button("Reset group position"u8))
                    QueueDetail(WithGroup(detailEdit, setting with
                    {
                        Offset = V3.Zero
                    }) with
                    {
                        Camera = null
                    });
            }
            if (ImGui.Button("Restore whole parts"u8))
                QueueDetail(detailEdit with
                {
                    Groups = [],
                    Expanded = [],
                    Camera = null
                });
            if (ImGui.Button("Delete detail"u8))
                DeleteDetail();
            PrintUiText.Wrapped("Whole craft parts stay intact by default. Expand model components only to separate a part's skin, windows and fittings. Drag along the root's local X, Y or Z axis. The root stays fixed; change view for an end-on axis. Undo/Redo includes detail edits.");
        }
        finally { ImGui.EndDisabled(); }
    }


    static ExplodedDetail WithGroup(ExplodedDetail d, ExplodedGroup group) => d with { Groups = [.. (d.Groups ?? []).Where(g => g.Node != group.Node), group] };


    static bool DrawDetailBorderAction(ExplodedDetail detail)
    {
        if (detail.Magnification is not { } lens ||
            !ImGui.MenuItem(lens.HideBorder ? "Re-apply border"u8 : "Remove border"u8))
            return false;
        QueueDetail(detail with { Magnification = lens with { HideBorder = !lens.HideBorder } });
        ImGui.CloseCurrentPopup();
        return true;
    }

    static void DrawDetailFontSize(ExplodedDetail detail, bool sourceLetter)
    {
        ImGui.Text("Font size");
        ImGui.SetNextItemWidth(240);
        ImGui.SliderInt("##Detail font size"u8, ref detailFontSize, 20, ViewCaption.MaxSize, "%d px"u8, ImGuiSliderFlags.AlwaysClamp);
        int? size;
        if (ImGui.Button("Apply size"u8)) size = Math.Clamp(detailFontSize, 20, ViewCaption.MaxSize);
        else if ((sourceLetter ? detail.SourceLetterSize : detail.CaptionFontSize) != null && ImGui.Button("Use layout size"u8)) size = null;
        else return;
        QueueDetail(sourceLetter ? detail with { SourceLetterSize = size } : detail with { CaptionFontSize = size });
        ImGui.CloseCurrentPopup();
    }

    static bool DrawDetailCanvas(Vec point, Vec mouse, float factor, float2 origin, bool hovered, bool editable)
    {
        float2 Screen(Vec p) => origin + new float2(p.X * factor, p.Y * factor);
        void Outline(Box b, uint color) => ImGui.GetWindowDrawList().AddRect(Screen(new(b.X, b.Y)), Screen(new(b.Right, b.Bottom)), color, 0, ImDrawFlags.None, 2);
        if (detailScopeOpen)
            return true;
        if (!editable)
            return false;
        if ((pendingDetail != null || dragDetail != null) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            CancelDetailGesture();
            return true;
        }
        if (pendingDetail is { } pending)
        {
            var b = ExplodedPainting.ClampFrame(FixedViewLayouts.EmptyFrame(Options, point) ?? pending.Bounds with
            {
                X = point.X,
                Y = point.Y
            }, Options);
            Box? clear = ClearPanelPlacement(b, PanelNeighbors(pending.Id), FrameLayout.Area(Options), false, 200, 180, snapPanels ? FrameLayout.Gap : 0, boundary: PageLayout.TitleBounds(Options));
            for (int i = 0; clear == null && i < 8; i++)
            {
                b = ExplodedPainting.ClampFrame(b with
                {
                    Width = Math.Max(200, b.Width * .85f),
                    Height = Math.Max(180, b.Height * .85f)
                }, Options);
                clear = ClearPanelPlacement(b, PanelNeighbors(pending.Id), FrameLayout.Area(Options), false, 200, 180, snapPanels ? FrameLayout.Gap : 0, boundary: PageLayout.TitleBounds(Options));
            }
            Outline(clear ?? b, clear != null ? 0xFF8EDD8E : 0xFF6666EE);
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && clear is { } placed)
            {
                pendingDetail = null;
                QueueDetail(pending with
                {
                    Bounds = placed
                });
            }
            return true;
        }
        var hit = document!.Details.LastOrDefault(d => canvasTarget?.Kind == DrawingObjectKind.View && canvasTarget?.Id == d.ViewId);
        if (dragDetail is { } dragging)
        {
            ImGui.SetMouseCursor(resizeDetail ? ImGuiMouseCursor.ResizeNWSE : ImGuiMouseCursor.ResizeAll);
            if (resizeDetail && dragGroup == null && Options.FreeLayout)
            {
                var rendered = sheet!.Scene!.Details.Single(d => d.Definition.Id == dragging.Id);
                var extent = rendered.Frame.ContentExtent ?? new Vec(rendered.Frame.Width - 32, rendered.Frame.Height - 32);
                float amount = Math.Clamp(1 + Vec.Dot(point - detailPress, extent) / Math.Max(1, extent.LengthSquared()), .05f, 20);
                ExplodedDetail? changed = null;
                try
                {
                    changed = DetailFrames.Resize(rendered, amount, Options, fixedTopLeft: true);
                }
                catch (InvalidOperationException) { }
                if (changed != null)
                {
                    Outline(changed.Bounds, 0xFF44DDFF);
                    PanelGrip(changed.Bounds, factor, origin);
                }
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    CancelDetailGesture();
                    if (changed != null && Vec.Distance(point, detailPress) * factor >= 4)
                        QueueDetail(changed);
                    else if (changed == null)
                        ReportFailure("Exploded view exceeds the render resource budget. Previous view retained.");
                }
                return true;
            }
            if (dragGroup is { } group)
            {
                var item = sheet!.Scene!.Details.First(d => d.Definition.Id == dragging.Id);
                var dragFrame = item.Sizing?.Spread is > 0 ? item.Frame with
                {
                    Scale = item.Sizing.Spread.Value
                } : item.Frame;
                var keys = ImGui.GetIO();
                var window = KSA.Program.GetWindow();
                bool Down(GlfwKey key) => window.GetKey(key) == GlfwKeyAction.Press;
                bool single = keys.KeyShift || Down(GlfwKey.LeftShift) || Down(GlfwKey.RightShift);
                bool slide = keys.KeyAlt || Down(GlfwKey.LeftAlt) || Down(GlfwKey.RightAlt);
                bool held = ImGui.IsMouseDown(ImGuiMouseButton.Left);
                (bool Single, bool Slide) mode = !held && groupDragMode is { } last ? last : (single, slide);
                if (!groupDragModes.TryGetValue(mode, out var axes))
                {
                    axes = ExplodedGeometry.DragAxes(item, basePrint!.DetailSource!.Assembly, group, mode.Single, mode.Slide);
                    groupDragModes[mode] = axes;
                }
                if (groupDragMode != mode)
                {
                    groupDragMode = mode;
                    status = axes.TryGetValue(group, out var axis) && Project(axis).LengthSquared() >= .01f
                        ? mode.Slide ? mode.Single ? "Sliding one part" : "Sliding linked parts"
                            : mode.Single ? "Moving one part" : "Moving along attachment axes"
                        : mode.Slide ? "This part has no usable slide direction in this view."
                            : "This movement axis points into the page. Switch views or hold Alt to try sliding.";
                }
                float distance = ExplodedGeometry.DragDistance(axes, group, dragFrame, point - detailPress);
                Vec Project(V3 v) => new(V3.Dot(v, dragFrame.Right), -V3.Dot(v, dragFrame.Up));
                foreach (var visual in sheet.Scene.Visible.Where(v => v.Key.View == dragging.ViewId))
                {
                    if (!groupDragParts.TryGetValue(visual.Key.Part, out var id) ||
                        !axes.TryGetValue(id, out var direction)) continue;
                    var screenDelta = Project(direction) * (distance * dragFrame.Scale);
                    Outline(visual.Value.Bounds with
                    {
                        X = visual.Value.Bounds.X + screenDelta.X,
                        Y = visual.Value.Bounds.Y + screenDelta.Y
                    }, 0xFF8EDD8E);
                }
                if (!held)
                {
                    if (Math.Abs(distance) * dragFrame.Scale * factor < 2)
                    {
                        CancelDetailGesture();
                        return true;
                    }
                    var settings = (dragging.Groups ?? []).ToDictionary(g => g.Node);
                    foreach (var (id, direction) in axes)
                    {
                        var setting = settings.GetValueOrDefault(id) ?? new(id, V3.Zero);
                        settings[id] = setting with { Offset = setting.Offset + direction * distance };
                    }
                    CancelDetailGesture();
                    QueueDetail(dragging with { Groups = settings.Values.ToArray(), Camera = item.Frame });
                }
            }
            else
            {
                var b = resizeDetail ? dragging.Bounds with
                {
                    Width = point.X - dragging.Bounds.X,
                    Height = point.Y - dragging.Bounds.Y
                } : dragging.Bounds with
                {
                    X = point.X - detailOffset.X,
                    Y = point.Y - detailOffset.Y
                };
                b = SnapPanel(b, dragging.Id, resizeDetail, factor);
                b = resizeDetail ? FrameLayout.Resize(b, Options, 200, 180) : ExplodedPainting.ClampFrame(b, Options);
                b = ClearPanelPlacement(b, PanelNeighbors(dragging.Id), FrameLayout.Area(Options), resizeDetail, 200, 180, snapPanels ? FrameLayout.Gap : 0, boundary: PageLayout.TitleBounds(Options)) ?? dragging.Bounds;
                if (!resizeDetail)
                {
                    var mark = sheet!.Scene!.Details.Single(d => d.Definition.Id == dragging.Id);
                    var anchor = ViewAlignment.Anchor(mark.CaptionBounds, mark.CaptionFont) - new Vec(dragging.Bounds.X, dragging.Bounds.Y);
                    var area = FrameLayout.Area(Options);
                    b = SnapCaptionBox(b, anchor, dragging.ViewId, factor, false, false,
                        proposed => proposed.X >= area.X && proposed.Y >= area.Y && proposed.Right <= area.Right && proposed.Bottom <= area.Bottom && PanelClear(proposed, dragging.Id));
                    DrawAlignmentGuides(factor, origin);
                }
                if (!resizeDetail)
                    b = CanvasMotion.KeepOnPage(b, Options);
                Outline(b, 0xFF8EDD8E);
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    var sizing = resizeDetail ? sheet!.Scene!.Details.Single(d => d.Definition.Id == dragging.Id).Sizing : dragging.Sizing;
                    CancelDetailGesture();
                    if (Vec.Distance(point, detailPress) * factor < 4)
                        return true;
                    QueueDetail(dragging with
                    {
                        Bounds = b,
                        Camera = resizeDetail ? null : dragging.Camera,
                        Sizing = sizing
                    });
                }
            }
            return true;
        }
        if (selectedDetail >= 0 && document.Details.FirstOrDefault(d => d.Id == selectedDetail) is { } selected)
        {
            Outline(selected.Bounds, 0xFF88D8FF);
            PanelGrip(selected.Bounds, factor, origin);
        }
        if (hit != null && hovered && !ControlsLocked && ImGui.IsMouseClicked(ImGuiMouseButton.Right)
            && sheet!.Scene!.Details.First(d => d.Definition.Id == hit.Id) is { } clicked
            && (clicked.CaptionBounds.Contains(point) || hit.Magnification != null && document.Scene.Pick(point)?.View != hit.ViewId))
        {
            detailCaptionMenuId = hit.Id;
            detailFontSize = clicked.CaptionFont;
            ImGui.OpenPopup("Exploded detail actions"u8);
        }
        if (ImGui.BeginPopup("Exploded detail actions"u8))
        {
            try
            {
                partMenuOpen = true;
                if (!editable || document.Details.FirstOrDefault(d => d.Id == detailCaptionMenuId) is not { } target)
                    ImGui.CloseCurrentPopup();
                else if (target.Magnification == null && ImGui.MenuItem("Edit exploded view..."u8))
                {
                    BeginDetail(target.Scope, target.Id);
                    ImGui.CloseCurrentPopup();
                }
                else if (ImGui.MenuItem("Adjust Scale"u8))
                {
                    BeginViewSize(target.ViewId);
                    ImGui.CloseCurrentPopup();
                }
                else if (!DrawDetailBorderAction(target)) DrawDetailFontSize(target, sourceLetter: false);
            }
            finally { ImGui.EndPopup(); }
            return true;
        }
        if (hit == null || !hovered || ControlsLocked)
            return false;
        var scene = sheet!.Scene!;
        var renderedDetail = scene.Details.First(d => d.Definition.Id == hit.Id);
        bool corner = Vec.Distance(point, new(hit.Bounds.Right, hit.Bounds.Bottom)) * factor < 18;
        bool header = renderedDetail.CaptionBounds.Contains(point);
        if (corner || header)
        {
            ImGui.SetMouseCursor(corner ? ImGuiMouseCursor.ResizeNWSE : ImGuiMouseCursor.ResizeAll);
            if (!ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return false;
            SelectDetail(hit.Id);
            dragDetail = hit;
            resizeDetail = corner;
            detailPress = point;
            detailOffset = point - new Vec(hit.Bounds.X, hit.Bounds.Y);
            return true;
        }

        // Placement tools and the part context menu still get their normal input.
        if (hit.Magnification != null || pickingPartTool || scene.PickSurface(hit.ViewId, point) is not { } picked ||
            scene.Parts.FirstOrDefault(p => p.Id == picked.Part)?.NodeId is not { } groupId)
            return false;
        bool anchored = groupId == (renderedDetail.Anchor ?? hit.Scope);
        ImGui.SetMouseCursor(anchored ? ImGuiMouseCursor.NotAllowed : ImGuiMouseCursor.ResizeAll);
        if (!ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return false;

        SelectDetail(hit.Id);
        selectedGroup = groupId;
        if (anchored)
        {
            AddActivity("detail.root.fixed", "The assembly base stays fixed. Drag the caption to move the whole view.", notify: true);
            return true;
        }
        groupDragModes.Clear();
        groupDragMode = null;
        groupDragParts = scene.Parts.Where(p => p.DetailOnly && p.NodeId.HasValue)
            .ToDictionary(p => p.Id, p => p.NodeId!.Value);
        dragDetail = hit;
        dragGroup = groupId;
        resizeDetail = false;
        detailPress = point;
        return true;
    }
}
