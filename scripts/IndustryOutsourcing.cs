using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public enum CommissionService { Art, Localization, ConsolePort, Audio }

public sealed record CommissionOrder(CommissionService Service, long Fee, int Signed, int Due, int Scheduled)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public JointPortTerms JointResearch { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GameLocalizationTerms Localization { get; init; }
    public string F17Vendor { get; set; }
    public long F17Escrow { get; set; }
    public bool F17Failed { get; set; }
    public int F17LastWorked { get; set; } = -1;
    public int F17MonthsWorked { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Cancelled { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool JointEscrow { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PrototypeAccepted { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? JointServiceEscrow { get; init; }
    public int Received { get; set; } = -1;
    public float WorkMonths { get; set; }
    public float AudioScope { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Delivered => Received >= 0;
    internal bool B07AwaitingDelivery => !Delivered && !F17Failed && Cancelled == null;
}

public partial class GameProject
{
    public List<CommissionOrder> Commissions { get; set; } = new();
    internal bool VendorMakingArt => Commissions.Exists(o => o.Service == CommissionService.Art && o.B07AwaitingDelivery);
}

public partial class IndustryCampaignData
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PhysicsBriefDelivered { get; set; }
}

public partial class GameManager
{
    internal bool LearnedContractPhysics => HasIndustryCampaign && WorldTechnology.IsAvailable("physics_v1");
    internal void AddPhysicsBriefTerms(Container parent, OutsourceTask task)
    {
        if (task.PhysicsBrief) parent.AddChild(WorkspaceUi.Text(Loc.Tr("industry.outsourcing.physics.terms"), 13, DeskTeal));
    }

    private void DeliverPhysicsBrief(OutsourceTask task)
    {
        // The signed delivery still earns its rights if another company discovers physics in the meantime.
        if (!HasIndustryCampaign || !task.PhysicsBrief || Industry.Milestones.Any(m => m.Id == "contract:physics")) return;
        WorldTechnology.Record(new("physics_v1", PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "outsourced_research", GameMonth, "contract/physics_brief"));
        RecordIndustryMilestone("contract:physics", "industry.outsourcing.physics.receipt");
    }

    internal bool CommissionMarketOpen => HasIndustryCampaign && ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) &&
        (_tutorialMgr?.FirstContractDelivered == true || _devMgr?.CompletedProjects.Any(project => project.IsReleased) == true ||
            WorldTechnology.IsAvailable("compiler"));

    internal const int ConsolePortServiceFee = 18_000;
    internal static long ConsolePortProductionCost(GameProject source) => GameDevManager.GetPostReleaseCost(PostReleaseType.Port, source);
    internal static long ConsoleCommissionFee(GameProject source) => ConsolePortServiceFee + ConsolePortProductionCost(source);

    internal bool CanOrderConsolePort(GameProject p) => CommissionMarketOpen && HasGamePlatformSdk(Platform.Console, null) && p is { IsReleased: true, Platform: Platform.PC or Platform.Mobile } &&
        !_devMgr.GameUpdateReserved(p) && GameDevManager.IsMarketEdition(p) && HasFranchiseGameRights(p) && p.PostRelease != PostReleaseType.Port && (p.PostRelease != PostReleaseType.Remaster || p.MonthsOnMarket > 0) &&
        !_devMgr.Projects.Any(other => !other.IsCancelledAfterProto && other.BaseProject == p && other.Platform == Platform.Console && other.PostRelease == PostReleaseType.Port);

    private IEnumerable<GameProject> CommissionProjects() => _devMgr.Projects.Concat(_devMgr.CompletedProjects).Distinct();

    private bool CanCommission(GameProject p, CommissionService service)
    {
        if (p == null || !CommissionMarketOpen || _gameOver) return false;
        if (service == CommissionService.ConsolePort) return CanOrderConsolePort(p);
        if (service == CommissionService.Localization)
        {
            var defaultScope = DefaultGameLocalization();
            return p.Phase == DevPhase.Developing && !p.IsReleased && GameDevManager.UsesFullProduction(p) &&
                !p.Commissions.Any(o => o.Service == service && (o.Delivered || o.B07AwaitingDelivery) && (o.Localization?.Scope.Language ?? defaultScope.Language) == defaultScope.Language);
        }
        return p.Phase == DevPhase.Developing && !p.IsReleased && GameDevManager.UsesFullProduction(p) &&
            !p.Commissions.Exists(o => o.Service == service && (o.Delivered || o.B07AwaitingDelivery)) && service switch
            {
                CommissionService.Art => p.ModuleProgressVisual < 1,
                CommissionService.Audio => p.ModuleProgressAudio < 1,
                _ => false
            };
    }

    private CommissionOrder QuoteCommission(GameProject p, CommissionService service, bool named = true, string provider = null)
    {
        if (service == CommissionService.Localization)
        {
            var scoped = LocalizationOrder(PreviewGameLocalization(p, DefaultGameLocalization()));
            return (named ? F17SelectVendor(service, scoped.Fee, scoped.Due, scoped.Scheduled, provider) : scoped)
                with { Localization = scoped.Localization };
        }
        if (service == CommissionService.Audio) return PreviewAudioCommission(p, 1).Order;
        long fee = service == CommissionService.ConsolePort ? ConsoleCommissionFee(p) : F17ServiceFee(service);
        int due = GameMonth + F17CommissionDuration(service);
        return QuoteCommissionSlot(service, fee, due, named, provider);
    }

    private CommissionOrder QuoteCommissionSlot(CommissionService service, long fee, int due, bool named = false, string provider = null)
    {
        // Each specialist can hand over one build a month. Reserve the slot now so a reload cannot change the queue.
        int last = CommissionProjects().SelectMany(project => project.Commissions).Where(o => o.Service == service && o.B07AwaitingDelivery && o.F17Vendor == null)
            .Select(o => o.Scheduled).DefaultIfEmpty(-1).Max();
        int scheduled = Math.Max(due, last + 1);
        return named ? F17SelectVendor(service, fee, due, scheduled, provider) : new(service, fee, GameMonth, due, scheduled);
    }

    private bool PlaceCommission(GameProject project, CommissionOrder quote, JointPortTerms joint = null, AIStudio partner = null, GameLocalizationScope localization = null)
    {
        if (quote.Service == CommissionService.Localization)
        {
            var current = PreviewGameLocalization(project, localization ?? DefaultGameLocalization());
            var order = localization == null ? QuoteCommission(project, quote.Service, provider: quote.F17Vendor) : LocalizationOrder(current);
            if (_orderingGameLocalization || !current.CanOrder || order != quote) return false;
        }
        else
        {
            if (!CommissionProjects().Contains(project) || !CanCommission(project, quote.Service)) return false;
            var current = quote.Service == CommissionService.Audio ? PreviewAudioCommission(project, quote.AudioScope).Order : QuoteCommission(project, quote.Service, joint == null, quote.F17Vendor);
            if (current != quote) return false;
        }
        if (joint != null && (quote.Service != CommissionService.ConsolePort || partner == null || partner.EmployeeCount <= 0 || !PortResearchPartners().Contains(partner) ||
            joint.TechId != NextCooperationTech(Cooperation.Value.PortTechnologies) || joint.LeadOwner != RivalTechCompany(partner.Name) ||
            joint.CoOwner != PlayerTechCompany)) return false;
        var undo = joint == null ? null : IndustryKernelMonthUndo.Begin(this);
        if (quote.Service == CommissionService.Localization) _orderingGameLocalization = true;
        try {
            if (quote.Service == CommissionService.ConsolePort)
            {
                project = _devMgr.CreateCommissionedPort(project);
                if (project == null) return false;
            }
            else
            {
                if (!_res.SpendMoney(quote.Fee, "module_outsourcing", project.Name, CommissionKey(quote.Service))) return false;
                project.DevelopmentCost += quote.Fee;
            }
            if (joint != null) {
                quote = quote with { JointResearch = joint, F17Vendor = null, F17Escrow = 0,
                    JointEscrow = true, JointServiceEscrow = ConsolePortServiceFee };
            }
            project.Commissions.Add(quote);
            project.RecordExternalDevelopment();
            if (quote.F17Vendor == null && quote.F17Escrow == 0 && quote.Service is CommissionService.Art or CommissionService.Audio)
                RecordPaidService(quote.Service == CommissionService.Art ? "art" : "audio", quote.Fee);
            return true;
        }
        catch { undo?.Restore(); throw; }
        finally
        {
            if (quote.Service == CommissionService.Localization) _orderingGameLocalization = false;
            undo?.Release();
        }
    }

    private void SettleCommissionOrders()
    {
        var assignedVendors = F17VendorAssignments();
        F17SettleRivalCommissions(assignedVendors);
        EcoSettleProductOrders(assignedVendors);
        foreach (var p in CommissionProjects().Where(p => p.Commissions.Count > 0).ToArray())
        foreach (var order in p.Commissions.Where(o => o.B07AwaitingDelivery &&
                     (!p.IsReleased || o.Service == CommissionService.Localization)))
        {
            if (!EcoLocalizationReady(order) || !B07EnsureGameEngine(p))
            {
                if (order.F17Vendor != null && F17CommissionExpired(order)) F17CommissionReady(p, order, false);
                continue;
            }
            if (order.JointResearch != null && !AdvanceJointCommission(p, order)) continue;
            if (order.F17Vendor == null ? order.Scheduled > GameMonth : !F17CommissionReady(p, order, assignedVendors.Contains(order))) continue;
            order.Received = GameMonth;
            if (order.Service == CommissionService.ConsolePort)
            {
                order.WorkMonths = p.EstimatedMonths;
                p.DevProgress = 1;
                p.Phase = DevPhase.ReadyToRelease;
                SettleJointPort(p, order);
                DeliverOfficePort(p, order);
            }
            else
            {
                float months = Math.Max(1, p.EstimatedMonths);
                float gain;
                if (order.Service == CommissionService.Art)
                {
                    float remaining = Math.Clamp(1 - p.ModuleProgressVisual, 0, 1);
                    p.ModuleProgressVisual = 1;
                    p.GraphicsScore += 20 * remaining;
                    gain = remaining / ProjectLeads.GameAxes(p);
                }
                else if (order.Service == CommissionService.Audio)
                {
                    float share = Math.Min(order.AudioScope, Math.Max(0, 1 - p.ModuleProgressAudio));
                    p.ModuleProgressAudio += share;
                    p.AudioScore += F06Development.Rules.AudioQuality * share;
                    gain = share / ProjectLeads.GameAxes(p);
                }
                else
                {
                    if (order.Localization == null) p.MonthlySalesBonus *= 1.10f;
                    gain = 0;
                }
                if (p.Phase == DevPhase.Developing)
                {
                    float before = p.DevProgress;
                    _devMgr.CreditProductionProgress(p, gain);
                    order.WorkMonths = Math.Max(0, p.DevProgress - before) * months;
                }
            }
            ShowToast(GameTitles.DisplayName(p), CommissionReceipt(order), DeskMint);
        }
        SettleInstitutionGrant();
    }

    private static string CommissionKey(CommissionService service) => service switch {
        CommissionService.Art => "industry.outsourcing.art", CommissionService.Localization => "industry.outsourcing.localization",
        CommissionService.Audio => "fix.f06.audio_commission", _ => "industry.outsourcing.port" };
    private string CommissionDate(int month) => Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1);
    private string CommissionReceipt(CommissionOrder o) => Loc.TrF("industry.outsourcing.receipt", Loc.Tr(CommissionKey(o.Service)),
        CommissionDate(o.Received), o.Fee, o.Received - o.Due, o.WorkMonths);

    internal int CommissionDeskSignature()
    {
        var hash = new HashCode();
        hash.Add(CommissionMarketOpen); hash.Add(Loc.CurrentLang);
        if (!CommissionMarketOpen) return hash.ToHashCode();
        hash.Add(_res.Money); hash.Add(GameMonth); hash.Add(Industry.InstitutionGrants?.LastOrDefault());
        hash.Add(WorldTechnology.ToSave().Evidence);
        foreach (var p in CommissionProjects())
        {
            hash.Add(p); hash.Add(p.Phase); hash.Add(p.Name); hash.Add(p.DevelopmentCost); hash.Add(p.ModuleProgressVisual < 1);
            foreach (var order in p.Commissions) hash.Add(order);
        }
        return hash.ToHashCode();
    }

    internal void AddCommissionReceipts(Container parent, GameProject p)
    {
        foreach (var order in p.Commissions)
        {
            if (order.JointResearch is {} terms) parent.AddChild(WorkspaceUi.Text(CooperationText("port.terms",
                CooperationTechName(terms.TechId), CooperationPartnerName(terms.LeadOwner)), 13, DeskTeal));
            parent.AddChild(WorkspaceUi.Text(order.Cancelled.HasValue ? Loc.Tr("fix.f16.contract_cancelled") : order.Delivered ? CommissionReceipt(order) : Loc.TrF("industry.outsourcing.pending",
                Loc.Tr(CommissionKey(order.Service)), order.Fee, CommissionDate(order.Due), CommissionDate(order.Scheduled)), 13));
        }
    }

    internal void AddCommissionOrders(VBoxContainer parent, Action refresh)
    {
        WorkspaceUi.Heading(parent, Loc.Tr("devmenu.outsource_send").Trim('─', ' '), Loc.Tr("industry.outsourcing.guide"));
        AddInstitutionGrant(parent, refresh);
        bool any = false;
        foreach (var project in CommissionProjects())
        {
            var services = Enum.GetValues<CommissionService>().Where(service => service is not (CommissionService.Audio or CommissionService.Localization) && CanCommission(project, service)).ToArray();
            bool scoped = CommissionMarketOpen && !project.IsReleased && project.Phase == DevPhase.Developing && GameDevManager.UsesFullProduction(project);
            if (!scoped && services.Length == 0 && project.Commissions.Count == 0) continue;
            any = true;
            var card = WorkspaceUi.Card(parent);
            card.AddChild(WorkspaceUi.Text(GameTitles.DisplayName(project), 15));
            AddCommissionReceipts(card, project);
            if (scoped) U01Commission(card, project, refresh);
            foreach (var service in services)
            {
                var quote = QuoteCommission(project, service);
                string key = CommissionKey(service);
                card.AddChild(WorkspaceUi.Text(Loc.Tr(key + ".scope"), 13, WorkspaceUi.Muted));
                var button = WorkspaceUi.ActionButton(Loc.TrF("industry.outsourcing.quote", Loc.Tr(key), quote.Fee, CommissionDate(quote.Scheduled)), () => {
                    if (!PlaceCommission(project, quote)) ShowToast(Loc.Tr(key), GT("unavailable"), DeskGold);
                    refresh();
                });
                button.Name = "Commission" + service;
                button.Disabled = _res.Money < quote.Fee;
                button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                card.AddChild(button);
                if (service == CommissionService.ConsolePort) AddJointPortOption(card, project, quote, refresh);
                if (quote.Scheduled > quote.Due) card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.outsourcing.queue", quote.Scheduled - quote.Due), 13, WorkspaceUi.Warn));
            }
        }
        if (!any) parent.AddChild(WorkspaceUi.Text(Loc.Tr("industry.outsourcing.empty"), 13, WorkspaceUi.Muted));
    }
}
