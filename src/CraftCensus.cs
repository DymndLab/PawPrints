using Blueprint.Rendering;
using Brutal.Numerics;
using Brutal.Render.Mesh;
using KSA;
using RenderCore;

namespace Blueprint;

static class CraftCensus
{
    // This visitor is always called on the KSA editor thread. The count pass
    // reads buffer lengths without expanding meshes or computing world poses.
    public static void VisitModels(PartTree tree, bool interior,
        Action<Part, MeshReference?, PbrMaterialReference?, PartModelDynamicModule?> visit)
    {
        foreach (var model in Models(tree, interior))
            visit(model.Part, model.Mesh, model.Material, model.Dynamic);
    }

    // Reacquire native spans at each index. A span must never survive a frame boundary.
    static IEnumerable<(Part Part, MeshReference? Mesh, PbrMaterialReference? Material, PartModelDynamicModule? Dynamic)>
        Models(PartTree tree, bool interior)
    {
        for (int i = 0; i < tree.Modules.Get<PartModelModule>().Length; i++)
        {
            var m = tree.Modules.Get<PartModelModule>()[i];
            var template = m.PartModel.Template;
            if (template.Internal == interior && template.RayTracing != PartModelModule.RaytracingMode.ShadowProxy)
                yield return (m.Parent, template.Mesh?.Value, template.Material?.Value, null);
        }
        if (interior) yield break;
        for (int i = 0; i < tree.Modules.Get<PartModelDynamicModule>().Length; i++)
        {
            var m = tree.Modules.Get<PartModelDynamicModule>()[i];
            yield return (m.Parent, m.PartModelDynamic.Template.Mesh?.Value, m.PartModelDynamic.Template.Material?.Value, m);
        }
        for (int i = 0; i < tree.Modules.Get<PartModelGlassModule>().Length; i++)
        {
            var m = tree.Modules.Get<PartModelGlassModule>()[i];
            yield return (m.Parent, m.PartModelGlass.Template.Mesh?.Value, m.PartModelGlass.Template.Material?.Value, null);
        }
    }

    public static IEnumerable<int> Count(PartTree tree, PartSupport support, CaptureStats stats, bool includeInternal,
        List<FuelHoseCapture.SampledRoute> hoses, CancellationToken token)
    {
        var sources = new HashSet<(MeshReference Mesh, int Primitive)>();
        var materials = new HashSet<string>(StringComparer.Ordinal);
        IEnumerable<int> CountModels(bool interior)
        {
            foreach (var (part, mesh, material, _) in Models(tree, interior))
            {
                token.ThrowIfCancellationRequested();
                if (mesh?.HostPrimitives != null)
                {
                    int index = 0;
                    foreach (var primitive in mesh.HostPrimitives)
                    {
                        int vertices = primitive.GetVertexSpan<float3>(MeshAttribute.Position).Length;
                        if (vertices == 0) { index++; continue; }
                        int triangles = (primitive.IndexBuffer == null ? 0 : primitive.IndexBuffer.ToSpan<int>().Length) / 3;
                        stats.Add(part.Template.Id, part.InstanceId, interior, vertices, triangles, sources.Add((mesh, index++)));
                        if ((index & 63) == 0) yield return 0;
                    }
                    if (support.Surface(part.Template.Id) != "structure")
                    {
                        CountMaterial(material?.NormalReference?.Value, interior);
                        CountMaterial(material?.DiffuseReference?.Value, interior);
                    }
                }
                yield return 0;
            }
        }

        void CountMaterial(TextureReference? reference, bool interior)
        {
            if (reference?.TextureAsset is not { HasHostData: true } asset ||
                !RawTexture.Supported((int)asset.SampleFormat) || !materials.Add(reference.Id))
                return;
            stats.Material(interior, asset.Width, asset.Height, asset.Width is >= 1 and <= 8192 && asset.Height is >= 1 and <= 8192 ? asset.FaceData(0).Length : 0, (int)asset.SampleFormat >= 131);
        }

        foreach (var step in CountModels(false)) yield return step;
        foreach (var route in FuelHoseCapture.Sample(tree, token))
        {
            int triangles = (route.Samples.Length - 1) * FuelHoseGeometry.RadialSegments * 2;
            stats.Add(route.First.Template.Id, route.First.InstanceId, false, route.Samples.Length * FuelHoseGeometry.RadialSegments, triangles, true, procedural: true);
            hoses.Add(route);
            yield return 0;
        }
        if (includeInternal)
            foreach (var step in CountModels(true)) yield return step;
        stats.Complete = true;
    }
}
