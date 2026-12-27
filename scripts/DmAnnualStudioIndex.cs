using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

internal sealed class DmAnnualStudioIndex
{
    // Reference identity keeps the index with its frozen snapshot through load and rollback.
    private static readonly ConditionalWeakTable<WorldAnnualSnapshot, DmAnnualStudioIndex> BySnapshot = new();
    private readonly Dictionary<string, string> ids;
    private readonly string nullNameId;

    private DmAnnualStudioIndex(WorldAnnualSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot.Firms, "source");
        ids = new(snapshot.Firms.Length, StringComparer.Ordinal);
        bool sawNullName = false;
        foreach (var firm in snapshot.Firms)
        {
            if (firm.Name != null)
                ids.TryAdd(firm.Name, firm.Id);
            else if (!sawNullName)
            {
                nullNameId = firm.Id;
                sawNullName = true;
            }
        }
    }

    internal static string Find(WorldAnnualSnapshot snapshot, string name)
    {
        if (snapshot == null) return null;
        var index = BySnapshot.GetValue(snapshot, static frozen => new(frozen));
        return name == null ? index.nullNameId : index.ids.GetValueOrDefault(name);
    }
}
