using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record B11AllianceQuote(B11AllianceKind Kind, int[] Members, string Subject, int Major,
    double UnitFee, int EffectiveMonth, int EndMonth, double Cost, string Reason)
{
    internal bool B11Available => Reason == null;
}

internal sealed record B11PoolQuote(double QuarterlyDues, int EffectiveMonth, int ProtectionEnds, bool NonSolicitation, string Reason);

public partial class IndustryCampaignData
{
    public List<B11CommercialPact> B11CommercialPacts { get; set; } = new();
}

public sealed partial class CompetitorDiplomat
{
    public bool B11PlayerNonSolicitationConsent { get; set; }
    public int[] B11PaidNonSolicitationMembers { get; set; }
}

public sealed partial class IndustryFrontierStandard
{
    public Dictionary<string, string> B11FinalVotes { get; set; }

    internal bool B11BacksPlayerAfterVote(string partner) => B11FinalVotes?.TryGetValue(partner, out string side) == true
        ? side == EmpireFrame.Player : Deals.ContainsKey(partner) && PlayerBid(partner) > RivalBid(partner);
}

public partial class GameManager
{
    private sealed record B11AllianceTuning(int TermMonths, int NoticeMonths, int OfferMonths, int ReviewMonths, int CoordinationMembers);
    private static readonly Lazy<B11AllianceTuning> B11AllianceRules = new(() =>
    {
        var rules = JsonSerializer.Deserialize<B11AllianceTuning>(Godot.FileAccess.GetFileAsString("res://scripts/world_economy/b11_alliances.json"));
        if (rules is not { TermMonths: > 0, NoticeMonths: > 0, OfferMonths: > 0, ReviewMonths: > 0, CoordinationMembers: >= 3 } ||
            rules.NoticeMonths >= rules.TermMonths) throw new JsonException("Invalid B11 alliance tuning");
        return rules;
    });

    private bool B11CanNegotiate => HasIndustryCampaign && !_closingMonth && !_gameOver && !ModDecisionReadOnly;
    private List<B11CommercialPact> B11Pacts => Industry.B11CommercialPacts ??= new();
    private bool B11LiveCompany(int id) => id >= 0 && Diplomacy.Company(id) != null && CanExecuteDiplomacyOrder(id);
    private string B11TechParty(int id) => id == 0 ? PlayerTechCompany : Diplomacy.Company(id) is { } firm ? RivalTechCompany(firm.Name) : null;

    private B11AllianceQuote B11QuoteTerms(B11AllianceKind kind, int sponsor, int[] members, string subject, int major, int signingMonth)
    {
        string block = Loc.Tr("fix.f12.unavailable");
        var invalid = new B11AllianceQuote(kind, members, subject, major, 0, signingMonth, signingMonth, 0, block);
        if (members.Length < 2 || !members.Contains(sponsor) || members.Any(id => !B11LiveCompany(id))) return invalid;
        double fee = 0;
        int end = signingMonth + B11AllianceRules.Value.TermMonths;
        switch (kind)
        {
            case B11AllianceKind.Oem:
                var product = OsProjects.FindProduct(subject);
                if (product == null || product.CompanyId != B11TechParty(sponsor) || product.FindVersion(major) is not { OnSale: true } version ||
                    version.ReleasedMonth > GameMonth) return invalid;
                var fees = members.Where(id => id != sponsor).Select(id => product.ChannelFee(version, OsDistributionChannel.Oem, B11TechParty(id))).ToArray();
                if (fees.Any(value => !value.HasValue || value < 0 || !double.IsFinite(value.Value)) || fees.Distinct().Count() != 1) return invalid;
                fee = fees[0].Value;
                if (version.ScheduledSupportEndMonth is int stop) end = Math.Min(end, stop);
                break;
            case B11AllianceKind.Standard:
                if (Crisis.Standards.FirstOrDefault(war => war.Medium == subject && war.Result.Length == 0 &&
                    signingMonth <= war.Deadline && (sponsor == 0 || war.Sponsor == Diplomacy.Company(sponsor)?.Name)) is not { } standard ||
                    members.Any(id => id != sponsor && !standard.Partners.ContainsKey(Diplomacy.Company(id).Name))) return invalid;
                end = Math.Min(end, standard.Deadline + 1);
                break;
            case B11AllianceKind.NonSolicitation:
                if (subject != null || major != 0) return invalid;
                break;
            default:
                return invalid;
        }
        return end <= signingMonth ? invalid : new(kind, members, subject, major, fee, signingMonth, end, 0, null);
    }

