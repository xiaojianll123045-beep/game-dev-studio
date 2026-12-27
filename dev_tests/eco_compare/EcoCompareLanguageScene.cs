#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class GameManager
{
    internal async Task EcoCompareLanguageScene()
    {
        static void Check(bool valid, string step)
        {
            if (!valid) throw new InvalidOperationException("Translation comparison: " + step);
        }
        void Press(string id)
        {
            var host = _executiveWindow.FindChild("EcoCompare", true, false);
            var button = host.FindChild(id, true, false) as Button;
            Check(button != null && !button.Disabled && button.IsVisibleInTree(), id);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        _devMgr.CompletedProjects.Add(new() { Name = "Prior release", IsReleased = true });
        var game = new GameProject { Name = "Common manuscript", Genre = GameGenre.RPG, Scale = .1f,
            Platform = Platform.PC, Phase = DevPhase.Developing, EstimatedMonths = 12, SuggestedPrice = 12 };
        _devMgr.Projects.Add(game);
        int start = GameMonth, deadline = start + 12;
        string region = "NA";
        var candidate = Recruitment.AddReleased(new TalentApplicant(0, "Translator", TalentMarketDomain.Languages,
            3, 20, 0, start, start, TalentSource.Released) { Region = region,
            Career = CareerExperience.Empty with { OriginRegion = region } }, start);
        string code = GameLocalizationLanguages(region).First();
        var employee = new Employee { Name = "Interpreter" };
        employee.Hr.Career = CareerExperience.Empty with { OriginRegion = region, History = [new("HQ", HomeRegion, 0)] };
        var team = new Team { Name = "Existing interpreter", Members = [employee] };
        _teamMgr.Teams.Add(team); _empMgr.Employees.Add(employee);
        var vendor = F17CommissionVendors(CommissionService.Localization).First(s => F17VendorBookings(s.Name) == 0);
        int vendorIndex = Array.IndexOf(CommissionMarketProviders().ToArray(), vendor.Name);
        Check(vendorIndex >= 0 && F17VendorCapacity(vendor) > 0, "vendor availability");
        var f = _compareFilters;
        f.Tab = "translation"; f.Region = region; f.Language = code; f.Project = game.DesktopId;
        f.Benefits = 25; f.Qa = true; f.Voice = f.Overflow = f.Recruit = false; f.VendorPage = vendorIndex / 6;
        ShowExecutiveDesk(9);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        float before = _res.Money;
        int count = _empMgr.Employees.Count;
        var baseline = PreviewGameLocalization(game, new(region, code));
        GD.Print($"COMPARE_LANGUAGE_START month={start} deadline={deadline} target={code} words={baseline.Words} vendor={vendor.Name} cash={before} free={_roomMgr.FreeWorkstations}");
        Check(baseline.Words > 0 && Recruitment.LastClose < start && _roomMgr.FreeWorkstations > 0, "initial state");
        foreach (string route in new[] { "internal", "vendor", "hire" }) {
            Check(_res.Money == before && GameMonth == start && game.Commissions.Count == 0 &&
                _empMgr.Employees.Count == count && F17VendorBookings(vendor.Name) == 0, "baseline " + route);
            var undo = IndustryKernelMonthUndo.Begin(this);
            try {
                Press("Compare_translation");
                Team assigned = team;
                if (route == "hire") {
                    Press("Recruit");
                    var bids = EcoHireQuotes(null, TalentMarketDomain.Languages, 25)
                        .Where(x => ServiceLanguages(EcoHireApplicant(x.ApplicantId)).Contains(code)).ToArray();
                    int index = Array.FindIndex(bids, x => x.ApplicantId == candidate.Id);
                    Check(index >= 0, "candidate");
                    var bid = bids[index];
                    Press("Hire" + index); Press("Confirm");
                    Check(before - _res.Money == bid.Fees, "posting fee");
                    Recruitment.CloseOffers(GameMonth, nextWorkday: true);
                    GameMonth++; StartTalentMarketHires();
                    var hire = _empMgr.Employees.Single(x => x.Hr.MarketPersonId == candidate.Id);
                    Check(before - _res.Money == bid.Fees + bid.Benefits, "joining bonus");
                    GD.Print($"COMPARE_LANGUAGE_HIRE month={GameMonth} fee={bid.Fees} bonus={bid.Benefits} salary={bid.Salary} debit={before - _res.Money}");
                    assigned = _teamMgr.CreateTeam("New translator", [hire]);
                    Press("Recruit");
                }
                var crews = _teamMgr.Teams.Where(t => t.Members.Any(e => ServiceLanguages(e).Contains(code))).ToArray();
                int choice = route == "vendor" ? crews.Length + 1 + vendorIndex % 6 : Array.IndexOf(crews, assigned);
                TranslationOwner owner = route == "vendor" ? new(Vendor: vendor.Name) : new(TeamId: assigned.DesktopId);
                var quote = PreviewGameLocalization(game, new(region, code) { Owner = owner });
                Check(quote.CanOrder && quote.Words == baseline.Words && choice >= 0, route + " quote " + quote.DisabledReason);
                float cash = _res.Money;
                Press("Translate" + choice); Press("Confirm");
                var order = game.Commissions.Single();
                float debit = cash - _res.Money;
                Check(order.Localization.Scope.Owner == owner && debit == quote.Fee, route + " debit or owner");
                while (!order.Delivered && !order.F17Failed && GameMonth < deadline) {
                    GameMonth++; EcoAllocateTranslationHours(WorkMonthDays); SettleCommissionOrders();
                }
                GD.Print($"COMPARE_LANGUAGE_RESULT route={route} start={start} signed={order.Signed} deadline={deadline} words={quote.Words} target={code} quote={quote.Fee} debit={debit} allDebits={before - _res.Money} staffCost={quote.StaffCost} hours={order.Localization.CompletedHours}/{quote.StaffHours} scheduled={quote.Scheduled} received={order.Received} escrow={order.F17Escrow} failed={order.F17Failed}");
                Check(order.Delivered && !order.F17Failed && order.F17Escrow == 0 && order.Localization.CompletedHours == quote.StaffHours, route + " delivery");
            } finally { undo.Restore(); undo.Release(); }
        }
        GD.Print("COMPARE_LANGUAGE_PASS routes=3");
    }
}
#endif
