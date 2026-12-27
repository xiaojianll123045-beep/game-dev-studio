using System;
using System.Collections.Generic;
using System.Linq;

// Persistent work is the production data path. Admission, old-save migration and archival
// all use these same records; the month close never owns a second list of specialist actors.
public partial class GameManager
{
    private int _populationScheduledCalls;
    private int _populationNextQuarterCalls;
    private int _populationSpecialistAdvances;
    private int _populationFullAdvances;
    private IndustryCompetitorPopulation _indexedPopulation;

    private static int PopulationPhase(int companyId) => (companyId % 3 + 3) % 3;
    private static readonly IComparer<CompetitorPopulationWork> PopulationWorkOrder =
        Comparer<CompetitorPopulationWork>.Create((a,b) => {
            int order = a.Quarter.CompareTo(b.Quarter);
            if (order != 0) return order;
            order = a.CompanyId.CompareTo(b.CompanyId);
            return order != 0 ? order : a.Kind.CompareTo(b.Kind);
        });

    private void ReconcilePopulationRoster()
    {
        var population = Population;
        if (ReferenceEquals(_indexedPopulation, population)) return;
        // Rebuild runtime indexes for the restored roster without changing its saved work queue.
        _indexedPopulation = population;
        _populationByName.Clear();
        _populationStudioIndex = null;
        for (int i = 0; i < population.Active.Count; i++) {
            var company = population.Active[i];
            _populationByName.Add(company.Name, company);
            if (company.Id > 0) company.RegisteredOffice ??= ResolveCompanyOffice(company);
        }
        // Legacy archives predate the physical split. They already have a closure receipt;
        // do not pay wages, allocate another talent pool or emit a second bankruptcy.
        var archived = new Dictionary<int,int>(population.Archive.Count);
        for (int i = 0; i < population.Archive.Count; i++) archived.Add(population.Archive[i].Id,i);
        _competitor.Studios.RemoveAll(studio => {
            if (!archived.TryGetValue(CompetitorCompanyId(studio.Name),out int index)) return false;
            var closure = population.Archive[index];
            if (closure.Works.Length == 0 && studio.Releases.Count > 0)
                population.Archive[index] = closure with { Works = studio.Releases.Where(r => r.ReleaseMonth <= closure.Closed)
                    .Select(release => LegacyWork(studio,release)).ToArray() };
            return true;
        });
    }

    private void EnqueuePopulationWork(CompetitorPopulationWork work)
    {
        var queue = Population.WorkQueue;
        if (queue.Count == 0 || PopulationWorkOrder.Compare(queue[^1], work) < 0) { queue.Add(work); return; }
        int slot = queue.BinarySearch(work,PopulationWorkOrder);
        if (slot >= 0) return;
        slot = ~slot;
        queue.Insert(slot,work);
        if (slot < Population.WorkCursor) Population.WorkCursor++;
    }

    private void SchedulePopulationQuarter(int quarter)
    {
        _populationNextQuarterCalls++;
        Population.WorkScheduledQuarter = quarter;
        // The cursor describes only the retained quarter. Saving completed centuries of work
        // makes both save validation and every replay hash grow with history.
        var queue = Population.WorkQueue;
        if (Population.WorkCursor > 0) queue.RemoveRange(0, Population.WorkCursor);
        Population.WorkCursor = 0;
        queue.RemoveAll(work => work.Quarter < quarter);
        bool merge = queue.Count > 0;
        // The only whole-population planning pass, at quarter close. Monthly execution is a cursor walk.
        // Active companies are already in ID order. Generate the quarter in queue order and
        // only sort and deduplicate if admissions already placed work in the retained queue.
        foreach (var company in Population.Active) {
            if (company.Id == 0) continue;
            if (!company.OrganizationBound || !company.CompilerEstateBound) queue.Add(new(company.Id,quarter,CompetitorPopulationWorkKind.Organization));
            if (company.Tier != CompetitorTier.Specialist) continue;
            queue.Add(new(company.Id,quarter,CompetitorPopulationWorkKind.Jobs));
            if (PopulationPhase(company.Id) == quarter % 3) queue.Add(new(company.Id,quarter,CompetitorPopulationWorkKind.Knowledge));
            queue.Add(new(company.Id,quarter,CompetitorPopulationWorkKind.Review));
        }
        if (!merge) return;
        queue.Sort(PopulationWorkOrder);
        int write = 1;
        for (int read = 1; read < queue.Count; read++)
            if (PopulationWorkOrder.Compare(queue[write - 1], queue[read]) != 0) queue[write++] = queue[read];
        queue.RemoveRange(write, queue.Count - write);
    }

    private void SchedulePopulationWork(CompetitorLegalCompany company)
    {
        if (company.Id == 0) return;
        _populationScheduledCalls++;
        int quarter = Math.Max(0,Population.WorkScheduledQuarter < 0 ? RivalQuarter : Population.WorkScheduledQuarter);
        EnqueuePopulationWork(new(company.Id,quarter,CompetitorPopulationWorkKind.Organization));
        if (company.Tier != CompetitorTier.Specialist) return;
            EnqueuePopulationWork(new(company.Id,quarter,CompetitorPopulationWorkKind.Jobs));
            if (PopulationPhase(company.Id) == quarter % 3) EnqueuePopulationWork(new(company.Id,quarter,CompetitorPopulationWorkKind.Knowledge));
            EnqueuePopulationWork(new(company.Id,quarter,CompetitorPopulationWorkKind.Review));
        }

