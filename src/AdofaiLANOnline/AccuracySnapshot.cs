using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AdofaiLANOnline
{
    /// <summary>An immutable realtime accuracy sample and its seven signed judge counts.</summary>
    internal sealed class AccuracySnapshot
    {
        private readonly ReadOnlyCollection<int> _counts;

        internal AccuracySnapshot(double xAccuracy, int[] counts)
        {
            if (double.IsNaN(xAccuracy) || double.IsInfinity(xAccuracy) || xAccuracy < 0d || xAccuracy > 100d)
                throw new ArgumentOutOfRangeException(nameof(xAccuracy), "X accuracy must be between 0 and 100 percent.");
            if (counts == null || counts.Length != 7)
                throw new ArgumentException("Exactly seven judge counts are required.", nameof(counts));
            XAccuracy = xAccuracy;
            _counts = Array.AsReadOnly((int[])counts.Clone());
        }

        internal double XAccuracy { get; }
        internal IReadOnlyList<int> Counts => _counts;
    }
}
