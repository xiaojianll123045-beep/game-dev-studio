#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal void AuditAiParity()
    {
        string digest = IndustryWorldHash();
        int evaluated = 0, eligible = 0, mismatches = 0, noFirm = 0;
        foreach (var c in Population.Active.Where(x => x.Id > 0 && !x.InRestructuring))
        {
            var studio = RivalStudio(c.Name);
            if (studio is not { IsOperating: true }) continue;
            if (FindRivalFirm(c.Name) == null) noFirm++;
            var tier = c.Tier;
            (string game, int slots, bool vendor, bool funding, bool diplomacy) Probe(CompetitorTier label, int month)
            {
                c.Tier = label;
                return (OrdinaryTitleEligibility(studio, c.Id, month), F17VendorCapacity(studio), EcoCanSupplyServices(studio, CommissionService.Art),
                    IndependentFundingRival(studio), CanExecuteDiplomacyOrder(c.Id));
            }
            try
            {
                if (!Court.Companies.ContainsKey(c.Id))
                {
                    Court.Companies.Add(c.Id, new() { Stage = CompetitorCourtStage.Court });
                    try
                    {
                        c.Tier = CompetitorTier.Specialist;
                        if (!CourtDefersClosure(studio)) throw new Exception("Specialist court stay ignored");
                        c.Tier = CompetitorTier.Full;
                        if (!CourtDefersClosure(studio)) throw new Exception("Full court stay ignored");
                    }
                    finally { Court.Companies.Remove(c.Id); }
                }
                for (int i = 0; i < 3; i++)
                {
                    var small = Probe(CompetitorTier.Specialist, GameMonth+i);
                    var large = Probe(CompetitorTier.Full, GameMonth+i);
                    evaluated++;
                    if (small.game == null || large.game == null) eligible++;
                    if (small == large) continue;
                    mismatches++;
                    GD.Print($"AUDIT TIER id={c.Id} month={GameMonth+i} small={small} full={large}");
                }
            }
            finally { c.Tier = tier; }
        }
        GD.Print($"AUDIT AI evaluated={evaluated} eligible={eligible} noFirm={noFirm} mismatches={mismatches}");
        if (IndustryWorldHash() != digest || mismatches != 0 || eligible == 0) throw new Exception("AI eligibility by tier or empty sample");
    }
}
#endif