    private bool B11Conflicts(B11AllianceKind kind, int[] members, string subject, int major, int? except = null) => B11Pacts.Any(pact =>
        pact.Id != except && pact.Kind == kind && pact.Subject == subject && pact.Major == major &&
        (pact.B11Pending(GameMonth) || pact.Members.Any(id => pact.B11Includes(id, GameMonth))) &&
        pact.Members.Count(id => members.Contains(id) && (pact.B11Pending(GameMonth) || pact.B11Includes(id, GameMonth))) >=
            (kind == B11AllianceKind.Standard ? 1 : 2));

    private static B11AllianceQuote B11Unavailable() => new(default, [], null, 0, 0, 0, 0, 0, Loc.Tr("fix.f12.unavailable"));

    internal B11AllianceQuote B11PreviewAlliance(B11AllianceKind kind, int sponsor, IEnumerable<int> members, string subject = null, int major = 0)
    {
        if (!B11CanNegotiate || members == null) return B11Unavailable();
        var parties = members.Append(sponsor).Append(0).Distinct().Order().ToArray();
        var quote = B11QuoteTerms(kind, sponsor, parties, subject, major, GameMonth);
        if (!quote.B11Available) return quote;
        return B11Conflicts(kind, parties, subject, major) || parties.Any(id => id != 0 && !AcceptsCommercialAlliance(id, GameMonth, "commercial"))
            ? quote with { Reason = Loc.Tr("industry.tech.negotiation.declined") } : quote;
    }

    internal bool B11TryProposeAlliance(B11AllianceKind kind, int sponsor, IEnumerable<int> members, string subject = null, int major = 0)
    {
        var quote = B11PreviewAlliance(kind, sponsor, members, subject, major);
        if (!quote.B11Available) return false;
        B11CreatePact(sponsor, quote, null, awaitsPlayer: false);
        return true;
    }

    private void B11CreatePact(int sponsor, B11AllianceQuote quote, int? target, bool awaitsPlayer)
    {
        int id = B11Pacts.Count == 0 ? 1 : B11Pacts[^1].Id + 1;
        var pact = new B11CommercialPact(id, quote.Kind, sponsor, quote.Members, quote.Subject, quote.Major, quote.UnitFee,
            target, GameMonth, GameMonth + B11AllianceRules.Value.OfferMonths);
        pact.Signed.UnionWith(quote.Members.Where(member => !awaitsPlayer || member != 0));
        B11Pacts.Add(pact);
        if (!awaitsPlayer) B11ActivatePact(pact, quote);
    }

    private static void B11ActivatePact(B11CommercialPact pact, B11AllianceQuote quote)
    {
        pact.Start = quote.EffectiveMonth;
        pact.End = quote.EndMonth;
    }

    internal B11CommercialPact[] B11ReadPlayerAlliances() => !HasIndustryCampaign ? [] : B11Pacts.Where(pact => pact.Members.Contains(0))
        .Select(pact => pact with { Members = (int[])pact.Members.Clone(), Signed = new(pact.Signed), Withdrawals = new(pact.Withdrawals) }).ToArray();

