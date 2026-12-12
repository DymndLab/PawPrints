using Blueprint.Rendering;
using Blueprint.Storage;
using System.Numerics;

static class GenerationRecoveryChecks
{
    static void DetailBoundaryChecks(Action<bool, string> check)
    {
        const int width = 340, height = 212;
        // Partly off the sheet, crossing both minor and emphasized grid lines.
        var boundary = new SourceCircleMark(new(18.5f, 89.5f), 71);
        for (int theme = 0; theme < 4; theme++)
        {
            var options = new PrintOptions(Theme: theme, Grid: theme != 2, Archive: theme != 0);
            var colors = SheetLayout.Colors(theme);
            var paper = new Canvas(width, height, colors.Paper, colors.Ink, options);
            var overInk = new Canvas(Enumerable.Repeat((byte)137, width * height * 3).ToArray(), width, height, colors.Ink);
            boundary.PaintBoundary(overInk, new(width, height, colors.Paper, colors.Ink, options));
            bool correct = true;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float offset = Math.Abs(Vector2.Distance(boundary.Center, new(x + .5f, y + .5f)) - boundary.Radius);
                    int q = 3 * (width * y + x);
                    var pixel = overInk.Pixels.AsSpan(q, 3);
                    if (offset > 5) correct &= pixel[0] == 137 && pixel[1] == 137 && pixel[2] == 137;
                    if (offset > 1.5f && offset < 5) correct &= pixel.SequenceEqual(paper.Pixels.AsSpan(q, 3));
                    if (offset < .35f) correct &= pixel[0] == (byte)colors.Ink.X && pixel[1] == (byte)colors.Ink.Y && pixel[2] == (byte)colors.Ink.Z;
                }
            check(correct, $"Detail boundary on theme {theme} restores the exact underlying paper in a narrow ring and preserves adjacent craft ink");
        }
    }

    public static void Run(Action<bool, string> check)
    {
        DetailBoundaryChecks(check);
        foreach (int reference in new[] { AnnotationText.Font, ViewCaption.DefaultSize, CompanyTitleBlock.TitleFont })
        {
            bool exact = Enumerable.Range(reference * 75 / 100, reference * 160 / 100 - reference * 75 / 100 + 1)
                .All(px => reference * PrintOptions.PercentForHeight(reference, px) / 100 == px);
            check(exact, $"Every selectable font height for the {reference}px default survives percentage-based drawing storage");
        }
        var lettering = new Canvas(new byte[3], 1, 1, Vector3.Zero);
        InitialsFont.Draw(lettering, "AB", new(0, 0, 120, 42), InitialsFont.Face, pixelHeight: 35);
        InitialsFont.Draw(lettering, "J", new(0, 0, 190, 42), InitialsFont.ApproverFace, pixelHeight: 35);
        check(lettering.Runs.Count == 2 && lettering.Runs.All(r => r.Height == 35),
            "Initials use the chosen pixel height across handwriting styles and cell widths");
        double[][] points = [[0, 0, 0], [4, 0, 0], [0, 4, 0], [0, 0, 4]];
        var mesh = new Mesh("Fixture", points, [0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3], points,
            points.Select(_ => new double[] { 1, 0, 0 }).ToArray(),
            points.Select(_ => new double[] { 0, 0 }).ToArray(), "structure", null, null);
        var geometry = new Capture([mesh]);
        var assembly = new AssemblyCapture(geometry, [new(1, null, "Original part", "fixture", false)], [1], [false]);
        var source = new PoseSource(assembly, [], 1, [new(0, "Original part", "fixture", [0], NodeId: 1)], new Dictionary<string, Texture>());
        var options = new PrintOptions(Boxes: new(1, 4), DrawingSize: 100, TitleBlock: new(Title: "Retained title"));
        var original = PrintGeneration.Render(source, geometry, "Craft", options, [], null, false, default);
        var dimension = new HeightDimension(original.Scene!.Views.Single().Id);
        var dimensioned = AnnotationPainting.Compose(original with
        {
            Scene = original.Scene.WithDimensions([dimension])
        }, [], default);
        var dimensionHistory = new AnnotationDocument(dimensioned.Scene!, []);
        var cleared = AnnotationPainting.Compose(dimensioned with
        {
            Scene = dimensioned.Scene!.WithDimensions([])
        }, [], default);
        dimensionHistory.Rebind(cleared.Scene!, [], []);
        check(cleared.Scene!.Dimensions.Length == 0 && !cleared.Rgb.SequenceEqual(dimensioned.Rgb)
            && cleared.Scene.Views.SequenceEqual(dimensioned.Scene!.Views),
            "Deleting a height removes its rendered ink while retaining its craft view");
        dimensionHistory.Undo();
        check(dimensionHistory.Scene.Dimensions.Single() == dimension, "Undo restores the deleted height dimension");
        dimensionHistory.Redo();
        check(dimensionHistory.Scene.Dimensions.Length == 0, "Redo removes the height again");
        var note = new PartLabel(1, original.Scene!.Views.Single().Id, 0, "Removed panel", 150, 500, ManualPlacement: true);
        original = AnnotationPainting.Compose(original, [note], default);
        var before = original.Rgb.ToArray();
        var changed = source with
        {
            Assembly = assembly with { Nodes = [new(2, null, "Replacement part", "fixture", false)], MeshNodes = [2] },
            Parts = [new(0, "Replacement part", "fixture", [0], NodeId: 2)]
        };
        try
        {
            PrintGeneration.Render(changed, geometry, "Craft", original.Options, [], original, false, default);
            check(false, "Ordinary generation must reject the removed part's label");
        }
        catch (InvalidOperationException e)
        {
            check(e.Message.Contains("Cannot keep label") && e.Message.Contains(note.Text),
                "Changed craft retains the missing-label safeguard during ordinary generation");
        }
        check(original.Labels.Single() == note && original.Rgb.SequenceEqual(before),
            "Failed generation retains the accepted label and exact original pixels");
        // A bad scale is intentionally retained in the request. Starting fresh must
        // use template fitting instead of reusing the stuck drawing placement.
        var stuck = original.Options with { Drawing = original.Options.Drawing! with { Ratio = .001f } };
        var fresh = PrintGeneration.Render(changed, geometry, "Craft", stuck, [], original, true, default);
        check(fresh.Labels.Length == 0 && fresh.Details.Length == 0 && fresh.Scene!.Poses.Length == 0
            && fresh.Scene.Parts.Single().NodeId == 2 && fresh.RegeneratedBase == null,
            "Explicit new drawing uses the current craft and clears old composition rather than rebinding it");
        check(fresh.Options.Drawing!.Ratio > stuck.Drawing!.Ratio && fresh.Options.TitleBlock == options.TitleBlock
            && fresh.Options.Page == options.Page && fresh.Scene!.Views.Length == 1,
            "New drawing fits the selected template while retaining paper and title settings");
        check(original.Labels.Single() == note && original.Rgb.SequenceEqual(before),
            "Successful candidate generation does not replace or mutate the accepted print before publication");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            PrintGeneration.Render(changed, geometry, "Craft", stuck, [], original, true, canceled.Token);
            check(false, "Canceled fresh drawing must not publish a candidate");
        }
        catch (OperationCanceledException)
        {
            check(original.Labels.Single() == note && original.Rgb.SequenceEqual(before),
                "Canceled new drawing preserves the accepted print");
        }
        var document = new AnnotationDocument(original.Scene!, original.Labels);
        check(document.Delete(note.Id, out _), "Retained document permits deletion of the obsolete part note");
        var repaired = PrintGeneration.Render(changed, geometry, "Craft", original.Options, [], original with
        {
            Scene = document.Scene, Labels = document.Labels, Details = document.Details
        }, false, default);
        check(repaired.Labels.Length == 0 && repaired.Scene!.Parts.Single().NodeId == 2,
            "Deleting the obsolete note from the retained document allows ordinary generation with the changed craft");
        // A larger craft on a smaller sheet: Repage uses the old scene's bounds,
        // so the newly captured geometry must be fitted before validating Plan.
        var largeOptions = new PrintOptions(Orientation: 2, Aspect: 2, Boxes: new(1, 1), DrawingSize: 100);
        var large = PrintGeneration.Render(source, geometry, "Craft", largeOptions, [], null, false, default);
        var enlargedGeometry = new Capture([mesh with { Vertices = points.Select(p => p.Select(v => v * 4).ToArray()).ToArray() }]);
        var enlargedSource = source with { Assembly = assembly with { Geometry = enlargedGeometry } };
        var smallOptions = large.Options with { Orientation = 0, Aspect = 0 };
        var repaged = smallOptions with { Drawing = DrawingPlacements.Repage(large.Scene!, smallOptions) };
        bool tooLarge = false;
        try { SheetLayout.Plan(enlargedGeometry, repaged); }
        catch (InvalidOperationException e) { tooLarge = e.Message.Contains("too big for the canvas"); }
        check(tooLarge, "Smaller-page fixture reproduces the premature canvas-size failure");
        var smaller = PrintGeneration.Render(enlargedSource, enlargedGeometry, "Craft", smallOptions, [], large, false, default);
        DrawingPlacements.Validate(SheetLayout.Plan(enlargedGeometry, smaller.Options), smaller.Options);
        check(smaller.Options.Page == smallOptions.Page && smaller.Options.Drawing!.Ratio > large.Options.Drawing!.Ratio,
            "Production generation fits a smaller page before validating its view plan");
        RefreshChecks(check, mesh);
    }

    static void RefreshChecks(Action<bool, string> check, Mesh mesh)
    {
        var binding = new SourceBinding(Guid.NewGuid(), 1);
        var cut = JointKey.Between(new(10, "end"), new(20, "end"));
        var extraMesh = mesh with { Vertices = mesh.Vertices.Select(p => new[] { p[0], p[1] + 6, p[2] }).ToArray() };
        PoseSource Source(bool edited, SourceBinding revision)
        {
            AssemblyNode[] nodes = [new(10, null, "Root", "root", false), new(20, 10, "Retained", "kept", false)];
            Mesh[] meshes = [mesh, extraMesh];
            if (edited)
            {
                nodes = [nodes[1] with { Parent = null }];
                meshes = [extraMesh];
            }
            var assembly = new AssemblyCapture(new(meshes), nodes, nodes.Select(n => n.Id).ToArray(), new bool[nodes.Length])
            {
                Topology = new(revision, nodes.Select(n => new SourcePart(n.Id, n.TemplateId, null, false)),
                    edited ? [] : [new(SourceLinkKind.Structural, cut)])
            };
            return new(assembly, [], meshes.Length,
                nodes.Select((n, i) => new LabelPart(i, n.Name, n.TemplateId, [i], NodeId: n.Id)).ToArray(),
                new Dictionary<string, Texture>());
        }

        var source = Source(false, binding);
        var next = Source(true, binding with { Revision = 2 });
        var options = new PrintOptions(Orientation: 3, CustomWidth: 1024, CustomHeight: 768, FreeLayout: true,
            Drawing: new(160, [new(7, 4, .25f, .45f)]));
        var main = PrintGeneration.Render(source, source.Assembly.Geometry, "Refresh", options, [], null, false, default);
        var detail = new ExplodedDetail(0, 10, new(520, 80, 420, 480), "Old root", Seed: 10) { Selection = new(10, [], []) };
        var deleted = new PartLabel(1, 7, 0, "Deleted", 95, 80, ManualPlacement: true, FlagNote: true);
        var kept = new PartLabel(2, 7, 1, "Survives", 140, 135, ManualPlacement: true);
        var original = ExplodedPainting.Compose(main, main, [detail], [deleted, kept], default);
        ProjectChecks(check, source, main, detail, cut, deleted);

        var refreshed = PrintGeneration.Render(next, next.Assembly.Geometry, original.Title, original.Options, [], original, false, default, refreshCraft: true);
        var refreshedLabel = refreshed.Labels.Single();
        check(refreshedLabel.Id == kept.Id && refreshedLabel.PartId == 0 && refreshedLabel.X == kept.X && refreshedLabel.Y == kept.Y &&
            refreshed.Refresh is { Labels: 1, Poses: 0, Specs: 0 },
            "Same-source refresh prunes deleted notes and remaps surviving labels without moving them");
        var stale = refreshed.Scene!.Details.Single();
        check(stale.Definition.SourceIssue == DetailSourceIssue.MissingRoot && stale.Definition.Bounds == original.Details[0].Bounds &&
            ReferenceEquals(stale.Pixels.Ink, original.Scene!.Details[0].Pixels.Ink) && stale.Pixels.MeshOwners.Length == 0 &&
            refreshed.Scene.PickSurface(stale.Definition.ViewId, stale.Definition.Bounds.Center) == null,
            "Missing root retains its view frame and prior ink without exposing old picking data");
        var reload = Source(true, new(Guid.NewGuid(), 2));
        try
        {
            PrintGeneration.Render(reload, reload.Assembly.Geometry, original.Title, options, [], original, false, default, refreshCraft: true);
            check(false, "Refresh must reject the same numeric part IDs in a different craft session");
        }
        catch (InvalidOperationException ex)
        {
            check(ex.Message.Contains("craft identity") && original.Labels.Length == 2 && original.Details[0].SourceIssue == DetailSourceIssue.None,
                "Unverified refresh leaves the accepted source, labels and views intact");
        }
        try
        {
            PrintFiles.Save(refreshed, "unused");
            check(false, "A stale exploded view must block PNG output");
        }
        catch (InvalidOperationException ex)
        {
            check(ex.Message.Contains("exploded views"), "Stale exploded geometry cannot export as current");
        }
        var revised = PreviewUpdates.Render(refreshed, refreshed.PoseMain!, refreshed.Options with { Theme = 2 }, default);
        check(revised.Details.Single().SourceIssue == DetailSourceIssue.MissingRoot && revised.Labels.Single().Id == kept.Id,
            "An unrelated drawing edit retains the unresolved view and surviving annotation");
        var replaced = ExplodedPainting.Compose(refreshed.PoseMain!, refreshed,
            [stale.Definition with { Scope = 20, Seed = 20, Selection = new(20, [], []), Sizing = null, SourceIssue = DetailSourceIssue.None }],
            refreshed.Labels, default);
        check(replaced.Details.Single().Scope == 20 && replaced.Details.Single().SourceIssue == DetailSourceIssue.None &&
            !ReferenceEquals(replaced.Scene!.Details.Single().Pixels.Ink, stale.Pixels.Ink),
            "Explicit root replacement regenerates the view from current geometry");
        var refresh = new CraftRefresh(source.Assembly.Topology!, next.Assembly.Topology!);
        check(refresh.Detail(detail with { Scope = 20, Selection = new(20, [cut], []) }).SourceIssue == DetailSourceIssue.ChangedScope,
            "An invalid assembly cut requires explicit review");
    }

    static void ProjectChecks(Action<bool, string> check, PoseSource source, Sheet main, ExplodedDetail detail, JointKey cut, PartLabel note)
    {
        var primary = new DrawingView(7, 1, .25f, .45f);
        var side = DrawingPlacements.Roll(new(8, 0, .48f, .45f), primary, 0, 3);
        var options = main.Options with
        {
            Drawing = new(160, [primary, side]),
            TitleBlock = new(Company: "Fixture", Creator: "Author", Title: "Saved drawing", Revision: "3")
        };
        var baseSheet = PosePainting.RenderMain(source, main.Title, options, [], [], default, composeAnnotations: false);
        var parent = baseSheet.Scene!.Views.Single(v => v.Id == primary.Id);
        var feature = baseSheet.Scene.Visible.First(pair => pair.Key.View == primary.Id).Value.Bounds.Center;
        var lens = new CircularDetail(primary.Id, CircularDetail.Unproject(parent, feature), 28 / parent.Frame!.Scale);
        var magnified = detail with { Id = 1, Magnification = lens, Caption = "", Sizing = new(80), Guides = false };
        var inset = ExplodedPainting.Compose(baseSheet, baseSheet, [magnified], [], default);
        var tile = inset.Scene!.Details.Single();
        lens = tile.Definition.Magnification!;
        var targetPart = baseSheet.Scene.Visible.First(pair => pair.Key.View == primary.Id).Key.Part;
        uint nozzleNode = source.Parts.Single(p => p.Id == targetPart).NodeId!.Value;
        var nozzle = new PoseControl(nozzleNode, "gimbal/test", "Nozzle", false, 0, [])
        {
            Gimbal = new(30, 30, true, new(0, 0), Matrix4x4.Identity, Matrix4x4.Identity)
        };
        var nozzleMeshes = source.Assembly.Geometry.Meshes.Select((m, i) =>
            source.Assembly.MeshNodes[i] == nozzleNode ? m with { GimbalNode = nozzleNode } : m).ToArray();
        var rig = source with { Controls = [nozzle], Assembly = source.Assembly with { Geometry = new(nozzleMeshes) } };
        var detailPose = PartPoses.Set([], nozzle, tile.Definition.ViewId, 0, new(20, -15));
        var tilted = PosePainting.Rebuild(inset with { PoseSource = rig }, detailPose, default);
        var neutral = PosePainting.Rebuild(tilted, [], default);
        check(!tilted.Scene!.Details.Single().Pixels.Ink.SequenceEqual(tile.Pixels.Ink) &&
            tilted.PoseMain!.Rgb.SequenceEqual(neutral.PoseMain!.Rgb) && neutral.Rgb.SequenceEqual(inset.Rgb),
            "A detail-only gimbal change redraws nozzle ink, leaves the parent print intact and resets pixel for pixel");
        check(tile.CaptionFont == options.ViewCaptionFont && baseSheet.Scene.Captions.All(c => c.FontSize == tile.CaptionFont),
            "Detail and orthographic caption defaults share the layout font height");
        var normalFrame = new ProjectionFrame(128, 128, 10, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        double[][] frontPoints = [[3,-1,-1], [3,1,-1], [3,0,1], [-2,-1,-1], [-2,1,-1], [-2,0,1]];
        var panels = new Mesh("Panels", frontPoints, [0,1,2,3,4,5], frontPoints, frontPoints, [], "structure", null, null);
        var anchored = new CircularDetail(7, Vector3.Zero, .5f).Anchor(normalFrame, panels, default);
        check(anchored.Center == 3 * Vector3.UnitZ && anchored.SourceNormal == Vector3.UnitZ &&
            anchored.MoveSource(normalFrame, new(5, -2)).Center == new Vector3(.5f, .2f, 3),
            "Detail anchoring resolves the frontmost visible triangle and dragging uses the two parent axes");
        var borderless = ExplodedPainting.Compose(baseSheet, inset,
            [tile.Definition with { Magnification = lens with { HideBorder = true } }], [], default);
        var bare = borderless.Scene!.Details.Single();
        int sidePixels = tile.Frame.Width;
        float rimRadius = lens.Radius * tile.Frame.Scale;
        var differences = Enumerable.Range(0, tile.Pixels.Ink.Length).Where(i => tile.Pixels.Ink[i] != bare.Pixels.Ink[i]).ToArray();
        check(differences.Length > 0 && differences.All(i =>
            Math.Abs(new Vector2(i % sidePixels + .5f - sidePixels / 2f, i / sidePixels + .5f - sidePixels / 2f).Length() - rimRadius) < 1 &&
            tile.Pixels.Ink[i] > bare.Pixels.Ink[i]) && tile.Pixels.MeshOwners.SequenceEqual(bare.Pixels.MeshOwners),
            "Removing the inset border affects only the outer stroke and preserves the circular crop and every part owner");
        var circleCenter = borderless.Scene.Views.Single(v => v.Id == bare.Definition.ViewId).Bounds.Center;
        check(CanvasObjects.PickDetailBackground(borderless.Scene, circleCenter)?.Id == bare.Definition.ViewId &&
            CanvasObjects.PickDetailBackground(borderless.Scene, circleCenter + new Vector2(rimRadius, rimRadius)) == null,
            "The borderless inset accepts its context menu on paper inside its circular crop");
        var bareDocument = new AnnotationDocument(borderless.Scene, []);
        bareDocument.Rebind(borderless.Scene, [], borderless.Details, false);
        var bareProject = DrawingProjectCodec.Read(DrawingProjectCodec.Write(DrawingProject.Capture(borderless, bareDocument, null)));
        check(bareProject.Render(source, null, null, default).Rgb.SequenceEqual(borderless.Rgb) &&
            ExplodedPainting.Compose(baseSheet, borderless, [tile.Definition], [], default).Rgb.SequenceEqual(inset.Rgb),
            "A hidden inset border survives project reopening and reapplying it restores the original print pixel for pixel");
        var sourceMark = lens.SourceMark(parent, options.ViewCaptionFont);
        foreach (int percent in new[] { 75, 100, 160 })
        {
            var scaled = options with { CaptionPercent = percent };
            var mark = lens.SourceMark(parent, scaled.ViewCaptionFont);
            var canvas = new Canvas(new byte[3], 1, 1, Vector3.One);
            lens.Mark(canvas, parent, 1, new(1, 1, Vector3.Zero, Vector3.One, scaled), scaled.ViewCaptionFont);
            check(canvas.Runs.Single() is { Text: "A", Face: null, Bold: false } run && run.Height == ViewCaption.DefaultSize * percent / 100 &&
                mark.Letter.Width == NativeText.MonoWidth(run.Height) && mark.Letter.Y + run.Height == (int)mark.Rim.Y - 22,
                $"Source letter and its drag target use the view caption font at {percent}%");
        }
        foreach (var face in FrontFaces.All)
            check(FrontFaces.Pick(face.Center, 1) == face && FrontFaces.Pick(face.Center * .7f, 1) == face,
                $"The projected center and its neighborhood select the {DrawingPlacements.Names[face.Camera]} face");
        check(FrontFaces.Pick(new(1.3f, 1.5f), 1) == null && FrontFaces.Pick(Vector2.Zero, 6)?.Camera == 6,
            "Front picking ignores empty corners and preserves the current face at the six-way tie");
        var outward = Vector2.Normalize(new Vector2(1, -1)) * 14;
        check(sourceMark.Letter.Contains(sourceMark.Letter.Center) && !sourceMark.Letter.Contains(sourceMark.Center) &&
            Math.Abs(sourceMark.DragRadius(sourceMark.Rim, sourceMark.Rim) - sourceMark.Radius) < .001f && sourceMark.DragRadius(sourceMark.Rim, sourceMark.Center) <= 4.001f,
            "A stationary rim press keeps the radius and dragging to the center respects the minimum");
        foreach (var delta in new[] { outward, -outward })
        {
            var edited = lens.ResizeSource(tile, sourceMark.DragRadius(sourceMark.Rim, sourceMark.Rim + delta) / parent.Frame!.Scale, options);
            var changedInset = ExplodedPainting.Compose(baseSheet, inset, [edited], [], default);
            var changed = changedInset.Scene!.Details.Single();
            var beforeCenter = inset.Scene.Views.Single(v => v.Id == tile.Definition.ViewId).Bounds.Center;
            var afterCenter = changedInset.Scene.Views.Single(v => v.Id == tile.Definition.ViewId).Bounds.Center;
            check(Math.Abs(changed.Definition.Magnification!.SourceMark(parent, options.ViewCaptionFont).Radius - (sourceMark.Radius + Math.Sign(delta.X) * 14)) < .001f &&
                changed.Frame.Scale == tile.Frame.Scale && changed.Frame.Center == tile.Frame.Center && Vector2.Distance(beforeCenter, afterCenter) <= 1 &&
                Math.Sign(changed.Pixels.Width - tile.Pixels.Width) == Math.Sign(delta.X),
                "Dragging the source rim changes coverage while the inset holds its location, feature and printed scale");
        }
        check(tile.Frame.Scale == 2 * parent.Frame.Scale && tile.Pixels.MeshOwners.Any(m => m >= 0) &&
            tile.Pixels.Ink[0] == 0 && tile.Definition.Heading == "DETAIL A" && tile.ScaleLabelBounds != null,
            "Circular detail renders owned geometry at twice the source scale inside a round mask with a printed scale");
        var newFront = PreviewUpdates.Render(inset, baseSheet, options with { FrontDirection = 2 }, default);
        var changedTile = newFront.Scene!.Details.Single();
        check(changedTile.Definition.Magnification == (lens with { Parent = side.Id }) &&
            changedTile.Definition.Bounds == tile.Definition.Bounds && changedTile.Frame.Toward == tile.Frame.Toward &&
            changedTile.Pixels.Ink.SequenceEqual(tile.Pixels.Ink),
            "Redefining front follows the matching physical projection and keeps the magnified feature, scale and inset position");
        var regeneratedFront = PrintGeneration.Render(source, source.Assembly.Geometry, main.Title, newFront.Options, [], newFront, false, default);
        check(regeneratedFront.Scene!.Details.Single().Definition.Magnification == changedTile.Definition.Magnification &&
            regeneratedFront.Rgb.SequenceEqual(newFront.Rgb),
            "Generate after changing front preserves the source letter, circle and detail pixels");
        var sourceResized = ExplodedPainting.Compose(baseSheet, inset, [tile.Definition with { SourceLetterSize = 60 }], [], default);
        var sourceTile = sourceResized.Scene!.Details.Single();
        check(sourceTile.CaptionFont == tile.CaptionFont && sourceTile.Definition.LetterFont(options) == 60 &&
            !sourceResized.Rgb.SequenceEqual(inset.Rgb), "Resizing the source letter changes its printed ink independently of the inset heading");
        inset = ExplodedPainting.Compose(baseSheet, sourceResized, [sourceTile.Definition with { CaptionFontSize = 68 }], [], default);
        var enlarged = inset.Scene!.Details.Single();
        check(enlarged.CaptionFont == 68 && enlarged.CaptionBounds.Height > tile.CaptionBounds.Height &&
            ReferenceEquals(enlarged.Pixels, tile.Pixels) && enlarged.Definition.LetterFont(options) == 60,
            "Larger inset text updates its hit box and reuses the original geometry ink");
        var insetDoc = new AnnotationDocument(inset.Scene, []);
        insetDoc.Rebind(inset.Scene, [], inset.Details, false);
        var insetProject = DrawingProjectCodec.Read(DrawingProjectCodec.Write(DrawingProject.Capture(inset, insetDoc, null)));
        var template = DrawingSchemas.ReadTemplate(DrawingSchemas.WriteTemplate(DrawingDefinitions.ToTemplate(
            DrawingDefinitions.FromAccepted(inset, insetDoc))));
        var squareOptions = options with { CustomWidth = 960, CustomHeight = 960 };
        var square = StarterDrawings.Render(source, source.Assembly.Geometry, main.Title, squareOptions, [], template, false, default);
        var squareParent = square.Scene!.Views.Single(v => v.Id == primary.Id);
        var sheetScale = Math.Min(square.PixelWidth / (float)inset.PixelWidth, square.PixelHeight / (float)inset.PixelHeight);
        var expectedCenter = new Vector2(square.PixelWidth, square.PixelHeight) * .5f +
            (parent.Bounds.Center - new Vector2(inset.PixelWidth, inset.PixelHeight) * .5f) * sheetScale;
        check(square.Details.Length == 0 && Vector2.Distance(squareParent.Bounds.Center, expectedCenter) < 2 &&
            square.Scene.Drawing!.Views.Single(v => v.Id == primary.Id).Ratio is { } ratio && ratio >= 10 && ratio % 5 == 0 &&
            square.Scene.Views.All(v => Math.Abs(v.Frame!.Scale - PrintScale.Density(squareOptions) / ratio) < .001f),
            "Custom landscape template keeps linked placement on square paper at a shared stepped scale and omits craft-specific circles");
        var restoredInset = insetProject.Render(source, null, null, default).Scene!.Details.Single();
        foreach (var (parts, flags) in new[] { (true, false), (false, true), (true, true) })
        {
            var templateOptions = options with { PartsTable = parts, FlagTable = flags };
            var starter = StarterDrawings.Render(source, source.Assembly.Geometry, main.Title, templateOptions, [],
                StarterDrawings.All[1].Template, true, default);
            var savedTemplate = DrawingDefinitions.ToTemplate(DrawingDefinitions.FromAccepted(starter,
                new AnnotationDocument(starter.Scene!, [])), templateOptions);
            var reopened = DrawingSchemas.ReadTemplate(DrawingSchemas.WriteTemplate(savedTemplate));
            var custom = StarterDrawings.Render(source, source.Assembly.Geometry, main.Title, templateOptions, [], reopened, false, default);
            float lane = PageLayout.Table(templateOptions).X;
            check(reopened.PartsTable == parts && reopened.FlagTable == flags &&
                new[] { starter, custom }.All(s => s.Scene!.Views.Length == 4 && s.Scene.Views.All(v => v.Bounds.Right <= lane)),
                $"Four-view starter and reopened template reserve the right column (parts={parts}, flagnotes={flags})");
        }
        check(restoredInset.Definition.Magnification == lens && restoredInset.Pixels.Ink.SequenceEqual(tile.Pixels.Ink) &&
            restoredInset.Definition.LetterFont(options) == 60 && restoredInset.CaptionFont == 68,
            "Circular feature binding, label sizes, independent scale and geometry survive an editable project round trip");
        var larger = DetailFrames.Resize(tile, 1.5f, options);
        var resized = ExplodedPainting.Compose(baseSheet, inset, [larger], [], default);
        check(Math.Abs(resized.Scene!.Details.Single().Frame.Scale / parent.Frame.Scale - 3) < .001f &&
            resized.Scene.Views.Single(v => v.Id == parent.Id).Frame == parent.Frame,
            "Resizing the feature inset changes only its own physical scale");
        var translated = options with { Drawing = options.Drawing! with { Views = [primary with { X = .41f }, side] } };
        var movedMain = PosePainting.RenderMain(source, main.Title, translated, [], [], default, composeAnnotations: false);
        var moved = ExplodedPainting.Compose(movedMain, inset, inset.Details, [], default);
        var movedParent = moved.Scene!.Views.Single(v => v.Id == primary.Id);
        check(moved.Scene.Details.Single().Definition.Bounds == tile.Definition.Bounds &&
            Vector2.Distance(lens.SourceMark(movedParent, 44).Center, feature + movedParent.Bounds.Center - parent.Bounds.Center) < .001f &&
            moved.Scene.Details.Single().Pixels.Ink.SequenceEqual(tile.Pixels.Ink),
            "Moving the source view carries its feature circle while the placed inset stays fixed");
        var rotated = DrawingPlacements.Plan(source.Assembly.Geometry, options with { FrontDirection = 3 }, options.Drawing!);
        check(rotated[0].Frame!.Toward == System.Numerics.Vector3.UnitZ &&
            Math.Abs(System.Numerics.Vector3.Dot(rotated[0].Frame!.Toward, rotated[1].Frame!.Toward)) < .001f &&
            rotated[0].Frame!.Scale == rotated[1].Frame!.Scale, "Choosing top as Front rotates linked physical projections together");
        string longNote = string.Join(" ", Enumerable.Repeat("retain every word in this note", 50));
        var flag = new FlagnotePlacement(note with { FlagNote = true }, true);
        flag.PickStart(feature);
        flag.PickEnd(feature);
        check(flag.SetText(longNote) && flag.Label.Text == longNote &&
            string.Join(" ", AnnotationText.Lines(flag.Label with { Key = null })) == longNote,
            "Custom flagnote retains the complete text through placement and label wrapping");
        var tableOptions = options with { FlagTable = true, LabelPercent = 150, CaptionPercent = 140, TitlePercent = 145 };
        var tableMain = PosePainting.RenderMain(source, main.Title, tableOptions, [], [], default, composeAnnotations: false);
        var tableScene = tableMain.Scene!.WithTables(new(Flagnotes: new(20, 70, 850, 650)));
        var withTable = AnnotationPainting.Compose(tableMain with { Scene = tableScene }, [flag.Label with { Text = longNote }], default);
        var longDoc = new AnnotationDocument(withTable.Scene!, withTable.Labels);
        var longProject = DrawingProjectCodec.Read(DrawingProjectCodec.Write(DrawingProject.Capture(withTable, longDoc, null)));
        var reopenedNote = longProject.Render(source, null, null, default);
        check(reopenedNote.Labels.Single().Text == longNote && reopenedNote.Labels.Single().FontSize == 45 &&
            PrintTables.Rows(reopenedNote.Scene!, reopenedNote.Labels, 1).Single().Text == longNote &&
            FinalPng.Prepare(reopenedNote, "2026-12-06", 0, default).Encoded.Count > 0,
            "Long flagnote and scaled label survive table composition, project reopen and final PNG encoding");
        var drawn = ExplodedPainting.Compose(baseSheet, baseSheet, [detail with { Selection = new(10, [cut], []) }], [note], default);
        var text = new FreeTextBox(10, "Editable test note", new(120, 850, 390, 100));
        var scene = drawn.Scene!.WithFreeText([text]);
        var doc = new AnnotationDocument(scene, drawn.Labels);
        doc.Rebind(scene, drawn.Labels, drawn.Details, false);
        var project = DrawingProject.Capture(drawn, doc, null);
        var folder = Path.Combine(Path.GetTempPath(), "PawPrints-project-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DrawingProjectStore(ProfileStorage.FromResolvedProfile(folder));
            var pixelOptions = project.Content.Options with { TitleBlock = project.Content.Options.TitleBlock! with
                { CreatorInitialsPixels = 35, ApproverInitialsPixels = 41 } };
            var pixelProject = project with { Content = project.Content with { Options = pixelOptions } };
            var pixelCopy = DrawingProjectCodec.Read(DrawingProjectCodec.Write(pixelProject));
            check(pixelCopy.Content.Options.TitleBlock is { CreatorInitialsPixels: 35, ApproverInitialsPixels: 41 },
                "Editable projects retain independent pixel heights for both signatures");
            var namedStore = new DrawingProjectStore(ProfileStorage.FromResolvedProfile(Path.Combine(folder, "named")));
            string named = namedStore.Save(project, null, "My drawing");
            string copy = namedStore.Save(project, null, "My copy.pawprint");
            check(named == "My drawing.pawprint" && copy == "My copy.pawprint" && namedStore.List().Length == 2,
                "First save and Save As create separate user-named files");
            try { namedStore.Save(project, null, "My drawing"); check(false, "Save As cannot replace another file"); }
            catch (IOException) { check(namedStore.Read(named).Title == project.Title, "A duplicate filename preserves its original drawing"); }
            string name = store.Save(project, null);
            var saved = store.Read(name);
            var opened = saved.Render(source, null, null, default);
            check(store.List().SequenceEqual([name]) && opened.Scene!.Drawing!.Views.SequenceEqual(new[] { primary, side }) &&
                opened.Details.Single().Selection!.Cuts.Single() == cut && opened.Labels.Single().Id == note.Id &&
                opened.Scene.FreeText.Single() == text && opened.Options.TitleBlock == options.TitleBlock,
                "Editable project reopens on the same detached capture with linked cameras, scoped detail, annotations and title");
            var restartedBinding = new SourceBinding(Guid.NewGuid(), 1);
            uint NewId(uint id) => 130 - id;
            var restartedAssembly = source.Assembly with
            {
                Nodes = source.Assembly.Nodes.Reverse().Select(n => n with
                {
                    Id = NewId(n.Id), Parent = n.Parent is { } parent ? NewId(parent) : null
                }).ToArray(),
                MeshNodes = source.Assembly.MeshNodes.Select(NewId).ToArray(),
                Topology = new(restartedBinding, source.Assembly.Topology!.Parts.Select(p => p with { Id = NewId(p.Id) }),
                    [new(SourceLinkKind.Structural, JointKey.Between(cut.A with { Part = NewId(cut.A.Part) }, cut.B with { Part = NewId(cut.B.Part) }))])
            };
            var restarted = source with
            {
                Assembly = restartedAssembly,
                Parts = source.Parts.Reverse().Select((p, i) => p with { Id = i, NodeId = NewId(p.NodeId!.Value) }).ToArray()
            };
            var afterRestart = saved.Render(restarted, null, null, default);
            var extra = restartedAssembly.Nodes.First() with { Id = 999, TemplateId = "unreferenced addition" };
            var expanded = restartedAssembly with { Nodes = [.. restartedAssembly.Nodes, extra] };
            var matched = ProjectCraftIdentity.Rebind(saved.Content, saved.Vehicle!, saved.Source!.Value, restarted with { Assembly = expanded }, matchEdited: true);
            check(matched.Labels.Single().Part == NewId(detail.Scope), "Explicit edited-vehicle matching keeps a uniquely identified part after structural additions");
            var reopenedDetail = afterRestart.Details.Single();
            var reopenedPart = afterRestart.Scene!.Parts.Single(p => p.Id == afterRestart.Labels.Single().PartId);
            check(reopenedDetail.Scope == NewId(detail.Scope) && reopenedPart.NodeId == NewId(detail.Scope) &&
                reopenedPart.Id != note.PartId &&
                reopenedDetail.Selection!.Cuts.Single() == JointKey.Between(cut.A with { Part = NewId(cut.A.Part) }, cut.B with { Part = NewId(cut.B.Part) }),
                "Restart binding ignores enumeration order and remaps the flagnote, detail root and both joint endpoints");
            var converted = note with
            {
                Id = note.Id + 1, FlagNote = false, FlagnoteNumber = 0, Symbol = LabelSymbol.Circle,
                FullText = true, X = note.X + 100
            };
            var styles = project with
            {
                Content = project.Content with
                {
                    Options = project.Content.Options with { PartsTable = true, FlagTable = true },
                    Labels = [note with { Symbol = LabelSymbol.Flag }, converted]
                }
            };
            var reopenedStyles = DrawingProjectCodec.Read(DrawingProjectCodec.Write(styles)).Render(restarted, null, null, default);
            check(reopenedStyles.Labels[0] is { FlagNote: true, Symbol: LabelSymbol.Flag, Key: "F1" } &&
                reopenedStyles.Labels[1] is { FullText: true, Symbol: LabelSymbol.Circle, Key: null } &&
                reopenedStyles.Labels[1].PartId == reopenedPart.Id,
                "Saving and reopening after a restart preserves the flag shape and the full-text part-label override");
            var changedAssembly = restartedAssembly with
            {
                Nodes = restartedAssembly.Nodes.Select(n => n.Id == NewId(20) ? n with { Scale = new(1, 2, 1) } : n).ToArray()
            };
            try
            {
                saved.Render(restarted with { Assembly = changedAssembly }, null, null, default);
                check(false, "A structurally edited vehicle cannot inherit a cross-session binding");
            }
            catch (DrawingVehicleMismatch e)
            {
                check(e.Message.Contains("differs"), "A mismatched vehicle requests vehicle selection before rendering");
            }
            check(saved.Render(restarted, null, null, default).Labels.Length == afterRestart.Labels.Length,
                "The same saved drawing can open with its original vehicle after a mismatch");
            var recaptured = source with
            {
                Assembly = source.Assembly with
                {
                    Topology = new(source.Assembly.Topology.Binding with { Revision = 2 }, source.Assembly.Topology.Parts, source.Assembly.Topology.Links)
                }
            };
            check(ProjectCraftIdentity.Rebind(saved.Content, saved.Vehicle!, saved.Source!.Value, recaptured).Labels.Single().Part == detail.Scope,
                "Recapture in the same session keeps the verified runtime part identity");
            var topology = source.Assembly.Topology;
            var duplicate = source.Assembly.Nodes.Single(n => n.Id == 20) with { Id = 30 };
            var duplicateParts = topology.Parts.Add(topology.Parts.Single(p => p.Id == 20) with { Id = 30 });
            var duplicateLinks = topology.Links.Add(new(SourceLinkKind.Structural,
                JointKey.Between(cut.A, cut.B with { Part = 30 })));
            var ambiguousAssembly = source.Assembly with
            {
                Nodes = [.. source.Assembly.Nodes, duplicate],
                Topology = new(topology.Binding, duplicateParts, duplicateLinks)
            };
            var ambiguousLabel = saved.Content with { Labels = [note with { PartId = 1 }] };
            var ambiguousIdentity = ProjectCraftIdentity.Capture(ambiguousAssembly, scene, ambiguousLabel);
            try
            {
                ProjectCraftIdentity.Rebind(ambiguousLabel, ambiguousIdentity, topology.Binding, source with
                {
                    Assembly = ambiguousAssembly with { Topology = new(restartedBinding, duplicateParts, duplicateLinks) }
                });
                check(false, "Coincident repeated parts cannot be assigned by traversal order");
            }
            catch (InvalidOperationException e)
            {
                check(e.Message.Contains("unique match"), "Restart binding refuses ambiguous repeated parts even on the identical assembly");
            }
            string file = Directory.EnumerateFiles(folder, name, SearchOption.AllDirectories).Single();
            byte[] before = File.ReadAllBytes(file);
            try
            {
                store.Save(project with { Version = -1 }, name);
                check(false, "An unsupported project cannot replace a saved drawing");
            }
            catch (InvalidDataException)
            {
                check(before.SequenceEqual(File.ReadAllBytes(file)), "A rejected project write leaves the existing file intact");
            }
            byte[] corrupt = "{\"Version\":1,\"Kind\":\"pawprints.project\"}"u8.ToArray();
            try
            {
                DrawingProjectCodec.Read(corrupt);
                check(false, "An incomplete drawing file must be rejected");
            }
            catch (InvalidDataException)
            {
                check(true, "An incomplete drawing file is rejected before rendering");
            }
            var blank = BlankDrawing.Create("Blank project", main.Options, default);
            var blankProject = DrawingProject.Capture(blank, new AnnotationDocument(blank.Scene!), null);
            var openedBlank = store.Read(store.Save(blankProject, null)).Render(null, null, null, default);
            check(openedBlank.Scene!.Views.Length == 0 && openedBlank.PoseSource == null &&
                openedBlank.Options.OutputPage == blank.Options.OutputPage, "An empty project reopens without a vehicle capture");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
