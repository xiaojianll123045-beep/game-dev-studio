using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed record CatalogueLicense(string Right, int Signed, int MonthlyRoyalty, int PaidThrough, bool AutoRenew = true, bool RenewalFirstMonth = false)
{
    public const int Term = 12;
    internal int Expires => Signed + Term;
    internal int LastBill => Expires - (RenewalFirstMonth ? 1 : 0);
}

public partial class GameProject
{
    public List<CatalogueLicense> CatalogueLicenses { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ExchangeFamilyId { get; set; }
}

public partial class GameManager
{
    private static readonly string[] CatalogueRights = ["port", "adaptation", "merch"];
    private const string CataloguePrefix = "industry.catalogue.";

    // An explicit predecessor wins, including when the wizard names a formerly unnamed IP.
    // Independent originals retain separate rights even when their display names match.
    private static GameProject CatalogueOrigin(GameProject p)
    {
        if (p.BaseProject == null) return p;
        var seen = new HashSet<GameProject>();
        while (p.BaseProject is {} parent && seen.Add(p)) p = parent;
        return p;
    }

    internal static string CatalogueFamily(GameProject p)
    {
        var origin = CatalogueOrigin(p);
        return ExchangeSeries(origin) is int id ? "exchange/" + id : "work/" + origin.DesktopId;
    }

    private IEnumerable<GameProject> CatalogueWorks() => _devMgr.Projects.Concat(_devMgr.CompletedProjects).DistinctBy(p => p.DesktopId);

    private static bool OwnCatalogueTitle(GameProject p)
    {
        if (p?.IsReleased != true || !GameDevManager.UsesFullProduction(p)) return false;
        return ExchangeSeries(CatalogueOrigin(p)) == null;
    }

    private string CatalogueLicenseRestriction(GameProject source, GameProject[] family)
    {
        if (!family.Contains(source) || !OwnCatalogueTitle(source)) return CataloguePrefix + "own";
        if (family.Any(p => FranchiseHoldsWork(p.PlatformCatalogId))) return CataloguePrefix + "managed";
        if (!family.Any(p => OwnCatalogueTitle(p) && (p.ReleaseReviewScore >= 80 || !string.IsNullOrWhiteSpace(p.IPName))))
            return CataloguePrefix + "recognition";
        if (family.Any(p => !p.IsReleased && !p.IsCancelledAfterProto)) return CataloguePrefix + "in_production";
        int latest = family.Where(p => p.IsReleased).Max(p => GameDevManager.IsMarketEdition(p) || p.DesktopLaunchDay <= 0
            ? p.OriginalReleaseMonth : Math.Max(p.OriginalReleaseMonth, PostingMonth(p.DesktopLaunchDay)));
        return GameMonth - latest < 12 ? CataloguePrefix + "rest" : null;
    }

    private static void ValidateCatalogueProject(GameProject p, int month)
    {
        if (p.PostRelease == PostReleaseType.GameOfTheYear || p.IncludedContent != null)
        {
            var items = p.IncludedContent;
            if (p.PostRelease != PostReleaseType.GameOfTheYear || items is not { Length: > 0 } ||
                items.Any(i => i == null || string.IsNullOrWhiteSpace(i.ProjectId) || i.Kind is not (PostReleaseType.BugFixPatch
                    or PostReleaseType.ContentUpdate or PostReleaseType.SkinDLC or PostReleaseType.Expansion or PostReleaseType.ModKit)) ||
                items.DistinctBy(i => i.ProjectId).Count() != items.Length || p.PriceModel != PriceModel.BuyToPlay || !ProductPricing.Valid(p.SuggestedPrice))
                throw new System.Text.Json.JsonException("Invalid annual edition contents or price");
        }
        if (p.CatalogueLicenses is not {} deals) return;
        if (!OwnCatalogueTitle(p) || deals.Count > CatalogueRights.Length || deals.Any(l => l == null || !CatalogueRights.Contains(l.Right) ||
            l.MonthlyRoyalty is < 1 or > 25_000 || l.Signed < 0 || l.Signed > int.MaxValue - CatalogueLicense.Term ||
            l.PaidThrough < l.Signed || l.PaidThrough > Math.Min(l.LastBill, month)) || deals.DistinctBy(l => l.Right).Count() != deals.Count)
            throw new System.Text.Json.JsonException("Invalid catalogue license terms or settlement date");
    }

    private static int CatalogueRoyalty(GameProject source, string right)
    {
        double demand = Math.Clamp(source.Sales * .02 + source.ReleaseReviewScore * 10, 1, 25_000);
        return (int)Math.Max(1, Math.Round(demand * (right == "port" ? 1 : right == "adaptation" ? .8 : .5)));
    }

    private bool Outstanding(CatalogueLicense license) => GameMonth < license.Expires || license.PaidThrough < license.LastBill;