    internal B11AllianceQuote B11PreviewAllianceResponse(int id, bool accept)
    {
        if (!B11CanNegotiate || B11Pacts.Find(pact => pact.Id == id) is not { } pact || !pact.B11Pending(GameMonth) ||
            !pact.Members.Contains(0) || pact.Signed.Contains(0)) return B11Unavailable();
        var quote = B11QuoteTerms(pact.Kind, pact.Sponsor, (int[])pact.Members.Clone(), pact.Subject, pact.Major, GameMonth);
        if (!accept) return quote with { Reason = null, UnitFee = pact.UnitFee, EndMonth = GameMonth };
        return quote.B11Available && (quote.UnitFee != pact.UnitFee ||
            B11Conflicts(pact.Kind, pact.Members, pact.Subject, pact.Major, pact.Id)) ?
                quote with { Reason = Loc.Tr("industry.tech.negotiation.declined") } : quote;
    }

    internal bool B11TryRespondAlliance(int id, bool accept)
    {
        var quote = B11PreviewAllianceResponse(id, accept);
        if (!quote.B11Available) return false;
        var pact = B11Pacts.Find(row => row.Id == id);
        if (accept) { pact.Signed.Add(0); B11ActivatePact(pact, quote); }
        else pact.Declined = true;
        return true;
    }

    internal B11AllianceQuote B11PreviewAllianceExit(int id)
    {
        if (!B11CanNegotiate || B11Pacts.Find(pact => pact.Id == id) is not { } pact ||
            !pact.B11Includes(0, GameMonth) || pact.Withdrawals.ContainsKey(0)) return B11Unavailable();
        int exit = B11ExitMonth(pact);
        return new(pact.Kind, (int[])pact.Members.Clone(), pact.Subject, pact.Major, pact.UnitFee, exit, pact.End.Value, 0, null);
    }

    internal bool B11TryExitAlliance(int id)
    {
        var quote = B11PreviewAllianceExit(id);
        if (!quote.B11Available) return false;
        B11Pacts.Find(pact => pact.Id == id).Withdrawals.Add(0, quote.EffectiveMonth);
        return true;
    }

    private int B11ExitMonth(B11CommercialPact pact) => Math.Min(pact.End.Value, GameMonth + B11AllianceRules.Value.NoticeMonths);

    internal B11PoolQuote B11PreviewPoolTerms(int targetId, bool join, bool nonSolicitation)
    {
        if (!B11CanNegotiate || targetId <= 0 || Diplomacy.Company(targetId) is not { } target || target.PoolClosed >= 0 && join)
            return new(0, GameMonth, 0, false, Loc.Tr("fix.f12.unavailable"));
        int protection = target.B11PaidNonSolicitationMembers?.Contains(0) == true ? target.PoolNonSolicitationUntil : 0;
        return new(join ? DipRule("poolQuarterCost") : 0, GameMonth, Math.Max(0, protection), join && nonSolicitation, null);
    }

    internal bool B11TrySetPoolTerms(int targetId, bool join, bool nonSolicitation)
    {
        var quote = B11PreviewPoolTerms(targetId, join, nonSolicitation);
        if (quote.Reason != null) return false;
        var target = Diplomacy.Company(targetId);
        if (join) DipPair(RivalPlayer, target.Name, true);
        target.JoinedPool = join;
        target.B11PlayerNonSolicitationConsent = quote.NonSolicitation;
        return true;
    }

    private bool B11CommercialNonSolicitation(int bidder, int seller, int month) => B11Pacts.Any(pact =>
        pact.Kind == B11AllianceKind.NonSolicitation && pact.B11Includes(bidder, month) && pact.B11Includes(seller, month));

    private B11CommercialPact B11OemPact(OsProduct product, int major, string buyer, int month) => B11Pacts.Find(pact =>
        pact.Kind == B11AllianceKind.Oem && pact.Subject == product.Id && pact.Major == major && pact.B11Includes(pact.Sponsor, month) && B11LiveCompany(pact.Sponsor) &&
        B11TechParty(pact.Sponsor) == product.CompanyId && pact.Members.Any(id => id != pact.Sponsor && pact.B11Includes(id, month) && B11LiveCompany(id) && B11TechParty(id) == buyer));

