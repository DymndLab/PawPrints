using System.Numerics;

namespace Blueprint.Rendering;

static class ChuteDiagram
{
    public const int Main = 1, Drogue = 2, Deployment = 4, Hardware = 8, Limits = 16;
    public static bool IsHeading(string text) => text is "DEPLOYMENT" or "HARDWARE DETAILS" or "LIMITS" or "SHARED LIMITS" || text.EndsWith(" FITTED");
    static string Field(SpecMetric r) => r.Key[(r.Key.IndexOf('/') + 1)..];
    static string Value(SpecMetric r) => r.Text ?? PerformancePainting.Value(r.Vacuum, r.Unit);

    public const string DeviationNote = "Note deviation from typical specifications";
    public static int ReservedNumber(RenderScene scene) => scene.Specs
        .Where(b => b.Kind == PartSpecKind.Parachute).Select(b => b.DeviationNoteNumber).DefaultIfEmpty().Max();

    public static int NoteNumber(RenderScene scene, IReadOnlyList<PartLabel> labels) =>
        ReservedNumber(scene) is > 0 and var number ? number : FlagnoteNumbers.Next(labels);

    public static string Marker(RenderScene scene, IReadOnlyList<PartLabel> labels) =>
        scene.Options.FlagTable ? $"FL{NoteNumber(scene, labels)}" : "*";

    public static RenderScene AssignNote(RenderScene scene, IReadOnlyList<PartLabel> labels)
    {
        if (scene.Performance is not { } data) return scene;
        int number = ReservedNumber(scene);
        if (number == 0 && !scene.Options.FlagTable) return scene;
        var affected = scene.Specs.Where(b => ShowsDeviation(data, b)).ToArray();
        if (affected.Length == 0) return scene;
        if (number == 0 || FlagnoteNumbers.Normalize(labels, false).Any(l => l.FlagNote && l.FlagnoteNumber == number))
            number = FlagnoteNumbers.Next(labels);
        if (affected.All(b => b.DeviationNoteNumber == number)) return scene;
        return scene.WithSpecs(scene.Specs.Select(b => affected.Contains(b) ? b with { DeviationNoteNumber = number } : b).ToArray());
    }

    public static bool ShowsDeviation(PerformanceData data, SpecBlock block)
    {
        if (block.Kind != PartSpecKind.Parachute) return false;
        if (block.HiddenMetrics.Length > 0) return SpecMetrics.Rows(data, block).Any(r => r.Deviates);
        return Groups(data, block).Any(g => g.Values.Any(r => r.Deviates && (Field(r) switch
        {
            "CANOPY DIAMETER" => true,
            "RISER LENGTH" => (block.ChuteFields & Hardware) != 0,
            "DEPLOY G-LIMIT" => (block.ChuteFields & Limits) != 0,
            _ => (block.ChuteFields & Deployment) != 0
        })));
    }

    public static float Layout(PerformanceData data, SpecBlock block, float width, int font,
        Action<Vector2, Vector2, float>? line = null, Action<string, Vector2, int>? text = null, string marker = "*")
    {
        var groups = Groups(data, block);
        if (groups.Length == 0) return 0;
        float column = width / groups.Length, height = 0;
        var shared = new[] { "DEPLOY G-LIMIT", "BURST PRESSURE" }.Where(k => groups.Length > 1 &&
            groups.All(g => g.ContainsKey(k) && Value(g[k]) == Value(groups[0][k]) && g[k].Deviates == groups[0][k].Deviates)).ToHashSet();
        for (int i = 0; i < groups.Length; i++)
        {
            var g = groups[i];
            float left = column * i, y = 0;
            var captions = new List<(string Value, float Top, int Size)>();
            void Row(string value)
            {
                int size = font;
                while (size > 1 && value.Length * NativeText.MonoWidth(size) > column - (groups.Length > 1 ? 10 : 0))
                    size--;
                captions.Add((value, y, size));
                y += font * 1.35f;
            }
            bool drogue = g["TYPE"].Text == "Drogue";
            int count = (int)(g["FITTED CANOPIES"].Vacuum ?? 0);
            Row($"{g["TYPE"].Text?.ToUpperInvariant()} / {count} FITTED");
            float scale = Math.Min(column / 410, font / 15f);
            if (line != null) Canopies(count, drogue, block.ChuteCrown, new(left + column / 2, y + 32 * scale), scale, line);
            y += 125 * scale;
            Row("Diameter " + Value(g["CANOPY DIAMETER"]) + (g["CANOPY DIAMETER"].Deviates ? " " + marker : ""));
            void Section(int bit, string title, params string[] keys)
            {
                if ((block.ChuteFields & bit) == 0) return;
                var rows = keys.Where(k => g.ContainsKey(k) && !shared.Contains(k)).ToArray();
                if (rows.Length == 0) return;
                y += font * .6f; Row(title);
                foreach (var k in rows) Row(k + "  " + Value(g[k]) + (g[k].Deviates ? " " + marker : ""));
            }
            Section(Deployment, "DEPLOYMENT", "DEPLOY ALTITUDE", "REEF RATIO", "REEF DURATION");
            Section(Hardware, "HARDWARE DETAILS", "RISER LENGTH", "FULL DRAG AREA / CANOPY", "LINE RATING");
            Section(Limits, "LIMITS", "DEPLOY G-LIMIT", "BURST PRESSURE");
            if (text != null)
            {
                float span = captions.Max(c => c.Value.Length * NativeText.MonoWidth(c.Size));
                float offset = groups.Length > 1 && i == groups.Length - 1 ? column - span : 0;
                foreach (var caption in captions)
                    text(caption.Value, new(left + offset, caption.Top), caption.Size);
            }
            height = Math.Max(y, height);
        }
        if ((block.ChuteFields & Limits) != 0 && shared.Count > 0)
        {
            height += font * .6f;
            line?.Invoke(new(0,height), new(width,height), .5f);
            height += font * .6f;
            text?.Invoke("SHARED LIMITS", new(0,height), font); height += font * 1.35f;
            float x = 0;
            foreach (var k in shared)
            {
                var metric = groups[0][k];
                string label = k + "  " + Value(metric) + (metric.Deviates ? " " + marker : "");
                float span = label.Length * NativeText.MonoWidth(font);
                if (x > 0 && x + span > width) { x = 0; height += font * 1.35f; }
                text?.Invoke(label, new(x,height), font);
                x += span + font * 1.5f;
            }
            height += font * 1.35f;
        }
        return height - font * .35f;
    }

