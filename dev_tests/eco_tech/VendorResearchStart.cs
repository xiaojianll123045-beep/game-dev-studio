#if DEBUG
using System;
using System.Linq;

public partial class GameManager
{
    internal void VerifyVendorResearchStart(AIStudio studio)
    {
        string owner = CompetitorAI.IndustryStudioId(studio);
        for (int step = 0; step < 3; step++)
        {
            GameMonth++;
            TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
            PlanRivalProductResearch();
            var project = _rivalProductResearch.Active.FirstOrDefault(p => p.CompanyId == owner && p.Kind == RivalProductKind.Software);
            if (project == null) continue;
            Godot.GD.Print($"ECO_VENDOR_RESEARCH month={GameMonth} owner={owner} id={project.Id} required={project.RequiredPersonMonths}");
            return;
        }
        throw new Exception($"vendor no software project cash={RivalResearchAvailableCash(studio)} funded={EcoResearchFunded(studio)}");
    }
}
#endif