    private Dictionary<string, string> B11StandardVotes(IndustryFrontierStandard standard)
    {
        int month = Math.Min(GameMonth, standard.Deadline);
        var votes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pact in B11Pacts.Where(pact => pact.Kind == B11AllianceKind.Standard && pact.Subject == standard.Medium &&
            pact.B11Includes(pact.Sponsor, month) && B11LiveCompany(pact.Sponsor)))
        {
            string side = Diplomacy.Company(pact.Sponsor).Name;
            foreach (int member in pact.Members.Where(id => id != pact.Sponsor && pact.B11Includes(id, month) && B11LiveCompany(id)))
                if (Diplomacy.Company(member) is { } party && standard.Partners.ContainsKey(party.Name)) votes.TryAdd(party.Name, side);
        }
        return votes;
    }

    private bool B11StandardBacksPlayer(IndustryFrontierStandard standard, string partner) => standard.Result.Length > 0
        ? standard.B11BacksPlayerAfterVote(partner) : B11VoteForPlayer(standard, B11StandardVotes(standard), partner);

    private static bool B11VoteForPlayer(IndustryFrontierStandard standard, IReadOnlyDictionary<string, string> votes, string partner) =>
        votes.TryGetValue(partner, out string side) ? side == RivalPlayer : standard.B11BacksPlayerAfterVote(partner);

    private double B11StandardSupport(IndustryFrontierStandard standard)
    {
        var votes = standard.B11FinalVotes ?? B11StandardVotes(standard);
        return standard.Partners.Where(row => B11VoteForPlayer(standard, votes, row.Key)).OrderBy(row => row.Key, StringComparer.Ordinal).Sum(row => row.Value);
    }

    private void B11ReviewCommercialAlliances()
    {
        var tuning = B11AllianceRules.Value;
        if (GameMonth % tuning.ReviewMonths != 0) return;
        var active = Diplomacy.Actors.Where(actor => B11LiveCompany(actor.Id)).ToArray();
        var leader = active.FirstOrDefault(IsCommercialMarketLeader);
        foreach (var pact in B11Pacts.Where(pact => pact.Target.HasValue && pact.Target != leader?.Id && pact.B11Includes(pact.Sponsor, GameMonth)))
            if (pact.Sponsor > 0 && !pact.Withdrawals.ContainsKey(pact.Sponsor) && IndustryAiBrain.ChooseAlliances(
                ResearchAllianceContext(pact.Sponsor, GameMonth), false, [new("commercial", AiAllianceAction.Disband, 1, ObjectiveAchieved: true)]).Count > 0)
                pact.Withdrawals.Add(pact.Sponsor, B11ExitMonth(pact));

        var mode = AiDifficultyRules.For(GlobalSettings.AiDecisionDifficulty).Alliance;
        if (mode is AiAllianceMode.None or AiAllianceMode.AcceptOnly) return;
        var initiated = Industry.InitiatedResearchAlliances ??= new();
        CompetitorDiplomat[] willing = null;
        var nativeRank = DmExposureDecision.Rank;
        var rankRows = nativeRank == null ? null : new DmExposureDecision.Partner[active.Length];
        foreach (var sponsor in active.Where(actor => actor.Id > 0 && actor.Id != leader?.Id && actor.Id % tuning.ReviewMonths == GameMonth / tuning.ReviewMonths % tuning.ReviewMonths))
        {
            var choice = IndustryAiBrain.ChooseAlliances(ResearchAllianceContext(sponsor.Id, GameMonth), initiated.Contains(sponsor.Id),
                [new("commercial", AiAllianceAction.Propose, 1), new("commercial", AiAllianceAction.Coordinate, 2),
                 new("commercial", AiAllianceAction.OrganizeAgainstLeader, 3, IsRelatedMarketLeader: leader != null)]).FirstOrDefault();
            if (choice == null) continue;
            int size = choice.Action == AiAllianceAction.Propose ? 2 : tuning.CoordinationMembers;
            int? target = choice.Action == AiAllianceAction.OrganizeAgainstLeader ? leader?.Id : null;
            // Acceptance depends only on the invitee and the current review. Trust and ranking remain per sponsor.
            willing ??= active.Where(peer => AcceptsCommercialAlliance(peer.Id, GameMonth, "commercial")).ToArray();
            if (DmExposureDecision.VerifySlices && !willing.Where(p => p.Id != sponsor.Id && p.Id != target).SequenceEqual(
                active.Where(p => p.Id != sponsor.Id && p.Id != target && AcceptsCommercialAlliance(p.Id, GameMonth, "commercial"))))
                throw new InvalidOperationException("Commercial alliance peers changed during review");
            var peers = willing.Where(peer => peer.Id != sponsor.Id && peer.Id != target).ToArray();
            double Priority(CompetitorDiplomat peer) => target.HasValue ? DipOverlap(peer.Name,leader.Name) : DipPair(peer.Name,sponsor.Name)?.Trust ?? 0;
            var agendas = OsProjects.Products.Where(product => product.CompanyId == B11TechParty(sponsor.Id))
                .SelectMany(product => product.Versions.Where(version => version.OnSale)
                    .Select(version => (Kind: B11AllianceKind.Oem, Subject: product.Id, Major: version.Major,
                        Peers: peers.Where(peer => peer.Id == 0 ? Hardware.Products.Count > 0 : MarketRivals.Firms.Any(firm => firm.Name == peer.Name && firm.ShippedModels.Count > 0)).ToArray())))
                .Concat(Crisis.Standards.Where(war => war.Result.Length == 0 && war.Sponsor == sponsor.Name)
                    .Select(war => (Kind: B11AllianceKind.Standard, Subject: war.Medium, Major: 0,
                        Peers: peers.Where(peer => war.Partners.ContainsKey(peer.Name)).ToArray())))
                .Append((Kind: B11AllianceKind.NonSolicitation, Subject: (string)null, Major: 0, Peers: peers));
            foreach (var (kind, subject, major, partners) in agendas)
            {
                int limit = Math.Max(0,size-1);
                int[] members = null;
                if (nativeRank != null && partners.Length != 0) {
                    for (int i = 0; i < partners.Length; i++) {
                        var p = partners[i];
                        rankRows[i] = new() { Priority=Priority(p), Share=p.LastShare, Id=p.Id, Index=i };
                    }
                    int count = nativeRank(ref rankRows[0],partners.Length,limit);
                    if (count != Math.Min(limit,partners.Length)) throw new InvalidOperationException("Invalid alliance ranking");
                    members = new int[count+1];
                    for (int i=0;i<count;i++) members[i]=rankRows[i].Id;
                    members[count]=sponsor.Id;
                    Array.Sort(members);
                }
                if (members == null || DmExposureDecision.VerifySlices) {
                    var expected = partners.OrderByDescending(Priority).ThenByDescending(p=>p.LastShare).ThenBy(p=>p.Id)
                        .Take(limit).Select(p=>p.Id).Append(sponsor.Id).Order().ToArray();
                    if (members != null && !members.SequenceEqual(expected)) throw new InvalidOperationException("Alliance ranking mismatch");
                    members = expected;
                }
                var quote = B11QuoteTerms(kind, sponsor.Id, members, subject, major, GameMonth);
                if (!quote.B11Available || B11Conflicts(kind, members, subject, major)) continue;
                B11CreatePact(sponsor.Id, quote, target, members.Contains(0));
                initiated.Add(sponsor.Id);
                break;
            }
        }
    }
}
