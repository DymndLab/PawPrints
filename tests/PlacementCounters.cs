using System.Collections;
using System.Numerics;
using System.Reflection;
using HarmonyLib;

// Optional instrumentation for disposable native acceptance. Ordinary timing runs omit the patches.
static class PlacementCounters
{
    static readonly Dictionary<string, long> totals = new();
    static readonly List<object> checkpoints = [];
    static bool enabled;
    static void Add(string name, long value = 1)
    {
        lock (totals) totals[name] = totals.GetValueOrDefault(name) + value;
    }

    public static void Start(Assembly mod)
    {
        enabled = Environment.GetEnvironmentVariable("BLUEPRINT_PLACEMENT_COUNTERS") == "1";
        if (!enabled) return;
        var harmony = new Harmony("blueprint.acceptance.placement-counters");
        Type? Lookup(string name) => mod.GetType("Blueprint.Rendering." + name);
        HarmonyMethod Handler(string name) => new(typeof(PlacementCounters).GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Static)!);
        foreach (var (type, method) in new[] { ("BlueprintRenderer", "RenderView"),
            ("ExplodedGeometry", "Render"), ("Sheet", "MakePreview"), ("HeightDimensions", "Measure") })
            harmony.Patch(AccessTools.Method(Lookup(type), method), prefix: Handler(nameof(Count)));
        harmony.Patch(AccessTools.Method(Lookup("CurvatureLines"), "Build"), postfix: Handler(nameof(Curvature)));
        if (Lookup("CaptureMeasurements") is {} measurements)
        {
            harmony.Patch(measurements.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single(),
                prefix: Handler(nameof(Bounds)));
            harmony.Patch(AccessTools.Method(measurements, "Project"), prefix: Handler(nameof(Project)));
        }
    }

    static void Count(MethodBase __originalMethod) => Add(__originalMethod.DeclaringType!.Name + "." + __originalMethod.Name);
    static void Bounds() => Add("worldBoundsWalk");
    static void Project(object __instance, Vector3 right, Vector3 up)
    {
        var cache = (IDictionary)AccessTools.Field(__instance.GetType(), "projections").GetValue(__instance)!;
        lock (cache) Add(cache.Contains((right, up)) ? "projectionHit" : "projectionWalk");
    }
    static void Curvature(object __result)
    {
        var bytes = (long)AccessTools.Property(__result.GetType(), "EstimatedRetainedBytes").GetValue(__result)!;
        Add("curvatureBuild");
        Add("curvatureBuiltBytes", bytes);
        if (bytes > 64L * 1024 * 1024) Add("curvatureOverRetentionCap");
    }
    public static void Record(string stage)
    {
        if (enabled)
            lock (totals) checkpoints.Add(new { stage, counts = new Dictionary<string, long>(totals) });
    }
    public static void Save(string instance)
    {
        if (enabled) File.WriteAllText(Path.Combine(instance, "placement-counter-acceptance.json"),
            System.Text.Json.JsonSerializer.Serialize(checkpoints, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
