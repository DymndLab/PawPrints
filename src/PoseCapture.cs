using Blueprint.Rendering;
using Brutal.Numerics;
using KSA;
using M = System.Numerics.Matrix4x4;
using V = System.Numerics.Vector3;
namespace Blueprint;

static class PoseCapture
{


    static M Matrix(double4x4 native)
    {
        V Point(double x, double y, double z)
        {
            var p = new double3(x, y, z).Transform(native);
            return new((float)p.Y, (float)p.Z, (float)p.X);
        }
        var o = Point(0, 0, 0);
        var x = Point(0, 1, 0) - o;
        var y = Point(0, 0, 1) - o;
        var z = Point(1, 0, 0) - o;
        return new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, o.X, o.Y, o.Z, 1);
    }


    public static PoseControl[] Take(PartTree tree, AssemblyCapture assembly, PartSupport support, doubleQuat helm)
    {
        var result = new List<PoseControl>();
        Dictionary<uint, AssemblyNode>? nodes = null;
        ILookup<uint, AssemblyNode>? children = null;
        int trackCount = 0;
        foreach (var module in tree.Modules.Get<KeyframeAnimationModule>())
        {
            if (module.Shared.Duration <= 0)
                continue;
            var tracks = new List<PoseTrack>();
            var parentWorld = module.Parent.ComputeMatrixAsmb2VehicleAsmb();
            foreach (var child in module.Parent.SubParts)
            {
                if (!module.Shared.PartLookup.TryGetValue(child.Id, out var animation))
                    continue;
                if (++trackCount > 2048)
                    throw new InvalidOperationException("Craft animations exceed the pose capture budget.");
                if (!M.Invert(Matrix(child.ComputeMatrixAsmb2VehicleAsmb()), out var inverse))
                    throw new InvalidDataException("Part animation has a singular transform.");
                var deltas = new M[101];
                for (int i = 0; i <= 100; i++)
                {
                    var local = module.Shared.EvaluateWorldMatrix(animation, module.Shared.Duration * i / 100d);
                    float4x4.Decompose(local, out var scale, out var rotation, out var translation);
                    var nativeLocal = double4x4.CreateScale(double3.Unpack(in scale)) * double4x4.CreateFromQuaternion(doubleQuat.Unpack(in rotation)) * double4x4.CreateTranslation(double3.Unpack(in translation));
                    deltas[i] = inverse * Matrix(nativeLocal * parentWorld);
                    if (!float.IsFinite(deltas[i].GetDeterminant()))
                        throw new InvalidDataException("Invalid animation transform.");
                }
                nodes ??= assembly.Nodes.ToDictionary(n => n.Id);
                children ??= assembly.Nodes.Where(n => n.Parent.HasValue).ToLookup(n => n.Parent!.Value);
                tracks.Add(new(child.InstanceId, AssemblyGraph.Ancestors(nodes, child.InstanceId).Length,
                    AssemblyGraph.Subtree(children, child.InstanceId).ToArray(), deltas));
            }
            if (tracks.Count == 0 || !tracks.Any(t => t.Deltas.Any(d => d != t.Deltas[0])))
                continue;
            tree.States.TryGetTypeList(out ModuleStateful<KeyframeAnimationModule, KeyframeAnimationModule.State, EmptyStruct, EmptyStruct>.StateList states);
            int percent = (int)MathF.Round(states.GetModuleAndState(module).State.TimeCurrent / module.Shared.Duration * 100);
            var symmetry = new HashSet<uint> { module.Parent.InstanceId };
            var links = module.Parent.SymmetryLink ?? module.Parent.StructuralPart.SymmetryLink;
            if (links is { } linked)
                foreach (var group in linked.Symmetries)
                    foreach (var member in group.Parts)
                        foreach (var match in member.SubtreeModules.Get<KeyframeAnimationModule>())
                            if (match.TemplateId == module.TemplateId)
                                symmetry.Add(match.Parent.InstanceId);
            result.Add(new PoseControl(module.Parent.InstanceId, module.TemplateId, PartNames.Display(module.Parent.Template.Id, module.Parent.Template.DisplayName, support), module.ShowDeployRetract, Math.Clamp(percent, 0, 100), tracks.ToArray(), symmetry.ToArray()) { Owner = module.Parent.StructuralPart.InstanceId });
        }
        // Keep the individual nozzle identities for saved poses. Use the strongest
        // rated nozzle in each controller as the input for its moving nozzles.
        var drivers = new Dictionary<uint, uint>();
        foreach (var engines in tree.Modules.Get<EngineController>().ToArray().GroupBy(e => e.Parent.FullPart))
        {
            var members = new HashSet<uint>();
            double highest = 0;
            uint? driver = null;
            foreach (var engine in engines)
            {
                var conditions = new RocketCoreConditions[Rocket.FindCoreCountMax(engine.Rockets.AsSpan())];
                foreach (var rocket in engine.Rockets)
                {
                    // Includes turbine exhaust and verniers outside the primary core.
                    foreach (var nozzle in rocket.AllNozzles)
                        if (nozzle.Parent.GimbalAsmb is { } gimbal && gimbal.CanActuate())
                            members.Add(gimbal.Parent.InstanceId);
                    rocket.ComputeCoreConditions(1, conditions);
                    for (int i = 0; i < rocket.Cores.Length; i++)
                        foreach (var nozzle in rocket.Cores[i].Nozzles)
                        {
                            if (nozzle.Parent.GimbalAsmb is not { } actuator || !actuator.CanActuate()) continue;
                            double thrust = nozzle.ComputePerformance(in conditions[i], 0).GetTotalThrust();
                            if (double.IsFinite(thrust) && thrust > highest)
                            {
                                highest = thrust;
                                driver = actuator.Parent.InstanceId;
                            }
                        }
                }
            }
            if (driver is { } main)
                foreach (uint member in members) drivers[member] = main;
        }
        var moving = assembly.Geometry.Meshes.Where(m => m.GimbalNode.HasValue).Select(m => m.GimbalNode!.Value).ToHashSet();
        foreach (var gimbal in tree.Modules.Get<Gimbal>())
        {
            var part = gimbal.Parent;
            if (!moving.Remove(part.InstanceId) || !gimbal.CanActuate()) continue;
            var state = tree.Gimbals.GetState(gimbal);
            var frame = double4x4.CreateFromQuaternion(gimbal.Gimbal2Asmb)
                * double4x4.CreateTranslation(gimbal.PositionAsmb) * part.ComputeMatrixAsmb2VehicleAsmb();
            if (!M.Invert(Matrix(double4x4.CreateFromQuaternion(state.Gimbal2Asmb) * frame), out var fromCaptured))
                throw new InvalidDataException("A gimbal has a singular capture transform.");
            const float degrees = 180 / MathF.PI;
            var owner = part.StructuralPart;
            var peers = SymmetricOwners(owner).Select(p => p.InstanceId).ToHashSet();
            result.Add(new(part.InstanceId, "gimbal/" + gimbal.TemplateId, PartNames.Display(owner.Template.Id, owner.Template.DisplayName, support) + " / Gimbal", false, 0, [])
            {
                Owner = owner.InstanceId, Driver = drivers.GetValueOrDefault(part.InstanceId, part.InstanceId), PeerOwners = peers.ToArray(),
                Gimbal = new(gimbal.AxisY.MaxAngle * degrees, gimbal.AxisZ.MaxAngle * degrees, gimbal.ConstrainToCircle,
                    new(state.AngleY * degrees, state.AngleZ * degrees), fromCaptured, Matrix(frame)) { HelmFrame = Matrix(double4x4.CreateFromQuaternion(helm)) }
            });
        }
        // If a main nozzle has no drawable mesh, expose its remaining controls.
        var visible = result.Select(c => c.Part).ToHashSet();
        return result.Select(c => c.Driver is { } id && !visible.Contains(id) ? c with { Driver = c.Part } : c).ToArray();
    }

    static IEnumerable<Part> SymmetricOwners(Part owner)
    {
        yield return owner;
        var path = new Stack<Part>();
        for (Part? root = owner; root != null; root = root.TreeParent)
        {
            if (root.SymmetryLink is { } link)
                foreach (var group in link.Symmetries)
                    foreach (var member in group.Parts)
                    {
                        if (member.Template.Id != root.Template.Id) continue;
                        Part? corresponding = member;
                        foreach (var step in path)
                        {
                            var matches = corresponding.TreeChildren.Where(c => c.Template.Id == step.Template.Id).ToArray();
                            corresponding = matches.Length == 1 ? matches[0] : matches.FirstOrDefault(c =>
                                (c.PositionParentAsmb - step.PositionParentAsmb).Length() < .0001);
                            if (corresponding == null) break;
                        }
                        if (corresponding != null) yield return corresponding;
                    }
            path.Push(root);
        }
    }
}
