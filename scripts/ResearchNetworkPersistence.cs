using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InternetState Internet { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InternetEconomyState InternetMarket { get; set; }
}

public partial class GameManager
{
    // Commands work on a copy. This view can never mutate the campaign's network.
    internal InternetState InternetWorld => Industry.Internet == null ? null : InternetEvolution.Normalize(Industry.Internet);
    internal InternetEconomyState InternetMarket => Industry.InternetMarket == null ? null : CopyInternetMarket(Industry.InternetMarket);
    private static readonly ConditionalWeakTable<object, object> InternetRevisions = new();
    private static object InternetToken(object state) => state == null ? null : InternetRevisions.GetValue(state, static _ => new object());
    internal (object World, object Market) InternetRevision => (InternetToken(Industry.Internet), InternetToken(Industry.InternetMarket));

    internal bool CanEditInternet => HasIndustryCampaign && HasStudioClock && !TerminalDefault &&
        !ModDecisionReadOnly && !IndustryKernelHalted && !_closingMonth && !_savingGame &&
        !_careerQuitting && !_careerDeleteInProgress && Industry.Internet != null &&
        (!GlobalSettings.MultiplayerCareerSaves || OfficeBoundary && !OfficeNeedsSave);

    private void InitializeInternetOpening()
    {
        Industry.Internet = InternetEvolution.Normalize(InternetPolicy.CreateOpening(_calendar.StartYear));
        Industry.InternetMarket = new InternetEconomyState();
    }

    private static void RestoreInternetState(JsonElement root, SavedStudioClock clock, CareerOpening opening, IndustryCampaignData state)
    {
        if (!clock.Calendar.IsIndustry) return;
        int lastClosed = clock.Month - 1;
        bool savedInternet = root.TryGetProperty("industryCampaign", out var campaign) &&
            campaign.TryGetProperty(nameof(IndustryCampaignData.Internet), out _);
        bool savedMarket = campaign.ValueKind == JsonValueKind.Object &&
            campaign.TryGetProperty(nameof(IndustryCampaignData.InternetMarket), out _);
        if (!savedInternet && !savedMarket)
        {
            // Old slots may have an explicit founding calendar even without a WorldOpening DTO.
            // Without either founding record, start with prospective actors and no historic plant.
            var header = root.TryGetProperty("meta", out var meta) ? meta : root;
            int openingYear = opening?.Year ?? (header.TryGetProperty("CampaignStartYear", out _) ? clock.Calendar.StartYear : 0);
            state.Internet = InternetPolicy.CreateOpening(openingYear, lastClosed);
            state.InternetMarket = new() { LastMonth = lastClosed };
        }
        else if (!savedInternet || !savedMarket || state.Internet == null || state.InternetMarket == null)
            throw new JsonException("Incomplete internet campaign state");

        if (!InternetEvolution.ValidateSaved(state.Internet) || state.Internet.LastMonthIndex > lastClosed ||
            state.Internet.LastMonthIndex != state.InternetMarket.LastMonth)
            throw new JsonException("Invalid internet campaign watermark or topology");
        state.Internet = InternetEvolution.Normalize(state.Internet);
        InternetEconomy.Normalize(state.InternetMarket, lastClosed);
        state.InternetMarket = CopyInternetMarket(state.InternetMarket);
    }

    private static InternetEconomyState CopyInternetMarket(InternetEconomyState state) => new()
    {
        LastMonth = state.LastMonth,
        LastSnapshot = state.LastSnapshot,
        PricePlans = state.PricePlans.OrderBy(plan => plan.ProviderId, StringComparer.Ordinal)
            .ThenBy(plan => plan.RegionId, StringComparer.Ordinal).ToList(),
    };

