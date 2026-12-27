#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

public partial class JointCareer
{
    private const BindingFlags SignalsPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

    private async Task Probesignals()
    {
        ProbeSignalHandshake();
        ProbeSignalOffice();
        await Open("signals");
        var state = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", SignalsPrivate | BindingFlags.Public)!.GetValue(game);
        // Opening careers do not necessarily contain a hardware issuer. Admit two isolated
        // actors into the actual studio roster and production company register.
        var target = new AIStudio { Name = "Joint Signals Retail Issuer", Money = 700_000 };
        var observer = new AIStudio { Name = "Joint Signals AI Observer", Money = 900_000 };
        Services.CompetitorAI.Studios.Add(target);
        Services.CompetitorAI.Studios.Add(observer);
        int targetId = game.CompetitorCompanyId(target.Name);
        int observerId = game.CompetitorCompanyId(observer.Name);
        Check(target.IsOperating && observer.IsOperating && targetId > 0 && observerId > 0 && targetId != observerId,
            "signals fixture actors were not admitted to the company register");
        var firm = new IndustryRivalFirm { Name = target.Name, Type = "value", Asset = "hardware" };
        state.Rivals.Firms.Add(firm);
        var rules = IndustryCompetitorSpec.Section("intelligence").Deserialize<CompetitorIntelRules>();
        int sampleMonth = (game.GameMonth / rules.QuarterMonths + 1) * rules.QuarterMonths;
        const string player = "@player";
        var resources = Services.ResourceManager;
        Services.GameDevManager.IsListed = true;
        target.IsListed = false;
        game.SetCompetitorIntelligencePrivate(player, false);
        game.SetCompetitorIntelligencePrivate(target.Name, true);
        resources.Money = 4_000_000;
        game.GameMonth = sampleMonth;
        firm.EntrantRetailMonth = sampleMonth;
        firm.EntrantRetailGross = 100_000;
        game.TickCompetitorIntelligence();
        CompetitorBelief Read(string viewer) => game.ObserveCompetitorIntelligence(viewer, target.Name);
        Check(Read(player) is { Accounts: null, Valuation: null }, "settled market sample must remain sealed in its sample month");
        Check(game.ObserveCompetitorIntelligence(observer.Name, player)?.Accounts == null, "listed filing leaked on close");

        int orderMonth = sampleMonth + rules.GameReleaseDelay;
        game.GameMonth = orderMonth;
        game.TickCompetitorIntelligence();
        var publicValue = Read(player).Valuation;
        Check(publicValue is { Source: "market", Range.Minimum: 650_000, Range.Maximum: 1_750_000 } &&
            publicValue == Read(observer.Name).Valuation, "player and AI did not receive the same dated public valuation");
        double hiddenCash = target.Money;
        target.Money += 500_000;
        Check(Read(player).Valuation == publicValue && Read(observer.Name).Valuation == publicValue, "private company cash changed public evidence");
        target.Money = (float)hiddenCash;
        var quote = game.QueryPlayerMarketResearch(target.Name);
        Check(quote is { Status: "available", Cost: 30_000 } && quote.Available == orderMonth + 1, "paid research quote does not match disclosed sample");
        float cashBefore = resources.Money;
        Check(game.OrderPlayerMarketResearch(target.Name, orderMonth - 1).Status == "stale" && resources.Money == cashBefore, "stale order changed cash");
        Check(game.OrderPlayerMarketResearch(target.Name, orderMonth).Status == "ordered" && cashBefore - resources.Money == 30_000, "research fee was not posted exactly once");
        Check(game.OrderPlayerMarketResearch(target.Name, orderMonth).Status == "pending" && cashBefore - resources.Money == 30_000 &&
            Read(player).Valuation == publicValue, "pending report visible early or charged twice");

        game.GameMonth = orderMonth + 1;
        game.TickCompetitorIntelligence();
        var privateValue = Read(player).Valuation;
        Check(privateValue is { Source: "research" } narrowed && Math.Abs(narrowed.Range.Minimum - 974_000) < .01 &&
            Math.Abs(narrowed.Range.Maximum - 1_426_000) < .01 && Read(observer.Name).Valuation == publicValue,
            "paid estimate not narrowed or AI saw the player's purchased report");
        var saved = JsonSerializer.Deserialize<IndustryCompetitorIntelligence>(JsonSerializer.Serialize(state.Intelligence));
        saved.Validate(game.GameMonth);
        Check(saved.Observe(0, game.CompetitorCompanyId(target.Name), game.GameMonth, 0, true, rules).Valuation == privateValue,
            "the persisted intelligence ledger lost the completed order");

        int publicFilingMonth = sampleMonth + rules.DisclosureDelay;
        game.GameMonth = publicFilingMonth - 1;
        Check(game.ObserveCompetitorIntelligence(observer.Name, player)?.Accounts == null, "listed filing leaked before release month");
        resources.Money = 8_000_000;
        game.GameMonth = publicFilingMonth;
        game.TickCompetitorIntelligence();
        var filingA = game.ObserveCompetitorIntelligence(observer.Name, player)?.Accounts;
        var filingB = game.ObserveCompetitorIntelligence(target.Name, player)?.Accounts;
        Check(filingA is { Cash: 4_000_000 } && filingB?.Cash == filingA.Cash && filingA.Month == sampleMonth &&
            resources.Money == 8_000_000, "released filing did not retain closed-quarter cash or preserve current owner cash");
        Log("signals.production", new { sampleMonth, orderMonth, publicFilingMonth, publicValue, privateValue, charge = 30_000, filingA.Cash });
    }

