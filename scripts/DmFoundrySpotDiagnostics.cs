#if DEBUG
using System.Collections.Generic;

public partial class GameManager
{
    private static string DmFoundrySpotFirm(string owner) => owner switch {
        "studio/annual/NA/firm/243" => "annual/NA/firm/243",
        "studio/annual/EU/firm/173" => "annual/EU/firm/173",
        _ => null
    };

    private sealed class DmFoundrySpotRound
    {
        internal DmFoundrySpotRound(int process) => Process = process;

        internal int Process { get; }
        internal int AlreadyAttempted, NoCapacity, Ineligible, Eligible;
        internal readonly List<object> Sites = new();

        internal void Add(RegionalFoundry site, string filter, int? remaining, object balance)
        {
            switch (filter) {
                case "already_attempted": AlreadyAttempted++; break;
                case "no_capacity": NoCapacity++; break;
                case "ineligible": Ineligible++; break;
                default: Eligible++; break;
            }
            Sites.Add(new { supplier = site.Id, site.Region, filter, remaining, balance });
        }

        internal string TerminalReason => Sites.Count == 0 ? "no_sites" :
            AlreadyAttempted == Sites.Count ? "all_sites_attempted" :
            NoCapacity + AlreadyAttempted == Sites.Count ? "no_capacity_at_unattempted_sites" :
            Ineligible + AlreadyAttempted == Sites.Count ? "no_eligible_unattempted_sites" :
            "no_supplier_after_filters";
    }

    private void TraceDmFoundrySpotDecision(FoundrySpotRequest request, RegionalFoundry supplier,
        DmFoundrySpotRound observed, int round)
    {
        if (DmFoundrySpotFirm(request.Owner) is not { } firm || observed == null) return;
        TraceAnnualFactory(firm, request.Product.Id, "spot-selection", new {
            request.Key, round, observed.Process, request.B08Load, request.PackageLoad,
            picked = supplier?.Id, action = supplier == null ? "terminate" : "dispatch",
            reason = supplier == null ? observed.TerminalReason : null,
            observed.AlreadyAttempted, observed.NoCapacity, observed.Ineligible, observed.Eligible, sites = observed.Sites });
    }
}
#endif
