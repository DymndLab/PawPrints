namespace Blueprint.Rendering;

static class PrintGeneration
{
    // Starting over is explicit. Never strip missing references from an ordinary
    // regeneration, and never mutate the accepted sheet while rendering a candidate.
    public static Sheet Render(PoseSource source, Capture geometry, string craft, PrintOptions options,
        string[] warnings, Sheet? previous, bool startFresh, CancellationToken token, bool refreshCraft = false)
    {
        if (startFresh)
        {
            previous = null;
            options = options with { Drawing = null, Boxes = options.Boxes?.ClearBlankFits() };
        }
        CraftRefresh? refresh = null;
        if (previous?.PoseSource?.Assembly.Topology is { } oldSource && source.Assembly.Topology is { } newSource)
        {
            if (oldSource.Binding.Session != newSource.Binding.Session)
                throw new InvalidOperationException("This drawing's craft identity could not be retained. Start a new drawing to use this craft.");
            if (refreshCraft && newSource.Binding.Revision > oldSource.Binding.Revision)
                refresh = new(oldSource, newSource);
        }
        if (refreshCraft && refresh == null)
            throw new InvalidOperationException("Could not verify the identity of the edited vehicle.");
        if (previous?.Scene?.Drawing != null && options.Drawing != null && previous.Options.Page != options.Page)
            options = options with { Drawing = DrawingPlacements.Repage(previous.Scene, options) };
        var poses = previous?.Scene?.Poses ?? [];
        if (refresh != null) poses = refresh.Poses(poses, source);
        if (!options.FreeLayout && previous != null && previous.Options.Page != options.Page && options.Drawing is { } repaged)
        {
            var envelope = poses.Length == 0 ? geometry : new Capture(repaged.Views.SelectMany(v =>
                PartPoses.Exterior(source, PartPoses.Apply(source, poses, v.Id)).Meshes).ToArray());
            options = options with
            {
                Drawing = DrawingPlacements.FitToPage(envelope, options, repaged,
                    CompositionRegeneration.RepageObstacles(previous.Scene!, options))
            };
        }
        // Fit to a changed page before validating its plan: the old scale can be
        // larger than the new canvas even though the fitted scale is valid.
        if (poses.Length != 0)
        {
            var ids = options.Drawing?.Views.Select(v => v.Id) ?? SheetLayout.Plan(geometry, options).Select(v => v.Id);
            PartPoses.Validate(source, poses, ids.Concat(previous?.Details.Select(d => d.ViewId) ?? []));
        }
        if (options.Drawing == null)
        {
            var fit = geometry;
            if (poses.Length != 0)
            {
                var ids = SheetLayout.Plan(geometry, options).Select(region => region.Id);
                fit = new Capture(ids.SelectMany(id =>
                    PartPoses.Exterior(source, PartPoses.Apply(source, poses, id)).Meshes).ToArray());
            }
            var resolved = FixedViewLayouts.Resolve(fit, options);
            var regions = SheetLayout.Plan(fit, resolved, true);
            // The old portrait single-view region has no editable projection scale.
            // Resolve the standard single-view fit before adopting it into the editor.
            if (regions.Any(v => v.Frame == null))
                regions = SheetLayout.Plan(fit, resolved with { DrawingSize = 70 }, true);
            options = options with { Drawing = DrawingPlacements.FromViews(regions, resolved) };
        }
        var result = PosePainting.RenderMain(source, craft, options, warnings, poses, token,
            composeAnnotations: previous == null, deferPreview: previous != null);
        return previous == null ? result : CompositionRegeneration.Rebuild(result, previous, token,
            preservePaperPositions: refresh != null, refresh: refresh);
    }
}
