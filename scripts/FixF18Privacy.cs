using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public enum FixF18DataService { Game, Store, OperatingSystem, Cloud, B05HostedSoftware }
public sealed record FixF18DataPolicy(bool Minimize, bool RegionalHosting);
public sealed record FixF18PrivacyReceipt(int Month, int Accounts, long Governance, long Notice, long Remediation, bool Breach);

public sealed class FixF18PrivacyBook
{
    public Dictionary<FixF18DataService, FixF18DataPolicy> Policies { get; set; } = new();
    public Dictionary<FixF18DataService, FixF18PrivacyReceipt> Receipts { get; set; } = new();
    public int LastMonth { get; set; } = -1;
}

internal static partial class FixF18Rules
{
    internal sealed record RegionPrivacy(int GovernanceYear, int NoticeYear, int StrictYear);
    internal sealed record PrivacyBalance(Dictionary<string, RegionPrivacy> Regions, double MinimalRetention, double RegionalRisk,
        double AccountsScale, double MaximumScale, double CloudWeight, double GovernancePerAccount, double MinimizePerAccount,
        double RegionalHostingPerAccount, double NoticePerAccount, double RemediationPerAccount, int NoticeMinimum, int RemediationMinimum);
    private static readonly Lazy<PrivacyBalance> PrivacySettings = new(() => JsonSerializer.Deserialize<PrivacyBalance>(
        FileAccess.GetFileAsString("res://data/fix_f18_privacy.json")));
    internal static PrivacyBalance Privacy => PrivacySettings.Value;

    internal sealed record Exposure(FixF18DataService Service, string Host, IReadOnlyDictionary<string, double> ByRegion);
    internal sealed record PrivacyQuote(int Accounts, double RiskWeight, long Governance, long Notice, long Remediation);

    internal static PrivacyQuote QuotePrivacy(Exposure exposure, FixF18DataPolicy policy, int year)
    {
        double count = 0, risk = 0, governance = 0, notification = 0, remediation = 0;
        foreach (var (region, accounts) in exposure.ByRegion)
        {
            if (accounts <= 0) continue;
            bool crossBorder = !policy.RegionalHosting && region != exposure.Host;
            double held = accounts * (policy.Minimize ? Privacy.MinimalRetention : 1);
            double jurisdictionCost = 1;
            if (Privacy.Regions.TryGetValue(region, out var law))
            {
                if (year >= law.StrictYear) jurisdictionCost = crossBorder ? 2 : 1.5;
                if (year >= law.GovernanceYear) governance += held * Privacy.GovernancePerAccount * jurisdictionCost;
                if (year >= law.NoticeYear) notification += Math.Max(Privacy.NoticeMinimum, accounts * Privacy.NoticePerAccount) * jurisdictionCost;
            }
            if (policy.Minimize) governance += accounts * Privacy.MinimizePerAccount;
            if (policy.RegionalHosting && region != exposure.Host) governance += accounts * Privacy.RegionalHostingPerAccount;
            count += accounts;
            risk += held * (policy.RegionalHosting ? Privacy.RegionalRisk : 1);
            remediation += held * Privacy.RemediationPerAccount * jurisdictionCost;
        }
        if (exposure.Service == FixF18DataService.Cloud) risk *= Privacy.CloudWeight;
        return new((int)Math.Clamp(Math.Ceiling(count), 0, int.MaxValue), risk, (long)Math.Ceiling(governance),
            (long)Math.Ceiling(notification), count > 0 ? (long)Math.Ceiling(Math.Max(Privacy.RemediationMinimum, remediation)) : 0);
    }

    internal static double BreachChance(double securityRisk, double exposure) => exposure <= 0 ? 0 :
        Math.Clamp(securityRisk * Math.Min(Privacy.MaximumScale, 1 + Math.Log(1 + exposure / Privacy.AccountsScale)), 0, 1);

    internal static FixF18PrivacyReceipt SettlePrivacy(FixF18PrivacyBook book, Exposure exposure, int year, int month,
        double securityRisk, double draw)
    {
        var policy = book.Policies.GetValueOrDefault(exposure.Service) ?? new(false, false);
        var quote = QuotePrivacy(exposure, policy, year);
        bool breach = quote.Accounts > 0 && book.Receipts.GetValueOrDefault(exposure.Service) is { Accounts: > 0 } prior &&
            prior.Month == month - 1 && draw < BreachChance(securityRisk, quote.RiskWeight);
        var receipt = new FixF18PrivacyReceipt(month, quote.Accounts, quote.Governance, breach ? quote.Notice : 0,
            breach ? quote.Remediation : 0, breach);
        book.Receipts[exposure.Service] = receipt;
        return receipt;
    }
}

