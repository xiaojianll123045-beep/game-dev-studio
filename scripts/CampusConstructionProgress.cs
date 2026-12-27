using System;
using System.Linq;

public partial class GameManager
{
    private void AdvanceConstructionWork(CampusTitle site)
    {
        if (site.Work<=0 || site.Start>=GameMonth || site.Job?.Paused==true) return;
        if (site.Job is {} job && job.RemainingCost>0) {
            double installment = job.RemainingCost/site.Work;
            if (!PayCampusClosureExpense(site,site.FloodClosure,installment,"construction",out double paid)) return;
            if (job.ManagedFireShare is double share) RecordManagedConstructionPayment(site.Id, share, paid);
            job.RemainingCost = site.Work==1?0:job.RemainingCost-installment;
        }
        if (--site.Work==0) CompleteConstructionWork(site);
    }

    private bool CanAccelerateConstruction(CampusTitle site) =>
        site.Job?.CanAccelerate(site.Work) ?? (site.Work == 1 && site.FloodClosure is {} flood &&
            site.Start == flood.Month && GameMonth == flood.Month && flood.SiteId == InsuranceCampusId(site.Id));

    private double ConstructionAccelerationPrice(CampusTitle site) =>
        Math.Max(CR.FitoutPerArea,(site.Job?.ContractCost??0)*ConstructionPolicy.AccelerationPremiumRate);

    private void CompleteConstructionWork(CampusTitle site)
    {
        var job=site.Job;
        if (site.Job?.Salvage is >0 and var salvage) ReceiveDivisionCash(salvage,"division_sale");
        site.Job=null;
        site.FloodClosure=null;
        if (!site.StarterGarage) InspectConstruction(site);
        RestoreConstructionOccupants(site,job);
    }

    private void CancelConstructionWork(CampusTitle site)
    {
        if (site.Job is not {} job) throw new CampusPlanError("work");
        var layout = job.PreviousLayout with { LastLevel=site.Layout.LastLevel, LastSpace=site.Layout.LastSpace, LastOpening=site.Layout.LastOpening };
        site.Layout=layout;
        site.Facts=job.PreviousFacts;
        site.Assets=job.PreviousAssets;
        site.Work=0;
        site.Job=null;
        site.FloodClosure=null;
        site.Notices.RemoveAll(n=>!site.Facts.Rooms.Any(r=>r.Id==n.Space));
        RestoreConstructionOccupants(site,job);
    }
}
