using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
    private static class DmAnnualOpeningSystemIndex
    {
        // Publication freezes the opening snapshot. Replacement and rollback select by object identity.
        private static readonly ConditionalWeakTable<WorldAnnualSnapshot, HashSet<string>> BySnapshot = new();

        internal static bool Contains(WorldAnnualSnapshot snapshot, string id) =>
            BySnapshot.GetValue(snapshot, static frozen => frozen.Products
                .Where(product => product.Kind == WorldAnnualProductKind.Computer)
                .Select(AnnualOpeningSystemId).ToHashSet(StringComparer.Ordinal)).Contains(id);
    }
}
