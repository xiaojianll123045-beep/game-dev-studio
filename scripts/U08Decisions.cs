using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private bool U08HasDecisions()=>HasIndustryCampaign && (Industry.Acquisition.Offer!=null || Industry.F22PlayerLiquidation is {Settled:false} || GetCompanyFinance().Phase==CompanyFinancePhase.Restructuring || CareerLegalClaims().Any(c=>c.Status is F24ClaimStatus.Eligible or F24ClaimStatus.Filed));
    private void U08DecisionLinks(Container host,Action close)
    {
        if(Industry.Acquisition.Offer is {} offer)U08Button(host,$"{offer.Buyer} · {Loc.Tr("ui.price")} ¥{offer.Price:N2} · {U08Date(offer.Deadline)}",()=>{close?.Invoke();ShowEmpireDesk("world");});
        if(Industry.F22PlayerLiquidation is {Settled:false})U08Button(host,CompetitionText("court"),()=>{close?.Invoke();_competitorSection=4;ShowIndustryDesk("rivals");});
        if(GetCompanyFinance().Phase==CompanyFinancePhase.Restructuring)U08Button(host,Loc.Tr("industry.competition.restructuring"),()=>{close?.Invoke();ShowFinancePanel();});
        foreach(var c in CareerLegalClaims().Where(c=>c.Status is F24ClaimStatus.Eligible or F24ClaimStatus.Filed))
            U08Button(host,$"{U08Text(PlayerPressureId(c.Respondent)?"settle":"file")} · {PressureCompanyName(c.Claimant)} → {PressureCompanyName(c.Respondent)} · ¥{c.EvidenceAmount:N0}",()=>{close?.Invoke();ShowEmpireDesk("legal");});
    }
    private void U08Cooperation(Container host)
    {
        U08Section(host,Loc.Tr("industry.endgame.rule.antitrust"),body=> {
            var active=new CheckBox {Text=U08Text("auto"),ButtonPressed=Industry.F24JoinAiComplaints,Disabled=ModDecisionReadOnly};body.AddChild(active);
            active.Toggled+=value=>{if(!SetAutomaticParticipationInPressureComplaints(value))active.SetPressedNoSignal(Industry.F24JoinAiComplaints);};
            foreach(var entry in Pressure.Entries.Where(e=>e.Market!=null && PlayerPressureId(e.TargetId) && F24StillAffected(e)).GroupBy(e=>(e.Product.OwnerId,e.Market)).Select(g=>g.Last())) {
                var card=WorkspaceUi.Card(body);var market=entry.Market;var owner=entry.Product.OwnerId;
                WorkspaceUi.Heading(card,PressureCompanyName(owner),$"{entry.Product.ProductId} · {DistributionRegionName(market.RegionId)} · {market.DeviceForm}");
                var partners=new HashSet<string>();var selected=WorkspaceUi.Actions();card.AddChild(selected);
                var status=WorkspaceUi.Text("");var button=U08Button(card,U08Text("file"),()=>{TryCareerPressureComplaint(owner,market,partners);ShowIndustryDesk("rivals");});
                void Update(){var q=PreviewCareerPressureComplaint(owner,market,partners);button.Disabled=!q.Available;status.Text=q.Reason;}
                foreach(var peer in CareerPressureCompanies(market).Where(p=>!p.IsPlayer && PressureLegalId(p.Id)!=PressureLegalId(owner))) {
                    var choice=new CheckBox{Text=PressureCompanyName(peer.Id)};selected.AddChild(choice);choice.Toggled+=yes=>{if(yes)partners.Add(peer.Id);else partners.Remove(peer.Id);Update();};
                }
                card.AddChild(status);Update();
            }
            void Offer(Container box,F24CooperationOffer q){if(q==null)return;
                string title=q.Kind==F24CooperationKind.JointResearch?Loc.Tr("industry.cooperation.joint.title"):U08Text("migration");
                U08Button(box,$"{title} · {PressureCompanyName(q.Partner)} · {OpenSourceTechName(q.Alternative)} · ¥{q.PlayerCost:N0} / ¥{q.PartnerCost:N0} · {U08Date(q.DueMonth)}",()=>{if(q==PreviewCareerPressureCooperation(q.PlayerIncident,q.Partner,q.Kind,q.Alternative)) TryCareerPressureCooperation(q.PlayerIncident,q.Partner,q.Kind,q.Alternative);ShowIndustryDesk("rivals");});}
            var invitations=CareerPressureInvitations();foreach(var q in invitations)Offer(body,q);
            foreach(var incident in Pressure.Entries.Where(e=>e.Market!=null && PlayerPressureId(e.TargetId) && F24StillAffected(e))) {
                var peers=Pressure.Entries.Where(e=>e.Product==incident.Product && e.Market==incident.Market && !PlayerPressureId(e.TargetId)).Select(e=>e.TargetId).Distinct();
                foreach(var peer in peers){if(PressureStudio(peer) is not {} studio)continue;
                    foreach(var os in OsProjects.Products){var q=PreviewCareerPressureCooperation(incident.Id,peer,F24CooperationKind.CollectiveMigration,os.Id);if(!invitations.Contains(q))Offer(body,q);}
                    foreach(var tech in DirectedJointTargets(studio)){var q=PreviewCareerPressureCooperation(incident.Id,peer,F24CooperationKind.JointResearch,tech);if(!invitations.Contains(q))Offer(body,q);}
                }
            }
        });
    }
}