    private sealed class SignalsTransport(ulong local) : IStudioRoomTransport
    {
        public ulong LocalId => local;
        public ulong HostId => 1;
        public string Address => "signals-memory";
        public string Kind => "lan";
        public bool Connected => true;
        public event Action Opened { add { } remove { } }
        public event Action<ulong, byte[]> Received { add { } remove { } }
        public event Action<ulong> PeerLeft { add { } remove { } }
        public event Action<string> Failed { add { } remove { } }
        public List<(ulong Peer, byte[] Bytes)> Packets { get; } = new();
        public void Pump() { }
        public bool Send(ulong target, byte[] bytes) { Packets.Add((target, bytes)); return true; }
        public void SetJoinable(bool joinable) { }
        public void Dispose() { }
    }

    private void ProbeSignalHandshake()
    {
        var type = typeof(StudioMultiplayer);
        void Set(StudioMultiplayer node, string field, object value) => type.GetField(field, SignalsPrivate)!.SetValue(node, value);
        void Deliver(StudioMultiplayer node, ulong sender, byte[] bytes) =>
            type.GetMethod("OnReceived", SignalsPrivate)!.Invoke(node, [sender, bytes]);
        static byte[] Wire(StudioMessage message) => JsonSerializer.SerializeToUtf8Bytes(message);
        using var host = new StudioMultiplayer();
        using var guest = new StudioMultiplayer();
        using var hostWire = new SignalsTransport(1);
        using var guestWire = new SignalsTransport(2);
        Set(host, "_hosting", true);
        Set(host, "_transport", hostWire);
        Set(host, "_peerName", "Signals host");
        Set(guest, "_transport", guestWire);
        type.GetMethod("OnOpened", SignalsPrivate)!.Invoke(host, null);
        byte[] Hello(int version) => Wire(new() { Version = version, Kind = StudioMessageKind.Hello, Name = "Signals guest", Dlc = new() });
        int current = StudioMultiplayer.Protocol;
        Check(current == 6, "update the explicit mixed-version fixture when changing the protocol");
        Deliver(host, 2, Hello(5));
        var rejected = JsonSerializer.Deserialize<StudioMessage>(hostWire.Packets.Single().Bytes);
        Check(rejected is { Kind: StudioMessageKind.Rejected, Version: 6 } && host.State.Players.Count == 1, "new host accepted a 5 Hello");
        hostWire.Packets.Clear();
        Deliver(host, 2, Hello(current));
        var accepted = hostWire.Packets.Single(p => p.Peer == 2).Bytes;
        var legacySnapshot = JsonSerializer.Deserialize<StudioMessage>(accepted);
        legacySnapshot.Version = 5;
        legacySnapshot.State.Players[0].Cash = 777;
        Deliver(guest, 1, Wire(legacySnapshot));
        Check(guest.State == null && (string)type.GetField("_failure", SignalsPrivate)!.GetValue(guest) == "incompatible", "new guest applied a 5 snapshot");
        Set(guest, "_failure", null);
        Deliver(guest, 1, accepted);
        Check(guest.State?.Players.Count == 2 && guest.State.Players[0].Cash == 0 && guest.State.Players[1].Cash == 160,
            "current handshake did not preserve the receiver's wallet and suppress the host wallet");

        var match = (StudioMultiplayerMatch)type.GetField("_match", SignalsPrivate)!.GetValue(host);
        Check(match.Configure(StudioMatchMode.Rivalry, 4) && match.Ready(2, true) && match.Start(1), "planning setup failed");
        Check(match.Submit(1, match.State.Round, new StudioPlan(1, 2, 0)) && match.State.Phase == StudioMatchPhase.Planning,
            "host commitment must not resolve the round before guest is ready");
        byte[] Before() => Wire(new() { Version = 6, Kind = StudioMessageKind.Snapshot, State = match.Observe(2) });
        var baseline = Before();
        match.Find(1).Cash += 999;
        Check(Before().SequenceEqual(baseline) && match.Observe(2).History.Count == 0 && match.Observe(1).Players[0].Cash == match.Find(1).Cash,
            "hidden wallet or pending plan changed the guest wire view");
        Log("signals.handshake", new { current, legacy = 5, rejectedHello = true, rejectedSnapshot = true, currentAccepted = true, equalGuestProjection = true });
    }