    // Capture this before research and production release their teams. Only uncommitted
    // delivery hours may be spent on Internet work.
    private double InternetAvailableEngineers(bool settled = false)
    {
        int month = settled ? GameMonth - 1 : GameMonth;
        int days = _calendar.MonthLength(month);
        var activeProductCrews = ProductCrewDemands().Select(demand => demand.Id).ToHashSet(StringComparer.Ordinal);
        bool softwareDeveloping = _software.Current is { LaunchDay: 0 } software &&
            (software.Progress < 100 || software.Focus != 0);
        double total = 0;
        foreach (var person in _empMgr.Employees)
        {
            var team = _teamMgr.TeamOf(person);
            if (!CanJoinProductCrew(person) || !settled && _teamMgr.IsOnTeamVacation(person) ||
                person.Talent.Ability(TalentAbility.Network).Level <= 0 && person.Talent.Ability(TalentAbility.Protocols).Level <= 0) continue;
            var assignment = ProductAssignment(person);
            if (assignment != null && activeProductCrews.Contains(assignment) ||
                softwareDeveloping && InSoftwareProductionCrew(person)) continue;

            double availability = IndustryPlanningShare(person);
            if (settled)
            {
                int absences = (team?.VacationDaysThisMonth ?? 0) + person.PersonalLeaveWorkdays + person.SickWorkdaysThisMonth;
                availability *= Math.Clamp(1 - absences / (double)days, 0, 1);
            }
            // Software work already delivered still occupies those hours after its crew is released.
            total += Math.Max(0, availability - SoftwareTimeAlreadyUsed(person.Id, month, days));
        }
        return total;
    }

    internal InternetMonthInput InternetInputs() => MakeInternetInput(GameMonth, InternetAvailableEngineers(), InternetRegionInputs(GameMonth - 1));

    private InternetMonthInput MakeInternetInput(int month, double engineers, IReadOnlyList<InternetRegionInput> regions)
    {
        var previous = Industry.InternetMarket?.LastSnapshot;
        var unserved = regions.ToDictionary(r => r.RegionId, r => Math.Max(0,
            Math.Min(r.AddressableAccounts, r.InstalledDevices) - (previous?.FindRegion(r.RegionId)?.ConnectedAccounts ?? 0)), StringComparer.Ordinal);
        var capabilities = InternetCapability.None;
        foreach (var capability in Enum.GetValues<InternetCapability>())
            if (InternetPolicy.TechnologyId(capability) is { } tech && CanDeployAppliedTechnology(tech, month)) capabilities |= capability;
        var observed = previous != null && previous.Month < month ? previous : null;
        return new(month, capabilities, engineers, InternetSpendingCash(), unserved, observed?.ProviderNetByOwner())
        {
            PreviousNetwork = observed?.Network
        };
    }

    private decimal InternetSpendingCash() => _res.ResearchSpendableCash(StudioDue);

    internal bool TryInternetOrder(InternetOrder order, out InternetQuote quote)
    {
        quote = new(InternetBlock.InvalidOrder);
        if (!CanEditInternet || !InternetEvolution.TryQueue(Industry.Internet, order, InternetInputs(), out var next, out quote)) return false;
        if (CommitInternetEdit(() => Industry.Internet = InternetEvolution.Normalize(next))) return true;
        quote = new(InternetBlock.InvalidOrder);
        return false;
    }

    internal bool TryEditInternetMarket(Func<InternetEconomyState, bool> edit)
    {
        if (!CanEditInternet || edit == null) return false;
        var next = CopyInternetMarket(Industry.InternetMarket);
        return edit(next) && CommitInternetEdit(() => Industry.InternetMarket = CopyInternetMarket(next));
    }

