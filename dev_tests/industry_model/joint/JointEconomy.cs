#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class JointCareer
{
    // JointCareer.tscn -- economy 701 zh. Exercise the real opening form before InitGame.
    private async Task ProbeEconomy()
    {
        await Open("economy", openingForm: ExerciseEconomyForm);
        VerifyEconomyBudgets();
        VerifyHardwareAffordability();
        void VerifyHome(string stage)
        {
            Check(game.HomeEconomy == "JPN" && game.HomeRegion == "EA" && game.OpeningSnapshot?.Year == 2000,
                $"{stage}: expected JPN/EA/2000, got {game.HomeEconomy}/{game.HomeRegion}/{game.OpeningSnapshot?.Year}");
            Log("economy-home", new { stage, game.HomeEconomy, game.HomeRegion, game.OpeningSnapshot.Year });
        }
        VerifyHome("confirmed");
        string slot = Checkpoint("economy-jpn");
        using (var save = SaveFileIO.Read(slot))
        {
            var opening = save.RootElement.GetProperty("opening");
            Check(opening.GetProperty("Economy").GetString() == "JPN" && opening.GetProperty("Region").GetString() == "EA"
                && opening.GetProperty("Year").GetInt32() == 2000, "economy missing or changed on disk");
            Log("economy-disk", new { code = opening.GetProperty("Economy").GetString() });
        }
        await Open("economy-reload", slot);
        VerifyHome("reloaded");
    }

    private void VerifyHardwareAffordability()
    {
        // Both means equal one. Only the dispersed household distribution saturates its high tier.
        var flat = new EconomyYear { PcPower = 2, LowShare = .25, MiddleShare = .5, HighShare = .25, Low = 1, Middle = 1, High = 1 };
        var split = new EconomyYear { PcPower = 2, LowShare = .25, MiddleShare = .5, HighShare = .25, Low = .25, Middle = .75, High = 2.25 };
        double uniform = EconomyHardware.Affordability(flat, 2);
        double[] prices = [1, 2, 4, 8];
        var curve = prices.Select(p => EconomyHardware.Affordability(split, p)).ToArray();
        double[] expectedCurve = [.6875, .6875, .46875, .25];
        Check(uniform == 1 && curve.SequenceEqual(expectedCurve), "hardware tier saturation or price response changed");
        flat.PcPower = 0;
        Check(EconomyHardware.Affordability(flat, 1) == 0, "zero hardware budget produced demand");
        Log("economy-hardware-tiers", new { uniform, prices, curve });

        VerifyMarket("USA", 2000, false);
        VerifyMarket("TWN", 1986, true); // R016 blocks CHN through 1986.
        void VerifyMarket(string origin, int year, bool embargo)
        {
            const double price = 1;
            long users = 0, blocked = 0;
            double weighted = 0, unrestricted = 0;
            foreach (var destination in EconomyData.All.Where(e => e.Region == "EA"))
            {
                var row = EconomyData.Get(destination.Code, year);
                users += row.Computers;
                var route = EconomyTrade.Route(origin, destination.Code, year, "hardware");
                if (route.Blocked) { blocked += row.Computers; continue; }
                if (row.PcPower <= 0) continue;
                double divisor = Math.Max(1, price / row.PcPower);
                double Tier(double power) => Math.Clamp(power / divisor, 0, 1);
                double demand = row.Computers * (row.LowShare * Tier(row.Low) + row.MiddleShare * Tier(row.Middle)
                    + row.HighShare * Tier(row.High));
                unrestricted += demand;
                weighted += demand * route.Access;
            }
            Check(users > blocked && (blocked > 0) == embargo && weighted > 0, $"missing hardware sample {origin}/{year}");
            double expected = weighted / users;
            double actual = EconomyHardware.MarketFactor("EA", origin, year, price);
            Check(embargo ? weighted / (users - blocked) > expected + 1e-10 : unrestricted / users > expected + 1e-10,
                $"hardware sample cannot distinguish access or embargo {origin}/{year}");
            Check(Math.Abs(actual - expected) < 1e-10, $"hardware {origin}/EA/{year}: expected {expected:R}, got {actual:R}");
            Log("economy-hardware-market", new { origin, year, users, blocked, expected, actual });
        }
    }

    private void VerifyEconomyBudgets()
    {
        int passed = 0;
        foreach (string region in new[] { "NA", "EU", "EA", "EM", "AU" })
        {
            var members = EconomyData.All.Where(e => e.Region == region).ToArray();
            Check(members.Length > 0, "missing economies for " + region);
            for (int year = 1960; year <= 2030; year++)
            {
                var rows = members.Select(e => EconomyData.Get(e.Code, year)).ToArray();
                long users = rows.Sum(r => r.Computers);
                // Sum the underlying budgets directly, without calculating any regional means.
                double[] expected = [rows.Sum(r => r.Computers * r.LowShare * r.Low),
                    rows.Sum(r => r.Computers * r.MiddleShare * r.Middle),
                    rows.Sum(r => r.Computers * r.HighShare * r.High)];
                var (shares, ability) = ConsumerChoice.IncomeMix(region, year, null);
                Check(shares.Length == 3 && ability.Length == 3, $"{region}/{year}: missing income tiers");
                for (int tier = 0; tier < 3; tier++)
                {
                    double actual = users * shares[tier] * ability[tier];
                    double tolerance = 1e-10 * Math.Max(1, Math.Abs(expected[tier]));
                    Check(double.IsFinite(expected[tier]) && shares[tier] is >= 0 and <= 1 && ability[tier] >= 0 &&
                        Math.Abs(actual - expected[tier]) <= tolerance,
                        $"{region}/{year} tier {tier}: budget {actual:R}, expected {expected[tier]:R} after {passed} groups");
                }
                passed++;
            }
        }
        Log("economy-budget", new { passed, expected = 355, firstYear = 1960, lastYear = 2030 });
        Check(passed == 355, "incomplete regional budget coverage");
    }

    private async Task ExerciseEconomyForm()
    {
        ConfirmationDialog dialog = null;
        for (int i = 0; i < 300; i++)
        {
            await Frame();
            dialog = game.FindChild("CareerOpening", true, false) as ConfirmationDialog;
            if (dialog?.Visible == true) break;
        }
        Check(dialog?.Visible == true && !game.Founder.HasCreated, "opening form did not appear");
        T Field<T>(string id) where T : Control
        {
            var control = dialog.FindChild(id, true, false) as T;
            Check(control != null && control.IsVisibleInTree(), "missing opening control " + id);
            return control;
        }
        var area = Field<OptionButton>("OpeningRegion");
        var year = Field<OptionButton>("OpeningYear");
        var search = Field<LineEdit>("OpeningEconomySearch");
        var picker = Field<OptionButton>("OpeningEconomy");
        var cash = Field<LineEdit>("OpeningCapital");
        var ok = dialog.GetOkButton();
        string Code(int index) => picker.GetItemMetadata(index).AsString();
        static void Choose(OptionButton button, int index)
        {
            Check(!button.Disabled && index >= 0 && index < button.ItemCount && !button.IsItemDisabled(index),
                $"unavailable {button.Name} option {index}");
            button.Select(index);
            button.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        }
        void Search(string text)
        {
            search.Text = text;
            search.EmitSignal(LineEdit.SignalName.TextChanged, text);
        }
        void Verify(string region, string code)
        {
            int y = year.GetSelectedId();
            Check(area.Selected == Array.IndexOf(WorldOpening.RegionIds, region) && picker.Selected >= 0 &&
                Code(picker.Selected) == code && picker.Text.Contains(code) && !picker.Disabled && !ok.Disabled,
                $"query {search.Text}: expected {region}/{code}, got {area.Text}/{picker.Text}");
            Check(cash.Text == WorldOpening.For(y).Area(region).StandardCash, "stale regional cash " + code);
            var data = EconomyData.Get(code, y);
            var policy = EconomyTrade.Policy(code, y);
            void Metric(string id, string expected, double? share = null)
            {
                var value = Field<Label>("OpeningValue_" + id).Text;
                var status = Field<Label>("OpeningStatus_" + id).Text;
                Check(value == expected && status.StartsWith(code, StringComparison.Ordinal) &&
                    (!share.HasValue || status.Contains(share.Value.ToString("0.##%"))),
                    $"{code}/{y}/{id}: expected {expected}, got {value} ({status})");
            }
            Metric("Population", data.Population.ToString("N0"));
            Metric("InternetUsers", data.Internet.ToString("N0"));
            Metric("ComputerUsers", data.Computers.ToString("N0"));
            Metric("Low", data.Low.ToString("0.###"), data.LowShare);
            Metric("Middle", data.Middle.ToString("0.###"), data.MiddleShare);
            Metric("High", data.High.ToString("0.###"), data.HighShare);
            Metric("Hardware", $"{policy.Hardware:0.##}/100");
            Metric("Software", $"{policy.Software:0.##}/100");
            Log("economy-selection", new { query = search.Text, region, code, year = y, picker.ItemCount, data.Population, cash = cash.Text });
        }

        Verify("NA", "USA");
        foreach (var (region, code) in new[] { ("EU", "DEU"), ("EA", "CHN"), ("EM", "IND"), ("AU", "AUS"), ("NA", "USA") })
        {
            Choose(area, Array.IndexOf(WorldOpening.RegionIds, region));
            Check(EconomyData.Default(region) == code && search.Text == "", "bad default " + region);
            var codes = Enumerable.Range(0, picker.ItemCount).Select(Code).OrderBy(c => c);
            Check(codes.SequenceEqual(EconomyData.All.Where(e => e.Region == region).Select(e => e.Code).OrderBy(c => c)),
                "wrong regional choices " + region);
            Verify(region, code);
        }
        foreach (string code in new[] { "CHN", "JPN" })
        {
            Search(code);
            Verify("EA", code);
            Search("__no_economy__");
            Check(picker.Disabled && picker.Selected == -1 && picker.ItemCount == 0 && ok.Disabled &&
                picker.Text == Loc.UiText("未找到经济体", "No economy found") && Field<Label>("OpeningValue_Population").Text == "—",
                "no-result search retained a selection or enabled confirmation");
            Log("economy-empty", new { picker.Text, picker.ItemCount, ok.Disabled });
            Search(EconomyData.All.Single(e => e.Code == code).Name);
            Verify("EA", code);
        }
        Choose(area, Array.IndexOf(WorldOpening.RegionIds, "EU"));
        Check(search.Text == "", "region switch retained query");
        Verify("EU", "DEU");
        Search("p");
        Check(picker.ItemCount > 1 && picker.Selected == -1 && ok.Disabled, "ambiguous search selected a result");
        Choose(picker, Enumerable.Range(0, picker.ItemCount).Single(i => Code(i) == "JPN"));
        Verify("EA", "JPN");
        Search("");
        Verify("EA", "JPN");
        Choose(year, year.GetItemIndex(2000));
        Verify("EA", "JPN");
        await Frame();
        // Use the same founder fixture as Open, without pre-setting the opening or economy.
        game.Founder.HasCreated = true;
        ok.EmitSignal(BaseButton.SignalName.Pressed);
        await Frame(); await Frame();
        Check(!GodotObject.IsInstanceValid(dialog) || !dialog.Visible, "opening confirmation did not close");
    }
}
#endif