    public static int GroupCount(PerformanceData data, SpecBlock block) => Groups(data,block).Length;

    static Dictionary<string, SpecMetric>[] Groups(PerformanceData data, SpecBlock block) => SpecMetrics.Equipment(data, block).Rows.GroupBy(r => r.Key.Split('/')[0])
            .Select(g => g.ToDictionary(Field)).Where(g => g.ContainsKey("TYPE"))
            .Where(g => (block.ChuteFields & (g["TYPE"].Text == "Drogue" ? Drogue : Main)) != 0).ToArray();

    static void Canopies(int count, bool drogue, bool crown, Vector2 origin, float scale, Action<Vector2,Vector2,float> line)
    {
        (float x,float y)[] positions = count switch {
            1 => [(0,0)], 2 => [(-40,0),(40,crown ? 0 : 18)],
            3 => crown ? [(0,0),(-60,20),(60,20)] : [(-85,0),(65,0),(0,30)],
            _ => crown ? [(-31,0),(31,6),(-102,30),(102,36)] : [(-106,0),(43,0),(-43,60),(106,60)]
        };
        static float Top(float u) => -32 * MathF.Sqrt(Math.Max(0,1-u*u/2025));
        static float Hem(float u) => -3 * Math.Abs(MathF.Sin((u+45)*MathF.PI/22.5f));

        // Walk front to back. Only the cloth hides ink, leaving the gaps between
        // suspension lines and the underlying drawing paper transparent.
        var foreground = new List<Matrix3x2>();
        foreach (var (x,y) in positions.Take(Math.Max(0,count)).Reverse())
        {
            float size = drogue ? .72f : 1;
            var matrix = Matrix3x2.CreateScale(size) * Matrix3x2.CreateRotation(x / 650) *
                Matrix3x2.CreateTranslation(x,y * .65f) * Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(origin);
            bool Covered(Vector2 point)
            {
                foreach (var inverse in foreground)
                {
                    var p = Vector2.Transform(point, inverse);
                    if (Math.Abs(p.X) <= 45 && p.Y >= Top(p.X) && p.Y <= Hem(p.X))
                        return true;
                }
                return false;
            }
            void Stroke(float x1,float y1,float x2,float y2,float ink=1)
            {
                var start = Vector2.Transform(new(x1,y1),matrix);
                var end = Vector2.Transform(new(x2,y2),matrix);
                if (foreground.Count == 0)
                {
                    line(start,end,ink);
                    return;
                }
                // Sample below pixel resolution, then emit each visible run as
                // one vector to keep the original line weight in both renderers.
                int steps = Math.Max(1,(int)MathF.Ceiling(Vector2.Distance(start,end)*4));
                int run = -1;
                for (int i=0; i<=steps; i++)
                {
                    bool visible = i < steps && !Covered(Vector2.Lerp(start,end,(i+.5f)/steps));
                    if (visible && run < 0) run = i;
                    if (!visible && run >= 0)
                    {
                        line(Vector2.Lerp(start,end,(float)run/steps),Vector2.Lerp(start,end,(float)i/steps),ink);
                        run = -1;
                    }
                }
            }
            for(int j=-45;j<45;j+=3) Stroke(j,Top(j),j+3,Top(j+3));
            for(int j=-45;j<45;j+=3) Stroke(j,Hem(j),j+3,Hem(j+3));
            for(int j=-2;j<=2;j++) { float u=j*22.5f; Stroke(u,0,0,58); Stroke(u,0,u,Top(u)); }
            Stroke(0,58,0,63);
            for (int x0=-44; x0<44; x0+=2)
            {
                float mid = (Top(x0)+Hem(x0))*.5f, next=(Top(x0+2)+Hem(x0+2))*.5f;
                Stroke(x0,mid,x0+2,next,.65f);
            }
            // Clip diagonal ink to alternating gores and reef bands. Vary the
            // seam inset slightly so the ends do not form a second hard border.
            for (int slope=-1;slope<=1;slope+=2)
                for (int intercept=-80;intercept<80;intercept+=5)
                    for (int x0=-44;x0<44;x0++)
                    {
                        float y0=slope*x0+intercept;
                        bool Inside(float u,float v)
                        {
                            int col=(int)((u+45)/22.5f);
                            float top=Top(u), bottom=Hem(u), mid=(top+bottom)*.5f;
                            int row=v<mid ? 0 : 1;
                            float inset=.6f+Math.Abs(MathF.Sin(intercept*12+col));
                            float local=u+45-col*22.5f;
                            return (col+row)%2==0 && local>inset && local<22.5f-inset &&
                                v>(row==0?top:mid)+inset && v<(row==0?mid:bottom)-inset;
                        }
                        if (Inside(x0,y0) && Inside(x0+1,y0+slope))
                            Stroke(x0,y0,x0+1,y0+slope,.48f);
                    }
            if (Matrix3x2.Invert(matrix, out var inverse)) foreground.Add(inverse);
        }
    }
}
