using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal static partial class Wire
    {
        internal static JObject ResultFields(RoundResult result)
        {
            var fields = new JObject();
            if (result.Sample != null)
            {
                fields["x"] = result.Sample.XAccuracy;
                var counts = new JArray();
                for (int i = 0; i < 7; i++) counts.Add(result.Sample.Counts[i]);
                fields["counts"] = counts;
            }
            if (result.Name != null) fields["name"] = result.Name;
            if (result.XPerfect is int perfect) fields["xPerfect"] = perfect;
            return fields;
        }

        internal static RoundResult ReadResult(JObject fields, string name)
        {
            if (fields["x"] == null || fields["counts"] == null)
            {
                int? missingPerfect = fields["xPerfect"] == null ? (int?)null : Number(fields, "xPerfect", 0, 1000000000);
                return new RoundResult(name, null, missingPerfect);
            }
            if (!TryAccuracy(fields, out var sample)) throw Bad();
            int? perfect = fields["xPerfect"] == null ? (int?)null : Number(fields, "xPerfect", 0, 1000000000);
            return new RoundResult(name, sample, perfect);
        }

        internal static IReadOnlyList<RoundResult> ReadResults(JObject message)
        {
            if (!(message["rows"] is JArray list) || list.Count < 1 || list.Count > LanServer.MaxCapacity) throw Bad();
            var names = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var rows = new List<RoundResult>(list.Count);
            foreach (var token in list)
            {
                if (!(token is JObject row)) throw Bad();
                string name = Text(row, "name", 32);
                if (!names.Add(name)) throw Bad();
                rows.Add(ReadResult(row, name));
            }
            return RoundResult.Rank(rows);
        }
    }
}
