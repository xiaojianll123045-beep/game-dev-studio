#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    internal void CheckCompetitorCompanyRegister()
    {
        static void Check(bool matches, string name)
        {
            if (!matches) throw new InvalidOperationException("Company register: " + name);
        }
        var roster = _competitor.Studios;
        Check(roster.Count > 1 && CompetitorCompanyId(RivalPlayer) == 0, "player and founding roster");
        var limits = IndustryCompetitorSpec.Section("limits");
        Check(limits.GetProperty("fullCompaniesIncludingPlayer").GetInt32() == 16 && limits.GetProperty("specialists").GetInt32() == 28, "packaged balance resource");
        Check(TargetDate(-1) == $"{CalendarYearAt(-1):0000}-12" && TargetDate(-12) == $"{CalendarYearAt(-12):0000}-01", "pre-campaign incorporation dates");
        var names = roster.Select(s => s.Name).ToArray();
        Check(names.All(name => !name.Contains("compname.", StringComparison.Ordinal)), "untranslated industry founding names");
        var baseline = names.Select(CompetitorCompanyId).ToArray();
        Check(baseline.All(id => id > 0) && baseline.Distinct().Count() == baseline.Length, "one ID per company");
        Check(CompetitorCompanyId("unknown QA company") == -1, "unknown company took a slot");
        var register = Industry.CompanyRegister;
        try {
            var initialKeys = register.Companies.ToArray();
            int[] AdmitPair(bool reverseLookup)
            {
                Industry.CompanyRegister = new IndustryCompanyRegister { Companies = initialKeys.ToList() };
                var first = new AIStudio { Name = "QA concurrent admission A" };
                var second = new AIStudio { Name = "QA concurrent admission B" };
                roster.Add(first);
                roster.Add(second);
                try {
                    CompetitorCompanyId(reverseLookup ? second.Name : first.Name);
                    return [CompetitorCompanyId(first.Name), CompetitorCompanyId(second.Name)];
                } finally {
                    roster.Remove(second);
                    roster.Remove(first);
                }
            }
            var forward = AdmitPair(false);
            Check(forward.SequenceEqual(AdmitPair(true)) && forward[0] == initialKeys.Length + 1 && forward[1] == initialKeys.Length + 2,
                "UI lookup order changed IDs or reused a historic ID");
            Industry.CompanyRegister = register;
            Check(Population.LegacyHistory.Values.All(c => CompetitorCompanyId(c.Name) == c.Id), "regional archive lost company identities");
            const string slot = "user://desktop-company-register.json";
            Check(SaveGame(slot) && LoadGame(slot), "registry save and restore");
            Check(names.Select(CompetitorCompanyId).SequenceEqual(baseline), "IDs changed on restore");
            bool rejected = false;
            try { JsonSerializer.Deserialize<IndustryCompanyRegister>("{\"Companies\":[\"same\",\"same\"]}"); }
            catch (JsonException) { rejected = true; }
            Check(rejected, "duplicate company keys accepted");
            var departing = _competitor.Studios[0];
            _competitor.Studios.RemoveAt(0);
            try {
                var newcomer = new AIStudio { Name = "New independent corporation QA" };
                _competitor.Studios.Add(newcomer);
                try {
                    int next = CompetitorCompanyId(newcomer.Name);
                    Check(next > baseline.Max() && CompetitorCompanyId(departing.Name) == baseline[0], "liquidation reused a historic ID");
                } finally { _competitor.Studios.Remove(newcomer); }
            } finally { _competitor.Studios.Insert(0, departing); }
            GD.Print($"COMPANY REGISTER PASS founding={baseline.Length} player=0 save/order/exit/admission");
        } finally { Industry.CompanyRegister = register; }
    }
}
#endif