    internal bool SignCatalogueLicense(GameProject source, string right)
    {
        if (!OwnCatalogueTitle(source) || !CatalogueRights.Contains(right)) return false;
        string key = CatalogueFamily(source);
        var family = CatalogueWorks().Where(p => CatalogueFamily(p) == key).ToArray();
        if (CatalogueLicenseRestriction(source, family) != null || family.Any(p => p.CatalogueLicenses?.Any(l => l.Right == right && Outstanding(l)) == true)) return false;
        var signed = new CatalogueLicense(right, GameMonth, CatalogueRoyalty(source, right), GameMonth);
        source.CatalogueLicenses ??= new();
        source.CatalogueLicenses.RemoveAll(l => l.Right == right);
        source.CatalogueLicenses.Add(signed);
        return true;
    }

    private void SettleCatalogueLicenses()
    {
        CloseIndustryDistribution();
        foreach (var p in _devMgr.Projects.Concat(_devMgr.CompletedProjects).Where(p => p.CatalogueLicenses?.Count > 0).DistinctBy(p => p.DesktopId))
        {
            for (int i = 0; i < p.CatalogueLicenses.Count; i++)
            {
                var license = p.CatalogueLicenses[i];
                int due = Math.Min(GameMonth, license.LastBill);
                if (due > license.PaidThrough) {
                    _res.EarnMoney((due - license.PaidThrough) * license.MonthlyRoyalty, "publishing_royalty", p.Name, CataloguePrefix + license.Right);
                    license = license with { PaidThrough = due };
                    p.CatalogueLicenses[i] = license;
                }
                if (license.AutoRenew && GameMonth >= license.LastBill && CatalogueLicenseRestriction(p,
                    CatalogueWorks().Where(work => CatalogueFamily(work) == CatalogueFamily(p)).ToArray()) == null)
                {
                    int royalty = CatalogueRoyalty(p, license.Right);
                    // A saved term with its first month prepaid ends one billing month earlier.
                    if (license.RenewalFirstMonth && GameMonth == license.Expires)
                    {
                        _res.EarnMoney(royalty, "publishing_royalty", p.Name, CataloguePrefix + license.Right);
                        p.CatalogueLicenses[i] = new(license.Right, license.LastBill, royalty, GameMonth);
                    }
                    else
                        p.CatalogueLicenses[i] = new(license.Right, GameMonth, royalty, GameMonth);
                }
            }
        }
    }

    internal void AddCatalogueLicenses(Container parent, GameProject source)
    {
        AddIndustryDistributionEntry(parent);
        if (!OwnCatalogueTitle(source)) return;
        var card = WorkspaceUi.Card(parent);
        var offers = WorkspaceUi.Stack(); card.AddChild(offers);
        (int Month, int Language, string Reason, CatalogueLicense[] Active) ReadOffers()
        {
            string key = CatalogueFamily(source);
            var family = CatalogueWorks().Where(p => CatalogueFamily(p) == key).ToArray();
            var active = family.SelectMany(p => p.CatalogueLicenses ?? Enumerable.Empty<CatalogueLicense>())
                .Where(Outstanding).OrderBy(l => l.Right, StringComparer.Ordinal).ToArray();
            return (GameMonth, Loc.CurrentLang, CatalogueLicenseRestriction(source, family), active);
        }
        var shown = ReadOffers();
        void Draw()
        {
            WorkspaceUi.Clear(offers);
            WorkspaceUi.Heading(offers, Loc.Tr(CataloguePrefix + "license"));
            if (shown.Reason != null) offers.AddChild(WorkspaceUi.Text(Loc.Tr(shown.Reason), 13, WorkspaceUi.Muted));
            foreach (var right in CatalogueRights)
            {
                string title = Loc.Tr(CataloguePrefix + right);
                var active = shown.Active.FirstOrDefault(l => l.Right == right);
                if (active != null) {
                    offers.AddChild(WorkspaceUi.Text(Loc.TrF(CataloguePrefix + "active", title, active.MonthlyRoyalty, Math.Max(0, active.Expires - shown.Month))));
                    AddContractAutoRenew(offers, active.AutoRenew, enabled => {
                        var owner = CatalogueWorks().FirstOrDefault(p => p.CatalogueLicenses?.Contains(active) == true);
                        if (owner != null) owner.CatalogueLicenses[owner.CatalogueLicenses.IndexOf(active)] = active with { AutoRenew = enabled };
                        Refresh();
                    });
                }
                else if (shown.Reason == null)
                {
                    var sign = WorkspaceUi.ActionButton(Loc.TrF(CataloguePrefix + "offer", title, CatalogueRoyalty(source, right), CatalogueLicense.Term),
                        () => { SignCatalogueLicense(source, right); Refresh(); });
                    sign.Name = "License_" + right;
                    sign.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    offers.AddChild(sign);
                }
            }
        }
        void Refresh()
        {
            var current = ReadOffers();
            if (shown.Month == current.Month && shown.Language == current.Language && shown.Reason == current.Reason &&
                shown.Active.SequenceEqual(current.Active)) return;
            shown = current;
            Draw();
        }
        Draw();
        var tick = new Timer { WaitTime = 1, Autostart = true };
        tick.Timeout += () => {
            if (card.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(offers)) Refresh();
        };
        card.AddChild(tick);
    }
}
