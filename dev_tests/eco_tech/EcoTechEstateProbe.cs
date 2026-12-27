#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal void DebugEcoTechEstate()
    {
        var firms = _competitor.Studios.Where(s => s.IsOperating && CompetitorCompanyId(s.Name) > 0 &&
            CourtName(CompetitorCompanyId(s.Name)) == s.Name).Take(3).ToArray();
        if (firms.Length != 3) throw new InvalidOperationException("tech estate requires three active companies");
        var seller = firms[0];
        string origin = CompetitorAI.IndustryStudioId(seller);
        string customer = CompetitorAI.IndustryStudioId(firms[2]);
        int rival = CompetitorCompanyId(firms[1].Name);
        var previous = TechAvailability;
        var portfolio = _languageResearch;
        int start = GameMonth;
        const string language = "ECOESTATE";
        try
        {
            seller.MarketRecord.Bankrupt = true;
            foreach (int winner in new[] { -1, 0, rival })
            {
                GameMonth = start;
                _languageResearch = null;
                string expected = winner < 0 ? origin : winner == 0 ? ProductResearchCompany : CompetitorAI.IndustryStudioId(firms[1]);
                var save = new TechAvailabilitySave { Languages = [new(language, origin, start)], Systems = [],
                    LanguageDeployments = [new(customer, language, start)], SystemDeployments = [], OpeningEngineVersions = [],
                    LanguageCommerce = new() };
                save.LanguageCommerce.Licenses.Add(new(customer, language, origin, 200m, start + 1));
                TechAvailability = TechAvailabilityState.FromSave(save, CalendarYearAt(start), start);
                var lot = new CompetitorCourtLot { Seller = CompetitorCompanyId(seller.Name), Winner = winner,
                    Key = CourtNumber((int)EmpireKind.Compiler), Kind = CompetitorLotKind.Division,
                    Result = winner < 0 ? CompetitorLotResult.NoBid : CompetitorLotResult.Sold };
                ConveyTechEstate(lot, seller.Name);
                void Check(bool active)
                {
                    if (TechAvailability.GetLanguagePublisher(language) != expected ||
                        F11Commerce.Licenses.Single() != new FixF11LicenseReceipt(customer, language, expected, 200m, start + 1) ||
                        F11LanguageEntitled(customer, language) != active)
                        throw new InvalidOperationException($"estate winner={winner} month={GameMonth} active={active} expected={expected}");
                }
                for (int tick = 0; tick <= 1; tick++)
                {
                    GameMonth = start + tick;
                    TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
                    Check(tick == 0);
                    var json = JsonSerializer.Serialize(TechAvailability.CaptureSave());
                    TechAvailability = TechAvailabilityState.FromSave(JsonSerializer.Deserialize<TechAvailabilitySave>(json), CalendarYearAt(GameMonth), GameMonth);
                    Check(tick == 0);
                }
                Godot.GD.Print($"ECO_TECH_ESTATE winner={winner} owner={expected} valid=1 expired=0 reload=2");
            }
        }
        finally
        {
            seller.MarketRecord.Bankrupt = false;
            GameMonth = start;
            TechAvailability = previous;
            _languageResearch = portfolio;
        }
    }
}
#endif