public sealed partial class EmpireState
{
    public FixF18PrivacyBook F18Privacy { get; set; } = new();

    private void CloseF18Privacy(EmpireFrame f, ref double costs)
    {
        if (Services.GameManager is not { } game || !GodotObject.IsInstanceValid(game) ||
            !game.F18OwnsPrivacyLedger(this, f.Month) ||
            F18Privacy.LastMonth >= f.Month) return;
        F18Privacy.LastMonth = f.Month;
        double security = f.SecureKernel ? .002 : SoftwareEffect(.015, .002, SoftwareHookGrade(f.Rules, "security"));
        bool breach = false;
        foreach (var exposure in game.F18PrivacyExposure(this))
        {
            var r = FixF18Rules.SettlePrivacy(F18Privacy, exposure, f.Year, f.Month, security,
                Draw(f.Seed, f.Month, 82 + (int)exposure.Service * 100));
            costs += r.Governance + r.Notice + r.Remediation;
            Arrears += r.Governance + r.Notice + r.Remediation;
            breach |= r.Breach;
        }
        if (!breach) return;
        SecurityIncident = f.Month;
        StandingDelta -= Has(EmpireKind.Legal) ? 2 : 5;
        LockIn = Math.Max(0, LockIn - .05);
        Note(f.Month, EmpireSeverity.Brief, "breach");
    }
}

public partial class GameManager
{
    internal bool F18OwnsPrivacyLedger(EmpireState state, int month) => HasIndustryCampaign && GameMonth == month && ReferenceEquals(Industry.Empire, state);
    internal IEnumerable<FixF18Rules.Exposure> F18PrivacyExposure(EmpireState state)
    {
        var hostedByRegion = new Dictionary<string, double>();
        foreach (var game in _devMgr.CompletedProjects.Where(g => g.OnlineServices && g.IsReleased && !IndustryServiceLifeGameEnded(g.DesktopId)))
        {
            var contract = ServiceContract("game", game.DesktopId);
            var progress = _liveOpsSys?.F18LastActivePlayers(game) ?? 0;
            double held = Math.Max(contract is { Ended: < 0 } ? contract.Remaining : 0,
                progress > 0 ? progress : _serverMgr.ClosedConnections(game));
            if (held <= 0) continue;
            FixF18Rules.B09DistributeAccounts(hostedByRegion, held, FixF18Rules.B09GameRegions(game, HomeRegion));
        }
        yield return new(FixF18DataService.Game, HomeRegion, hostedByRegion);

        yield return FixF18Rules.B09StoreExposure(HomeRegion, Distribution.Platform == "closed", Distribution.Accounts,
            B09OpenStoreRegions(null, Distribution, HomeRegion, _devMgr.CompletedProjects));

        double embedded = Hardware.Products.Where(p => p.ShippedUnits > 0 && OsProduct.EmbeddedRevisions.ContainsKey(p.Id)).Sum(p => (double)p.ShippedUnits);
        double os = OsProduct.Release?.Month <= GameMonth ? Math.Max(embedded, Math.Max(OsProduct.LicensedBase, OsProduct.ServiceBase)) : 0;
        yield return B09OsExposure(PlayerTechCompany, HomeRegion, os);
        yield return FixF18Rules.B09CloudExposure(HomeRegion, state.CloudRegion, state.CloudClients, CommerceTrial("cloud")?.Customers ?? 0);
        yield return B05SoftwarePrivacy.B05Exposure(_software.Library, HomeRegion, GameMonth);
    }

    internal sealed record PrivacyPreview(FixF18DataService Service, FixF18DataPolicy Policy, int Month,
        FixF18Rules.PrivacyQuote Effect, string Reason);

    internal PrivacyPreview PreviewPrivacy(FixF18DataService service, FixF18DataPolicy policy)
    {
        var exposure = HasIndustryCampaign && policy != null ? F18PrivacyExposure(Empire).FirstOrDefault(x => x.Service == service) : null;
        var quote = exposure == null ? null : FixF18Rules.QuotePrivacy(exposure, policy, IndustryYear);
        return new(service, policy, GameMonth, quote, quote is { Accounts: > 0 } ? null : Loc.Tr("fix.f18.unavailable"));
    }

    internal bool ApplyPrivacy(PrivacyPreview preview)
    {
        if (preview == null || preview.Reason != null || preview != PreviewPrivacy(preview.Service, preview.Policy)) return false;
        Empire.F18Privacy.Policies[preview.Service] = preview.Policy;
        return true;
    }
}
