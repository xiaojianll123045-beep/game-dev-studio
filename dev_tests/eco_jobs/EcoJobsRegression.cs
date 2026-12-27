#if DEBUG
using System;
using System.Linq;

public sealed partial class TalentMarket
{
    internal static void EcoJobsSelfTest()
    {
        static void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException("eco_jobs: " + reason); }
        var m = new TalentMarket(71);
        CareerRegionWeight[] areas = [new("EM", 1), new("NA", 1)];
        for (int i = 0; i < 12; i++) {
            m.AdvanceRegionalSupply(i, 2020, i + 1, 0, null, areas);
            m.AdvanceRegionalSupply(i, 2020, i + 1, 0, null, areas);
        }
        Check(m.Applicants.Count == 6 && m.Applicants.Count(p => p.Source == TalentSource.Graduate) == 4, "annual intake");
        m = new TalentMarket(72);
        var p = new TalentApplicant(1, null, TalentMarketDomain.Games, 1, 9, 0, 0, 0, TalentSource.Graduate) { Region = "EM" };
        m._people.Add(1, p); m._nextPerson = 2;
        var job = m.Post("firm", TalentMarketDomain.Systems, 0, 3, 1, 10000, 90, 2, _ => true);
        m.AdvanceRegionalSupply(3, 2020, 4, 0, null, areas);
        m.CancelJob(job.Id, "firm");
        m = Load(m.Save());
        p = m.Applicants.Single();
        Check(p.Id == 1 && p.Domain == TalentMarketDomain.Systems && p.Region == "EM", "retraining after load");
        int paid = 0;
        bool Bid(Func<int, bool> pay) => m.TryTargetedBid(p, 5000, 4000, 90, 3, 500, 1, pay);
        bool Pay(int amount) { paid += amount; return true; }
        Check(!Bid(_ => false) && m.Jobs.Count == 0 && m.Offers.Count == 0, "failed payment");
        Check(Bid(Pay) && !Bid(Pay) && paid == 6000, "duplicate bid");
        string saved = m.Save();
        m = Load(saved);
        m.CloseOffers(3, (_, _) => false);
        Check(!m.PlayerCommitment(1) && m.Applicants.Count == 1 && paid == 6000, "lost bid");
        m = Load(saved);
        m.CloseOffers(3); m.CloseOffers(3);
        Check(m.Pending.Single().Person.Id == 1 && m.Applicants.Count == 0 && m.PlayerCommitment(1), "single winner");
        int starts = 0;
        m.StartHires(4, _ => false);
        m = Load(m.Save());
        Check(paid == 6000 && m.Pending.Single().SigningBonus == 500, "deferred signing bonus");
        m.StartHires(5, h => { starts++; return h.Person.Salary == 5000 && Pay(h.SigningBonus); });
        m.StartHires(4, _ => { starts++; return true; });
        Check(!m.PlayerCommitment(1) && paid == 6500 && starts == 1, "one start and one charge");
    }
}
#endif
