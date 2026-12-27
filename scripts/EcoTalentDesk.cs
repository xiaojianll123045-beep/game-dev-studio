using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private TalentMarketDomain _ecoDomain;
    private int _ecoBenefits;
    private string _ecoPool;

    private void FillEcoTalent(VBoxContainer body)
    {
        var campaign = Industry;
        var offices = EcoOfficeOptions();
        var domains = ExecRow(body);
        foreach (var domain in Enum.GetValues<TalentMarketDomain>())
            ExecAction(domains, MarketDomainLabel(domain), () => { _ecoDomain = domain; ShowExecutiveDesk(8); }).Disabled = domain == _ecoDomain;
        ExecText(body, Loc.Tr("eco.desk.talent.benefit"));
        var benefits = ExecRow(body);
        foreach (int pct in new[] { 0, 10, 25, 50, 100 })
            ExecAction(benefits, pct + "%", () => { _ecoBenefits = pct; ShowExecutiveDesk(8); }).Disabled = pct == _ecoBenefits;
        ExecAction(benefits, Loc.Tr("eco.nav.compare"), () => ShowExecutiveDesk(9));
        // IND draws from SAS. Count applicants by pool, then quote individual offices.
        var all = EcoHireQuotes(null, _ecoDomain, _ecoBenefits);
        var regions = EconomicRegionCatalog.ActiveIds.ToArray();
        if (!regions.Contains(_ecoPool)) _ecoPool = HomeRegion;
        var labels = regions.Select(region =>
        {
            int count = all.Count(q => q.PoolRegion == region);
            return Loc.TrF("eco.desk.talent.pool", CampusRegionName(region), EcoWageIndex(region).ToString("N2"), count);
        }).ToArray();
        MarketPicker(body, "EcoTalentRegion", labels, Array.IndexOf(regions, _ecoPool),
            i => { _ecoPool = regions[i]; ShowExecutiveDesk(8); });
        var site = offices.FirstOrDefault(x => x.Region == _ecoPool);
        string destination = site?.Area == "IND" ? "IND" : CampusRegionName(_ecoPool);
        if (site != null && (site.Open || site.Remote > 0))
            ExecText(body, Loc.TrF("eco.desk.talent.office", destination, site.Staff, site.Open ? site.Seats : 0,
                site.Remote, site.Collaboration.ToString("N2"), $"¥{(site.Open ? site.Monthly : 0):N0}"));
        ExecText(body, Loc.Tr("eco.desk.talent.notice"));
        var local = site == null ? Array.Empty<EcoHireQuote>() : EcoHireQuotes(site.Area, _ecoDomain, _ecoBenefits);
        if (!all.Any(q => q.PoolRegion == _ecoPool)) ExecText(body, Loc.Tr("eco.desk.talent.none"));
        foreach (var quote in all.Where(q => q.PoolRegion == _ecoPool))
        {
            var card = WorkspaceUi.Card(body);
            var applicant = EcoHireApplicant(quote.ApplicantId);
            ExecText(card, applicant == null ? $"#{quote.ApplicantId}" : MarketPersonName(applicant), true);
            string Terms(EcoHireQuote q) => Loc.TrF("eco.desk.talent.quote", MarketRankLabel(q.Rank),
                $"¥{q.Salary:N0}", $"¥{q.Fees:N0}", $"¥{q.Benefits:N0}");
            ExecText(card, Terms(quote));
            var links = ExecRow(card);
            var notice = ExecText(card, "");
            var actions = ExecRow(card);
            actions.Hide();
            Action submit = null;
            ExecAction(actions, Loc.Tr("dlg.confirm"), () => submit?.Invoke());
            ExecAction(actions, Loc.Tr("dlg.cancel"), () => { submit = null; actions.Hide(); notice.Text = ""; });
            void Bid(string mode, EcoHireQuote offer, string blocked = "")
            {
                string title = Loc.Tr("eco.desk.talent." + mode) + (mode == "hq" ? "" : " · " + destination);
                var button = ExecAction(links, title, () =>
                {
                    notice.Text = title + " · " + Terms(offer);
                    actions.Show();
                    submit = () =>
                    {
                        actions.Hide();
                        submit = null;
                        string reason = "stale";
                        bool ok = !_gameOver && ProducerAvailable && ReferenceEquals(campaign, Industry) &&
                            (mode == "hq" ? TryEcoHire(offer) : TryEcoOfficeHire(site.Area, offer, mode == "remote", out reason));
                        if (ok) links.Hide();
                        notice.Text = Loc.Tr(ok ? "eco.desk.talent.sent" : "eco.office.reason." + reason);
                    };
                });
                if (blocked.Length == 0 && _res.Money < (long)offer.Salary + offer.Fees + offer.Benefits) blocked = "cash";
                button.Disabled = blocked.Length > 0;
                if (button.Disabled) button.TooltipText = Loc.Tr("eco.office.reason." + blocked);
            }
            Bid("hq", quote);
            if (local.FirstOrDefault(q => q.ApplicantId == quote.ApplicantId) is { } target)
            {
                Bid("branch", target, !site.Open ? "closed" : site.Staff + site.Pending >= site.Seats ? "full" : "");
                Bid("remote", target);
            }
        }
    }
}