    private bool CommitInternetEdit(Action apply)
    {
        if (!GlobalSettings.MultiplayerCareerSaves)
        {
            apply();
            return true;
        }
        // The host must durably checkpoint the resulting revision before it is accepted.
        var undo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            apply();
            if (CheckpointOffice()) return true;
            undo.Restore();
            return false;
        }
        catch
        {
            undo.Restore();
            throw;
        }
        finally { undo.Release(); }
    }

    private void CloseInternetMonth(double engineers)
    {
        if (!HasIndustryCampaign || Industry.Internet == null || _gameOver) return;
        int month = GameMonth - 1;
        var before = Industry.Internet;
        if (month <= before.LastMonthIndex) return;
        // Unobserved engine gaps carry state forward without work, historical injection or postings.
        if (before.LastMonthIndex < month - 1)
        {
            before = InternetEvolution.Normalize(before);
            before.LastMonthIndex = month - 1;
        }
        var regions = InternetRegionInputs(month);
        var input = MakeInternetInput(month, engineers, regions);
        var market = CopyInternetMarket(Industry.InternetMarket);
        InternetEconomyMonth ClearRetail(InternetState physical, decimal spendable)
        {
            var actors = physical.Actors.ToDictionary(actor => actor.Id, actor => actor.Cash, StringComparer.Ordinal);
            bool CanOperate(string owner, decimal loss) => owner == InternetPolicy.PlayerId
                ? _res.Money >= 0 && loss <= spendable
                : actors.TryGetValue(owner, out var cash) && loss <= cash;
            if (!InternetEconomy.Close(market, month, regions, InternetEvolution.GetAccessOffers(physical), _ => true, CanOperate, physical, InternetContentInputs(month),
                region => HouseholdAvailableCents(region, GameMonth, HouseholdUse.Services)))
                throw new InvalidOperationException("Internet market close disagrees with the infrastructure watermark");
            return market.LastSnapshot;
        }
        var result = InternetEvolution.Advance(before, input, ClearRetail);
        var next = result.State;
        // Only the accepted retail snapshot is a bill. Trial provider allocations never debit households.
        foreach (var row in market.LastSnapshot.Providers)
        {
            ChargeHousehold(row.RegionId, GameMonth, HouseholdUse.Services, $"internet:{month}:{row.ProviderId}",
                checked((long)(row.Revenue * 100m)));
            ObserveHouseholdDenial(row.RegionId, GameMonth, HouseholdUse.Services, $"internet:{month}:{row.ProviderId}",
                row.BudgetRefused, row.MonthlyPrice * 100);
        }
        PostInternetCash(-result.PlayerCapex, "corporate_investment", "internet.cash.infrastructure_capex");
        PostInternetAccess(market.LastSnapshot);
        PostInternetCash(-result.PlayerInfrastructureOpex, "server", "internet.cash.infrastructure_opex");
        Industry.Internet = next;
        Industry.InternetMarket = market;
    }

    private bool PostInternetAccess(InternetEconomyMonth snapshot)
    {
        var providers = snapshot.Providers.Where(row => row.OwnerId == InternetPolicy.PlayerId).ToArray();
        // The regional close commits gross receipts and costs together. AI cash is credited from
        // the resulting snapshot once, at the following core close, using the network actors' books.
        foreach (var row in providers) PostInternetCash(row.Revenue, "server_hosting", "internet.cash.access_revenue");
        foreach (var row in providers) PostInternetCash(-row.OperatingCost, "server", "internet.cash.access_opex");
        return true;
    }

    private void PostInternetCash(decimal amount, string category, string reason)
    {
        if (!_res.PostExactCorporateCash(amount, category, reason, operatingIncome: amount > 0))
            throw new InvalidOperationException("Internet posting did not match the committed quote");
        if (amount < 0 && category == "corporate_investment") _res.MonthlyCapitalOutflow -= (float)amount;
    }

    private void TransferInternetAtAcquisition(string successorOwner)
    {
        if (Industry.Internet != null)
            Industry.Internet = InternetEvolution.Normalize(InternetEvolution.RetirePlayerAssets(Industry.Internet, successorOwner));
    }

    private void AddPublishedOfficeInternet(Dictionary<string, JsonElement> sections)
    {
        if (Industry.Internet is not { } world) return;
        var status = InternetEvolution.GetStatus(world);
        sections.Add("internet", JsonSerializer.SerializeToElement(new
        {
            Month = world.LastMonthIndex,
            status.OpenStandardPublished, status.OpenProtocolProgress, status.IndependentImplementations,
            status.InterconnectedNetworks, status.InterconnectedRegions, status.WebStandardReady,
            status.WebServices, status.CommercialInternetOffers, status.ProprietaryOffers,
            Networks = world.Networks.Select(node => new { node.Id, node.OwnerId, node.RegionId, node.Active,
                node.RouterMbps, node.Kind, node.OpenImplementation, node.AccessLines, node.AccessSuspended, node.WebService, node.RetailLineMbps }),
            Links = world.Links.Select(link => new { link.Id, link.A, link.B, link.Mbps, link.Active }),
            Access = Industry.InternetMarket?.LastSnapshot?.Regions.Select(r => new { r.RegionId,
                r.InternetAccounts, r.WebAccounts, r.ConnectedAccounts, r.ServiceableAccounts }),
            Experience = Industry.InternetMarket?.LastSnapshot?.Network is { } network ? new {
                Providers = network.Providers.Select(p => new { p.ProviderId, p.RegionId, p.Kind, p.RoundTripMilliseconds, p.Bottleneck, p.InteractiveQuality, p.DownloadQuality, p.CacheHitShare }),
                Routes = network.Routes.Select(route => new { route.LinkId, route.Kind, route.CapacityMbps, route.LoadMbps })
            } : null,
        }));
    }
}
