using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U08Legal(Container host,Action refresh)
    {
        foreach(var claim in CareerLegalClaims().OrderByDescending(c=>c.IncidentMonth)) {
            var card=WorkspaceUi.Card(host);bool settle=PlayerPressureId(claim.Respondent);
            var q=PreviewCareerClaim(claim.Id,settle);
            WorkspaceUi.Heading(card,$"{PressureCompanyName(claim.Claimant)} → {PressureCompanyName(claim.Respondent)}",$"{DistributionRegionName(claim.Region)} · {U08Date(claim.IncidentMonth)} · {claim.Contract}");
            U08Line(card,$"{Loc.Tr("panel.col_status")} · {U08Text(claim.Status.ToString())} · {U08Text("evidence")} ¥{claim.EvidenceAmount:N2}");
            U08Line(card,$"{U08Text("recovered")} ¥{claim.Recovered:N2} · {U08Text("outstanding")} ¥{claim.Outstanding:N2}");
            if (claim.Status is not (F24ClaimStatus.Eligible or F24ClaimStatus.Filed)) continue;
            if (!settle && claim.Status==F24ClaimStatus.Filed) { U08Line(card,U08Date(claim.DueMonth)); continue; }
            U08Line(card,$"{U08Date(q.DueMonth)} · {U08Text("claimAmount")} ¥{q.Amount:N2} · {U08Text("payable")} ¥{q.Fee:N2} {q.Reason}");
            U08Button(card,U08Text(settle?"settle":"file"),()=>{if(q==PreviewCareerClaim(claim.Id,settle)) TryCareerClaim(claim.Id,settle);refresh();},q.Available?null:q.Reason);
        }
        U08Section(host,BusinessText("专利组合","Patent portfolio"),body=> {
            var month=GameMonth;
            foreach(var tech in WorldTechnology.ToSave().Evidence.Where(e=>e.CompanyId==PlayerTechCompany && e.Kind==WorldTechEvidenceKind.Actual && WorldTechOpenSource.HasTitle(e)).Select(e=>e.TechId).Distinct()) {
                var q=PreviewTechnologyPatent(RivalPlayer,tech);
                U08Button(body,$"{U08Text("file")} · {OpenSourceTechName(tech)} · ¥{q.Fee:N0}",()=>{FileTechnologyPatent(RivalPlayer,tech,month);refresh();},q.Reason);
            }
            var studios=_competitor.OperatingStudios.Where(CanOfferRivalTechnology).ToArray(); if(studios.Length==0)return;
            var peers=new OptionButton {FitToLongestItem=false}; body.AddChild(peers);foreach(var studio in studios) peers.AddItem(studio.Name);
            var detail=WorkspaceUi.Stack();body.AddChild(detail);
            void Draw(){ WorkspaceUi.Clear(detail);string other=studios[peers.Selected].Name;
                foreach(var patent in (Industry.TechnologyPatents??[]).Where(p=>p.Invalidated==null && p.Expires>GameMonth && (p.Owner==PlayerTechCompany || p.Owner==PatentParty(other)))) {
                    bool ours=patent.Owner==PlayerTechCompany;string buyer=ours?other:RivalPlayer,seller=ours?RivalPlayer:other;
                    var q=PreviewPatentAssignment(buyer,seller,patent.Technology);
                    U08Button(detail,$"{OpenSourceTechName(patent.Technology)} · {(ours?Founder.CompanyName:other)} → {(ours?other:Founder.CompanyName)} · ¥{q.Fee:N0}",()=>{AssignTechnologyPatent(buyer,seller,patent.Technology,month,q.Fee);refresh();},q.Reason);
                }
                foreach(bool injunction in new[]{false,true}) foreach(var right in ListTechnologyPatentClaims(other,injunction)) {
                    var q=PreviewTechnologyPatentSuit(other,injunction,right);
                    U08Button(detail,$"{(injunction?U08Text("injunction"):U08Text("file"))} · {OpenSourceTechName(right.Technology)} · {right.Product} · ¥{q.Quote.TotalDue:N0} · {right.Probability:P0}",()=>{if(q==PreviewTechnologyPatentSuit(other,injunction,right))StartTechnologyPatentSuit(other,injunction,right);refresh();},q.Reason);
                }
            }
            peers.ItemSelected+=_=>Draw();Draw();
        });
    }
    private string U08RegulationSubject;
    private void U08Regulation(Container host)
    {
        if(!UsesUnifiedPressureAntitrust)return;
        U08Cooperation(host);
        foreach(var c in Pressure.Cases.Where(c=>PlayerPressureId(c.OwnerId)).OrderByDescending(c=>U08RegulationSubject==$"pressure:regulation/0/{Uri.EscapeDataString(c.Market.RegionId)}/{Uri.EscapeDataString(c.Market.DeviceForm)}/{Uri.EscapeDataString(c.Market.ProductClass)}")) {
            var card=WorkspaceUi.Card(host);var m=c.Market;
            WorkspaceUi.Heading(card,Loc.Tr("industry.endgame.rule.antitrust"),$"{DistributionRegionName(m.RegionId)} · {m.DeviceForm} · {m.ProductClass} · {U08Date(c.Deadline)}");
            U08Line(card,string.Join(", ",c.Complainants.Select(PressureCompanyName))+" · "+string.Join(", ",c.Products??[]));
            decimal due=Pressure.Fines.Where(f=>f.Market==m && f.OwnerId==c.OwnerId).Sum(f=>f.Outstanding);
            U08Line(card,$"{Loc.Tr("economy_finance.debt")} ¥{due:N2}");
            void Refresh()=>ShowIndustryDesk("rivals");
            bool can=c.ReviewUntil==null && c.EnforcementEnabled && GameMonth<c.Deadline && !ModDecisionReadOnly;
            U08Button(card,Loc.Tr("industry.rivals.remedy.access"),()=>{AdoptPlatformPressureRemedy(c.OwnerId,m,ApplyCareerPressureRemedy);Refresh();},can?null:Loc.Tr("world_economy.pressure.Invalid"));
            if(!can || m.ProductClass!="system")continue;
            foreach(var product in c.Products??[]) foreach(var buyer in _competitor.OperatingStudios) {
                var sale=PreviewCareerOsDivestiture(product,m,buyer.Name);if(sale==null)continue;
                U08Button(card,$"{Loc.Tr("world_economy.antitrust.divest")} · {product} → {buyer.Name} · ¥{sale.Price:N2} · ¥{sale.UnitFee:N2}",()=>{if(sale==PreviewCareerOsDivestiture(product,m,buyer.Name)) TryCareerOsDivestiture(product,m,buyer.Name);Refresh();});
            }
        }
    }
}