    private void ProbeSignalOffice()
    {
        var a = new OfficeCompanyView("seat-a", "Seat A", 0);
        var b = new OfficeCompanyView("seat-b", "Seat B", 400_000);
        var plan = new OfficeProjectPlan("A private project", default, default, 1);
        var project = new OfficeProjectView("p-a", a.Id, plan, 3, 4, 40_000, 44, null, 0, 0, null);
        var desk = new OfficeDeskState([a, b], [], new(), [], [], [], []) {
            Projects = [project], Planning = new([default(GameGenre)], [default(GameTheme)], 1, 6, 40_000)
        };
        const long revision = 7;
        var sections = new Dictionary<string,JsonElement> {
            ["clock"] = JsonSerializer.SerializeToElement(new OfficeClock(1,"00000000000000000000000000000001",revision,3,1990)),
            ["technology"] = JsonSerializer.SerializeToElement(new WorldTechSave(1, []))
        };
        foreach (string section in new[]{"rules", "economy", "studios", "regionalEconomy"})
            sections[section] = JsonSerializer.SerializeToElement(new { });
        OfficeFrame FrameFor(string viewer, OfficeDeskState source)
        {
            sections["desk"] = JsonSerializer.SerializeToElement(source);
            return OfficeFrame.Pack(revision, 0, GameManager.ObserveOfficeSections(sections, viewer));
        }
        OfficeView OpenFrame(OfficeFrame frame) => new(OfficeFrame.Unpack(frame.Bytes), frame.Revision);
        var anonymous = OpenFrame(FrameFor(null, desk));
        var owned = OpenFrame(FrameFor(a.Id, desk));
        var peer = FrameFor(b.Id, desk);
        var peerCashChanged = FrameFor(b.Id, desk with { Companies = [a with { Cash = 777_777 }, b] });
        var peerProjectChanged = FrameFor(b.Id, desk with { Projects = [project with { Plan = plan with { Name = "Different hidden project" } }] });
        Check(anonymous.Desk.Companies.All(company => company.Cash == null) && anonymous.Desk.Projects.Length == 0,
            "unassigned visitor received private cash or project");
        Check(owned.Desk.Companies[0].Cash == 0 && owned.Desk.Companies[1].Cash == null && owned.Desk.Projects.Single().Id == project.Id,
            "own true zero, third-party unknown, or own plan not preserved after compression");
        Check(peer.Bytes.SequenceEqual(peerCashChanged.Bytes) && peer.Bytes.SequenceEqual(peerProjectChanged.Bytes) &&
            OpenFrame(peer).Desk.Companies[1].Cash == 400_000, "other-seat data changed the wire projection");
        using var guest = new StudioMultiplayer();
        using var wire = new SignalsTransport(2);
        var type = typeof(StudioMultiplayer);
        type.GetField("_transport", SignalsPrivate)!.SetValue(guest, wire);
        var receive = type.GetMethod("ReceiveOfficeHost", SignalsPrivate)!;
        void Deliver(OfficePacket packet) => receive.Invoke(guest, [packet]);
        void ReceiveFrame(OfficeFrame frame)
        {
            for (int offset = 0; offset < frame.Bytes.Length; offset += OfficeFrame.Chunk) {
                int size = Math.Min(OfficeFrame.Chunk, frame.Bytes.Length - offset);
                Deliver(new(OfficeWireKind.Chunk, frame.Revision, frame.Base, offset / OfficeFrame.Chunk, frame.Bytes.Length,
                    frame.Digest, frame.Bytes.AsSpan(offset, size).ToArray()));
            }
        }
        ReceiveFrame(FrameFor(null, desk));
        Deliver(new(OfficeWireKind.Seat, Id: anonymous.Clock.Campaign, Value: a.Id));
        Check(guest.OfficeSelf == a.Id && !guest.CanSubmitOfficeProject, "seat notice unlocked private operation before its baseline");
        wire.Packets.Clear();
        Check(!guest.SubmitOfficeProject("Private proposal", default, default, 1) && !guest.SubmitOfficePublication(project.Id),
            "pre-baseline project command was accepted");
        guest.SubmitOffice(OfficeVerb.License, b.Id, "example-tech", 1);
        Check(wire.Packets.Count == 0, "pre-baseline command crossed the wire");
        ReceiveFrame(FrameFor(a.Id, desk));
        Check(guest.CanSubmitOfficeProject && guest.SharedOffice.Desk.Companies[0].Cash == 0,
            "same-revision private baseline did not unlock the seat with its true zero balance");
        Log("signals.office", new { revision, packedBytes = peer.Bytes.Length, ownerCash = owned.Desk.Companies[0].Cash,
            hiddenCash = owned.Desk.Companies[1].Cash, equalCashControl = true, equalProjectControl = true, privateBaselineGate = true });
    }
}
#endif
