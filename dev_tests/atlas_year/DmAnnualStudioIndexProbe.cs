using System;
using System.Linq;

internal static class DmAnnualStudioIndexProbe
{
    internal static void Run()
    {
        var before = Snapshot(Firm("before", "Studio"), Firm("later", "Studio"),
            Firm("lower", "studio"), Firm("", "EmptyId"), Firm("empty-name", ""),
            Firm(null, null), Firm("later-null", null), Firm(null, "NoId"), Firm("later-id", "NoId"),
            Firm("composed", "é"), Firm("decomposed", "é"));
        var after = before with { Firms = [Firm("after", "Studio"), Firm("after-null", null)] };
        var reopened = before with { Firms = before.Firms.Reverse().ToArray() };
        var empty = before with { Firms = [] };
        string[] names = [null, "", "Studio", "studio", "STUDIO", "EmptyId", "NoId", "é", "é", "missing"];

        foreach (var snapshot in new[] { before, after, null, reopened, empty, before, after, before })
        foreach (string name in names)
        {
            string expected = snapshot?.Firms.FirstOrDefault(firm => firm.Name == name)?.Id;
            string actual = DmAnnualStudioIndex.Find(snapshot, name);
            if (actual != expected)
                throw new InvalidOperationException($"Annual studio lookup for {name ?? "<null>"}: expected {expected ?? "<null>"}, got {actual ?? "<null>"}");
        }
    }

    private static WorldAnnualSnapshot Snapshot(params WorldAnnualFirm[] firms) =>
        new(new DateOnly(1999, 12, 31), [], firms, [], [], [], [], [], [], []);

    private static WorldAnnualFirm Firm(string id, string name) =>
        new(id, name, "NA", new DateOnly(1980, 1, 1), null, "services", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
