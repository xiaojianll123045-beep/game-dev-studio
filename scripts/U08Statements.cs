using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private void U08Statement(Container host)
    {
        U08Section(host,Loc.Tr("world_economy.tax.income"),body=> {
            var rows=Kernel.Finance.Statements.OrderByDescending(r=>r.Month).ToArray();
            if(rows.Length==0){U08Line(body,Loc.Tr("economy_finance.pending"));return;}
            var period=new OptionButton();foreach(var r in rows)period.AddItem(U08Date(r.Month));body.AddChild(period);
            var detail=WorkspaceUi.Stack();body.AddChild(detail);
            void Draw(){WorkspaceUi.Clear(detail);var s=rows[period.Selected];var t=s.TaxDetails;
                U08Line(detail,$"{Loc.Tr("world_economy.tax.income")} ¥{s.IncomeTax:N2} · {Loc.Tr("world_economy.tax.paid")} ¥{s.IncomeTaxPaid:N2} · {Loc.Tr("world_economy.tax.customs")} ¥{s.CustomsDuty:N2}");
                if(t!=null){U08Line(detail,$"{BusinessText("亏损","Loss")} ¥{t.CurrentYearLoss:N2} → ¥{t.LossCarryforward:N2} · {Loc.Tr("world_economy.tax.paid")} ¥{t.PrepaidIncomeTax:N2} · R&D −¥{t.ResearchTaxSavings:N2}");
                    U08Line(detail,$"{BusinessText("销售总额","Gross")} ¥{t.RetailGross:N2} − ¥{t.RetailTax:N2} = ¥{t.RetailNet:N2} · {EmpireName(EmpireKind.Store)} ¥{t.PlatformRemittance:N2}");
                    U08Line(detail,$"VAT ¥{t.ImportVatPaid:N2} − {Loc.Tr("fix.f21.input_vat_refund")} ¥{t.ImportVatRecovered:N2} · {Loc.Tr("economy_finance.period")} ¥{t.ImportVatReceivable:N2} · FX ¥{t.ForeignExchangeGain:N2}");}
                U08Line(detail,$"CapEx ¥{s.Capex:N2} · {BusinessText("折旧","Depreciation")} ¥{s.Depreciation:N2} · {BusinessText("资产处置收益","Disposal gain")} ¥{s.DisposalGain:N2}");
                if(s.Development is {} d)U08Line(detail,$"R&D +¥{d.Additions:N2} − ¥{d.Amortization:N2} − ¥{d.Impairment:N2} · {BusinessText("账面价值","Book value")} ¥{d.BookValue:N2}");
                if(s.Month!=GameMonth)return;
                U08Line(detail,$"{Loc.Tr("economy_finance.debt")} ¥{OperatingCompany.AdministrativeDue:N2} · {Loc.Tr("cashbook.tx.salary")} / {U08Text("interest")} ¥{StudioDue:N2}");
                if(Empire.IncomeTaxAccount is {} a){U08Line(detail,$"R&D −¥{a.ResearchDeduction:N2} · {Loc.Tr("world_economy.tax.income")} −¥{a.ResearchTaxSavings:N2}");foreach(var loss in a.Losses)U08Line(detail,$"{loss.Year} · {BusinessText("亏损","Loss")} ¥{loss.Amount:N2}");}
                foreach(var (id,cost) in Empire.ResearchTax.Projects)U08Line(detail,$"R&D · {id} · ¥{cost.Cost:N2} − ¥{cost.Subsidy:N2} = ¥{cost.Cost-cost.Subsidy:N2}");
                foreach(var a1 in Kernel.Finance.Development.Assets)U08Line(detail,$"R&D · {a1.Id} · ¥{a1.Balance:N2} · {(a1.ReadyMonth is int ready?U08Date(ready):"—")}");
            }
            period.ItemSelected+=_=>Draw();Draw();
        });
        U08Section(host,GT("bank"),body=> {
            var collateral=CompanyCollateralList();
            foreach(var t in CompanyFinanceTechnology(0,null)){
                var asset=collateral.FirstOrDefault(a=>a.Kind==CompanyCollateralKind.LicensedIp && a.Id==t.Id);
                U08Line(body,$"{OpenSourceTechName(t.Id)} · {BusinessText("近十二月","Trailing 12 months")} ¥{t.AnnualLicenseRevenue:N0} → ¥{t.CollateralReceipts??t.AnnualLicenseRevenue:N0} → ¥{asset?.Value??0:N0} · {t.AdoptionPercent:N1}% · {t.InstalledDevices:N0}");
            }
            int through=Math.Max(0,GameMonth-1),year=CalendarYearAt(Math.Max(0,through-1));
            double annual=FixF21IndustryRevenue.AnnualReceipts(EconomicHistory,_calendar.StartYear,through);
            U08Line(body,$"{year} · ¥{annual:N0} / 1990 · ¥{FixF21IndustryRevenue.Baseline:N0} = {annual/FixF21IndustryRevenue.Baseline:N2}×");
        });
    }
    private void U08PublicFund(Container card,Action<Action> act)
    {
        var regions = EconomicRegionCatalog.ActiveIds.ToArray();
        var region = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new(170, 0) };card.AddChild(region);foreach(var id in regions) region.AddItem(DistributionRegionName(id));
        region.Select(Math.Max(0,Array.IndexOf(regions,HomeRegion)));
        var fraction=U08Number(card,10,10,15,.5,"%");U08Line(card,Loc.Tr("fix.f22.fund_net_jobs"));
        var jobs=U08Number(card,1,1,int.MaxValue,1);var preview=WorkspaceUi.Text("");card.AddChild(preview);
        CompanyFundingApplication Application()=>new CompanyFundingApplication(0,CompanyFundingKind.GovernmentFund,null,(decimal)fraction.Value/100,(decimal)jobs.Value){RegionId=regions[region.Selected]};
        var button=U08Button(card,Loc.Tr("ui.confirm"),()=>{var application=Application();if(PreviewGovernmentFund(application).Available)act(()=>SetCompanyFundingApplication(application));});
        void Draw(){var q=PreviewGovernmentFund(Application());button.Disabled=!q.Available;
            preview.Text=$"{Loc.Tr("ui.cash")} ¥{q.Amount:N2} · {Loc.Tr("fix.f22.fund_net_jobs")} {q.Baseline:N0} + {q.MinimumJobs:N0} {q.Reason}";}
        void Reset(){var q=PreviewGovernmentFund(Application());jobs.Value=(double)Math.Max(1,q.MinimumJobs);Draw();}
        region.ItemSelected+=_=>Reset();fraction.ValueChanged+=_=>Reset();jobs.ValueChanged+=_=>Draw();Reset();
    }
    private void U08Introduction(Container host,string peer,Action refresh)
    {
        int id=CompetitorCompanyId(peer); if(!HasF22AngelContact(0))return;
        var q=PreviewF22AngelIntroduction(id);
        if(q.Intelligence is {} intel)U08Line(host,CompetitionText("cash_estimate",peer,intel.EstimatedCash,intel.CashErrorBand));
        U08Button(host,$"{U08Text("Angel")} · {peer} · {q.TrustBefore:P0} → {q.TrustAfter:P0}",()=>{TryUseF22AngelIntroduction(id);refresh();},q.Reason);
    }
}