    private static void RemovePopulationWork(IndustryCompetitorPopulation population, int companyId)
    {
        var queue = population.WorkQueue;
        int first = 0;
        while (first < queue.Count && queue[first].CompanyId != companyId) first++;
        int cursor = Math.Clamp(population.WorkCursor, 0, queue.Count);
        int write = first, processed = Math.Min(first, cursor);
        for (int read = first + 1; read < queue.Count; read++) {
            if (queue[read].CompanyId == companyId) continue;
            if (read < cursor) processed++;
            queue[write++] = queue[read];
        }
        if (write < queue.Count) queue.RemoveRange(write, queue.Count - write);
        population.WorkCursor = processed;
    }

    private void AdvancePopulationWorkQueue()
    {
        var queue = Population.WorkQueue;
        // A missing studio must not starve unrelated companies. Compact pending work only on failure.
        List<CompetitorPopulationWork> retry = null;
        while (Population.WorkCursor < queue.Count && queue[Population.WorkCursor].Quarter <= RivalQuarter) {
            int cursor = Population.WorkCursor;
            var work = queue[cursor];
            if (PopulationById(work.CompanyId) is not {} company) { Population.WorkCursor++; continue; }
            var studio = FindPopulationWorkStudio(company.Name);
            if (studio == null) {
                (retry ??= new()).Add(work);
                Population.WorkCursor++;
                continue;
            }
            switch (work.Kind) {
                case CompetitorPopulationWorkKind.Organization:
                    if (!company.OrganizationBound || !company.CompilerEstateBound) AttachPopulationDivisions(company,studio);
                    if (!company.OrganizationBound) (retry ??= new()).Add(work);
                    break;
                case CompetitorPopulationWorkKind.Jobs:
                    // Legacy queue entry. All operating teams now synchronize once per month below.
                    break;
                case CompetitorPopulationWorkKind.Knowledge:
                    AdvancePopulationSpecialist(company,studio);
                    break;
                case CompetitorPopulationWorkKind.Review:
                    ReviewPopulationSpecialist(company,studio);
                    break;
                default: throw new InvalidOperationException("Unknown competitor population event");
            }
            Population.WorkCursor = cursor + 1;
        }
        if (retry != null) {
            queue.RemoveRange(0, Population.WorkCursor);
            queue.InsertRange(0, retry);
            Population.WorkCursor = 0;
            _populationStudioIndex = null;
        }
    }

    private void AdvanceFullOperators()
    {
        for (int i = 0; i < Population.Active.Count; i++) {
            var company = Population.Active[i];
            if (company.Id == 0) continue;
            var studio = FindPopulationWorkStudio(company.Name);
            if (studio == null) continue;
            var firm = _populationFirms.GetValueOrDefault(company.Name);
            SyncPopulationJobs(company,studio,firm);
            if (firm != null && !company.InRestructuring) AdvancePopulationPackaging(company, firm);
            if (company.Tier == CompetitorTier.Full) _populationFullAdvances++;
        }
    }

    // Historical queue entries are consumed without reapplying the retired free knowledge gain.
    private void AdvancePopulationSpecialist(CompetitorLegalCompany company, AIStudio studio) => _populationSpecialistAdvances++;

    private static double PopulationExplorationQuota(AIStudio studio, EmpireDivision unit) =>
        EmpireExploration.Effective(unit?.Quota ?? 0, studio.IsListed);

    private static int PopulationDeliveryStaff(AIStudio studio, EmpireDivision unit, int staff)
    {
        return (int)EmpireExploration.SplitStaff(staff, PopulationExplorationQuota(studio, unit)).Delivery;
    }

    private void ReviewPopulationSpecialists()
    {
        // Retained for fixture/API compatibility. Production closes reviews from WorkQueue.
        for (int i = 0; i < Population.Active.Count; i++) {
            var company = Population.Active[i];
            if (company.Tier == CompetitorTier.Specialist) ReviewPopulationSpecialist(company,FindPopulationWorkStudio(company.Name));
        }
    }
    private AIStudio FindPopulationWorkStudio(string name) => TechReferencePath ? PopulationOperatingStudio(name) : FindLiveRivalStudio(name);

    private void ReviewPopulationSpecialist(CompetitorLegalCompany company, AIStudio studio)
    {
        if (studio == null || company.Tier != CompetitorTier.Specialist || company.LastSpecialistReviewQuarter == RivalQuarter) return;
        long receipts = EcoVendorQuarterRevenue(company.Name, RivalQuarter * 3 - 1);
        bool qualified = ObserveServiceQuarter(company, RivalQuarter, studio.LastQuarterProfit,
            studio.EmployeeCount, receipts);
        bool selfFunded = company.Asset == "studio" && company.OrganizationBound &&
            company.Divisions.Exists(d => d.Kind == EmpireKind.Games) && CanSelfFundGameGroup(company, studio);
        if (qualified || company.PuzzleAcquired || selfFunded || company.Asset == "studio" && company.RankedYears >= PopRules.RankYears) {
            PromotePopulationCompany(company);
            if (selfFunded && company.Tier == CompetitorTier.Full) ApplyIndustryGroupInvestments(company.Id);
        }
    }
    private void ResolvePopulationPromotions()
    {
        // Promotion is deliberately event-driven. New/legacy eligibility publishes its own review event.
        if (Population.WorkScheduledQuarter < 0) SchedulePopulationQuarter(RivalQuarter);
    }
}
