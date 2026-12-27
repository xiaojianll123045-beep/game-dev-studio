using System.Linq;

public partial class GameManager
{
    private bool JointCommissionPartnerEligible(JointPortTerms terms) =>
        OpenSourceStudio(terms.LeadOwner) is {} partner && partner.EmployeeCount > 0 && PortResearchPartners().Contains(partner);

    internal (CommissionOrder Quote, string Reason) PreviewJointCommission(GameProject project, string technology, AIStudio partner)
    {
        if (project == null || !PortResearchPartners().Contains(partner) || partner.EmployeeCount <= 0 ||
            !CanOrderConsolePort(project) || technology != NextCooperationTech(Cooperation.Value.PortTechnologies))
            return (null, Loc.Tr("fix.f16.unavailable"));
        var quote = QuoteCommission(project, CommissionService.ConsolePort, false);
        return (quote, _res.Money < quote.Fee ? Loc.Tr("fix.f16.insufficient_cash") : null);
    }

    private bool AdvanceJointCommission(GameProject port, CommissionOrder order)
    {
        string receipt = "cooperation/port/" + port.DesktopId;
        if (GameMonth <= order.Signed) return false;
        long escrow = order.JointServiceEscrow ?? order.Fee;
        if (!JointCommissionPartnerEligible(order.JointResearch)) {
            order.Cancelled = GameMonth;
            port.IsCancelledAfterProto = true;
            if (order.JointEscrow) {
                long refunded = escrow - (order.PrototypeAccepted ? escrow / 2 : 0);
                _res.EarnMoney(refunded, "corporate_recovery", port.Name);
                port.DevelopmentCost -= refunded;
            }
            if (!_devMgr.CompletedProjects.Contains(port)) _devMgr.CompletedProjects.Add(port);
            _devMgr.Projects.Remove(port);
            return false;
        }
        if (!order.JointEscrow) return true;
        var studio = OpenSourceStudio(order.JointResearch.LeadOwner);
        if (!order.PrototypeAccepted && GameMonth >= order.Signed + (order.Scheduled - order.Signed + 1) / 2) {
            ReceiveStudioRevenue(studio, escrow / 2, StudioCashKind.Contract, receipt + "/prototype");
            order.PrototypeAccepted = true;
        }
        if (GameMonth >= order.Scheduled)
            ReceiveStudioRevenue(studio, escrow - escrow / 2, StudioCashKind.Contract, receipt + "/acceptance");
        return true;
    }
}
