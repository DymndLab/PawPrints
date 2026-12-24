using Blueprint.Rendering;
using KSA;

namespace Blueprint;

static class EquipmentCapture
{
    // Keep one ground row per antenna. With Power & Gain enabled KSA selects
    // the longest two-way reach across bands shared with the launch pad.
    internal static double GroundRangeKm(Antenna antenna, CommsRules rules) =>
        CommsLinkBudget.RangeToGround(antenna.Specs, GroundStationTemplate.Pad, rules).Range / 1000;

    public static PartRating[] Take(PartTree tree, PartSupport support)
    {
        var ratings = new List<PartRating>();
        void Add(Part owner, PartSpecKind kind, List<SpecMetric> rows) =>
            ratings.Add(new(owner.InstanceId, kind, PartNames.Display(owner.Template.Id, owner.Template.DisplayName, support), rows.ToArray()));

        foreach (var group in tree.Modules.Get<Tank>().ToArray().GroupBy(t => t.Parent.StructuralPart))
        {
            List<SpecMetric> rows = [new("volume", "STORAGE VOLUME", "m³", group.Sum(t => (double)t.StorageVolume))];
            foreach (var resource in group.SelectMany(t => t.Moles).GroupBy(m => m.SubstancePhase.Name))
            {
                string name = resource.Key;
                double loaded = resource.Sum(m => (double)tree.Moles.States[m.StatesIdx].Mass);
                double capacity = resource.Sum(m => (double)m.GetStoredMass(m.ContainerVolume));
                rows.Add(new("loaded/" + name, name + " LOADED", "kg", loaded));
                rows.Add(new("capacity/" + name, name + " CAPACITY", "kg", capacity));
            }
            if (rows.Count == 1) rows.Add(new("contents", "CONTENTS", "", Text: "Unassigned"));
            Add(group.Key, PartSpecKind.Tank, rows);
        }

        foreach (var group in tree.Modules.Get<Parachute>().ToArray().GroupBy(c => c.Parent.StructuralPart))
        {
            var rows = new List<SpecMetric>();
            var sets = group.GroupBy(c => (c.Parent, c.GroupTemplateId)).ToArray();
            for (int i = 0; i < sets.Length; i++)
            {
                var chute = sets[i].First();
                var tuning = chute.Tuning;
                var authored = chute.GetAuthoredTuning();
                string prefix = sets.Length == 1 ? "" : (chute.IsDrogue ? "DROGUE " : "MAIN ") + (i + 1) + " / ";
                void Metric(string label, string unit, double value, string? text = null, bool deviates = false) =>
                    rows.Add(new(i + "/" + label, prefix + label, unit, value, Text: text, Deviates: deviates));
                Metric("FITTED CANOPIES", "", sets[i].Count(c => c.Fitted));
                Metric("TYPE", "", 0, chute.IsDrogue ? "Drogue" : "Main");
                Metric("CANOPY DIAMETER", "m", tuning.DiameterM, deviates: MathF.Round(tuning.DiameterM) != MathF.Round(authored.DiameterM));
                Metric("DEPLOY ALTITUDE", "m", tuning.DeployAltitudeM, tuning.DeployAltitudeM == 0 ? "Altitude gate off" : null, MathF.Round(tuning.DeployAltitudeM) != MathF.Round(authored.DeployAltitudeM));
                Metric("REEF RATIO", "%", tuning.ReefRatio * 100, deviates: tuning.ReefRatio != authored.ReefRatio);
                Metric("REEF DURATION", "s", tuning.ReefDurationS, deviates: MathF.Round(tuning.ReefDurationS) != MathF.Round(authored.ReefDurationS));
                Metric("RISER LENGTH", "m", chute.RiserLength, deviates: MathF.Round(tuning.RiserLengthM) != MathF.Round(authored.RiserLengthM));
                Metric("FULL DRAG AREA / CANOPY", "m²", ParachutePhysics.CdA(in tuning, ChuteState.Full, 1, 1));
                Metric("DEPLOY G-LIMIT", "g", tuning.GLimit, tuning.GLimit <= 0 ? "Off" : null, deviates: MathF.Round(tuning.GLimit) != MathF.Round(authored.GLimit));
                Metric("LINE RATING", "kN", tuning.LineRatingN / 1000);
                Metric("BURST PRESSURE", "kPa", tuning.BurstPressurePa / 1000);
            }
            Add(group.Key, PartSpecKind.Parachute, rows);
        }

        foreach (var group in tree.Modules.Get<Antenna>().ToArray().GroupBy(a => a.Parent.StructuralPart))
        {
            var rules = Universe.Rules.Comms;
            var rows = new List<SpecMetric>();
            var antennas = group.ToArray();
            for (int i = 0; i < antennas.Length; i++)
            {
                var antenna = antennas[i];
                string prefix = antennas.Length > 1 ? "ANT " + (i + 1) + " / " : "";
                rows.Add(new(i + "/rating", prefix + "ANTENNA RANGE POWER", "km", antenna.RangePowerMeters / 1000));
                if (!Universe.Rules.RequireSignal) continue;
                rows.Add(new(i + "/ground", prefix + "RANGE TO GROUND", "km", GroundRangeKm(antenna, rules)));
                if (rules.RelayPower)
                    rows.Add(new(i + "/relay", prefix + "RELAY POWER", "W", antenna.RelayConsumed.Value()));
            }
            if (!Universe.Rules.RequireSignal) rows.Add(new("signal", "SIGNAL REQUIREMENT", "", Text: "Off"));
            else if (!rules.RelayPower) rows.Add(new("relay-rule", "RELAY POWER RULE", "", Text: "Off"));
            Add(group.Key, PartSpecKind.Communications, rows);
        }
        return ratings.ToArray();
    }
}
