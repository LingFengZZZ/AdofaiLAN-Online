using System;
using System.Collections.Generic;

namespace AdofaiLANOnline
{
    internal sealed class RoundResult
    {
        internal RoundResult(string name, AccuracySnapshot sample, int? xPerfect)
        {
            Name = name;
            Sample = sample;
            XPerfect = xPerfect;
        }

        internal string Name { get; }
        internal AccuracySnapshot Sample { get; }
        internal int? XPerfect { get; }

        internal static IReadOnlyList<RoundResult> Rank(IEnumerable<RoundResult> results)
        {
            var rows = new List<RoundResult>(results);
            rows.Sort((left, right) =>
            {
                int byAccuracy = Nullable.Compare(right.Sample?.XAccuracy, left.Sample?.XAccuracy);
                if (byAccuracy != 0) return byAccuracy;
                int byPerfect = Nullable.Compare(right.XPerfect, left.XPerfect);
                return byPerfect != 0 ? byPerfect : StringComparer.Ordinal.Compare(left.Name, right.Name);
            });
            return rows.AsReadOnly();
        }
    }
}
