using System;
using System.Linq;
using Godot;
using A = InternetAction;
using static InternetPolicy;

public partial class GameManager
{
    internal void OpenInternetDesk()
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("net_desk_title"), new(980, 700), new(480, 340));
        panel.Name = "InternetDesk";
        IndustryWorkspaceTheme.Apply(panel);
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack(); scroll.AddChild(body);
        var desk = new NetworkWorkspace(this, panel, scroll, body);
        desk.Start();
    }

    // One draft per window. No network state, funds or prices are mutated by rendering.
    private sealed class NetworkWorkspace(GameManager gm, Panel panel, ScrollContainer scroll, VBoxContainer body)
    {
        private int tab, generation, scale = 1;
        // Defensive snapshots are not stable identities. Compare only the adapter's revision tokens.
        private (object World, object Market) revision;
        private bool Current => gm.HasIndustryCampaign && revision == gm.InternetRevision;
        private string region = Regions.Contains(gm.HomeRegion) ? gm.HomeRegion : Regions[0], target, focus, receipt, priceRegion;
        private bool failed, editable;
        private void TreeLink(Container parent, string name, string caption, string id, bool primary = false) =>
            Button(parent, name, caption, () => gm.OpenResearchTree(id), primary);
        private A action = A.BuildLocal;
        private InternetAccessKind kind = InternetAccessKind.Internet;
        private InternetState world;
        private InternetMonthInput input;
        private InternetStatus status;
        private int language;
        private static string T(string key) => Loc.Tr("net_desk_" + key);
        private static string Act(A a) => Loc.Tr("net_action_" + a);
        private static string Kind(InternetAccessKind k) => Loc.Tr("net_kind_" + k);
        private static string Money(decimal value) => $"¥{value:N0}";
        private static string Region(string id) => id + " · " + CampusRegionName(id);
        private static string On(bool live) => live ? "✓" : "−";
        private static HFlowContainer Row(Container parent)
        {
            var row = WorkspaceUi.Actions(); parent.AddChild(row); return row;
        }
        private static void Line(Container parent, string value, bool warn = false, string name = null)
        {
            var line = WorkspaceUi.Text(value, color: warn ? WorkspaceUi.Warn : WorkspaceUi.Ink);
            if (name != null) line.Name = name;
            parent.AddChild(line);
        }
        private bool Active => !panel.IsQueuedForDeletion() && gm.IsTopManagementPanel(panel);
        private Godot.Button Button(Container parent, string name, string caption, Action apply, bool primary = false)
        {
            int stamp = generation;
            var button = WorkspaceUi.ActionButton(caption, () => { if (Active && stamp == generation) apply(); }, primary);
            button.Name = "Internet" + name;
            parent.AddChild(button);
            return button;
        }
        internal void Start()
        {
            Render(true);
            var timer = new Timer { WaitTime = .65, Autostart = true };
            timer.Timeout += () =>
            {
                if (!Active || WorkspaceUi.HasPendingButtonPress(body)) return;
                if (world == null || !gm.HasIndustryCampaign) { if (gm.HasIndustryCampaign && gm.InternetWorld != null) Render(); return; }
                var current = gm.InternetInputs();
                if (Current && editable == gm.CanEditInternet && language == Loc.CurrentLang &&
                    current.MonthIndex == input.MonthIndex && current.PlayerEngineers == input.PlayerEngineers &&
                    current.PlayerCapabilities == input.PlayerCapabilities && (tab != 1 || current.PlayerCash == input.PlayerCash)) return;
                receipt = null;
                Render();
            };
            panel.AddChild(timer);
        }
        private void Render(bool top = false)
        {
            int y = top ? 0 : scroll.ScrollVertical;
            var owner = body.GetViewport().GuiGetFocusOwner();
            string key = !top && owner is BaseButton && body.IsAncestorOf(owner) ? owner.Name.ToString() : null;
            generation++;
            WorkspaceUi.Clear(body);
            language = Loc.CurrentLang;
            world = gm.HasIndustryCampaign ? gm.InternetWorld : null;
            if (world == null) { Line(body, T("readonly"), true); return; }
            revision = gm.InternetRevision;
            input = gm.InternetInputs();
            status = InternetEvolution.GetStatus(world);
            editable = gm.CanEditInternet;
            var row = Row(body);
            void Tab(int index, string id, string title) => Button(row, id, T(title), () =>
            {
                tab = index; receipt = null; Render(true);
            }, tab == index);
            Tab(0, "Overview", "overview"); Tab(1, "Orders", "orders"); Tab(2, "Operations", "operations");
            TreeLink(row, "Tree", StorenetText.TechTree, "applied.net.packet");
            if (!editable) Line(body, T("readonly"), true);
            if (status.PlayerProject is { } p)
                Line(body, $"{T("progress")} · {Act(p.Order.Action)} {p.Order.RegionId}   {T("remaining")} {p.RemainingEngineerMonths:N2} {T("staff")}");
            if (tab == 0) Overview(); else if (tab == 1) Orders(); else Operations();
            if (key != null && body.FindChild(key, true, false) is BaseButton { Disabled: false } next) next.GrabFocus();
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, y);
        }
        private string Site(InternetNetwork n)
        {
            var actor = world.Actors.FirstOrDefault(a => a.Id == n.OwnerId);
            string owner = actor == null ? Loc.Tr("comp.player_tag") : Loc.Tr("net_actor_" + actor.Kind) + " " + (world.Actors.IndexOf(actor) + 1);
            return $"#{world.Networks.IndexOf(n) + 1}  {n.RegionId} · {owner} {On(n.Active)}";
        }
        private string Endpoint(string id) => Site(world.Networks.First(n => n.Id == id));
        private void Overview()
        {
            var card = WorkspaceUi.Card(body, rail: WorkspaceUi.Accent);
            void Standard(string name, int amount, int total)
            {
                Line(card, $"{name}   {amount:N0} / {total:N0}");
                card.AddChild(WorkspaceUi.Progress((double)amount / total));
            }
            Standard(T("standard"), status.OpenProtocolProgress, OpenStandardWork);
            Line(card, $"{StorenetText.Contribution} · {world.PlayerStandardEngineerMonths:N2} {T("staff")}");
            Standard("WWW", world.WebProgress, WebStandardWork);
            Line(card, $"{T("implementations")} {status.IndependentImplementations}   ·   {T("connected")} {status.InterconnectedNetworks}   ·   WWW × {status.WebServices}");
            var market = gm.PreviewInternetEconomy();
            var sites = world.Networks.Select(n => new InternetBoard.Site(n.Id, n.RegionId, n.Active, n.OwnerId == PlayerId, Site(n))).ToArray();
            var live = world.Networks.Where(n => n.Active).Select(n => n.Id).ToHashSet();
            var routes = world.Links.Select(l => new InternetBoard.Route(l.A, l.B, l.Active && live.Contains(l.A) && live.Contains(l.B))).ToArray();
            if (!sites.Any(s => s.Id == focus)) focus = sites.FirstOrDefault(s => s.Player)?.Id ?? sites.FirstOrDefault()?.Id;
            void Select(string id) { focus = id; Render(); }
            var board = new InternetBoard { SelectSite = Select };
            board.Bind(sites, routes, Regions.ToArray(), focus);
            card.AddChild(board);
            if (focus == null) Line(card, T("empty"));
            else
            {
                Line(card, T("legend"));
                var node = world.Networks.First(n => n.Id == focus);
                WorkspaceUi.Heading(card, Site(node), $"{node.RouterMbps:G4} Mbps · {Kind(node.Kind)} · {Act(A.ImplementOpen)} {On(node.OpenImplementation)} · WWW {On(node.WebService)}");
                var peers = world.Links.Where(l => l.A == focus || l.B == focus).ToArray();
                Line(card, $"{T("partners")} × {peers.Length}");
                var routesByLink = (market.Network ?? gm.PreviewInternetInfrastructure()).Routes.ToDictionary(x => x.LinkId);
                foreach (var link in peers)
                {
                    string other = link.A == focus ? link.B : link.A;
                    Line(card, $"↔ {Endpoint(other)} · {link.Mbps:G4} Mbps", !link.Active || !live.Contains(other) || !node.Active);
                    if (link.OwnerId == PlayerId && routesByLink.TryGetValue(link.Id, out var route))
                        Line(card, $"{Loc.Tr("net_infra_link_" + route.Kind)} · {route.LoadMbps:G4} / {route.CapacityMbps:G4} Mbps · RTT ≥ {route.BaseRoundTripMilliseconds:N1} ms", route.LoadMbps > route.CapacityMbps);
                }
                var choices = Row(card);
                for (int i = 0; i < sites.Length; i++)
                {
                    var site = sites[i];
                    Button(choices, "Site" + i, site.Description, () => Select(site.Id), site.Id == focus);
                }
            }
            WorkspaceUi.Heading(body, T("coverage") + " · " + T("forecast"));
            foreach (var r in market.Regions)
            {
                double ratio = r.AccountsWithDevice > 0 ? (double)r.InternetAccounts / r.AccountsWithDevice : 0;
                var area = WorkspaceUi.Card(body);
                WorkspaceUi.Heading(area, $"{Region(r.RegionId)}   {ratio:P1}");
                area.AddChild(WorkspaceUi.Progress(ratio));
                Line(area, $"{T("accounts")} {r.AccountsWithDevice:N0}   ·   {Kind(InternetAccessKind.Internet)} {r.InternetAccounts:N0}   ·   WWW {r.WebAccounts:N0}   ·   {Kind(InternetAccessKind.Proprietary)} {r.ConnectedAccounts - r.InternetAccounts:N0}");
                Line(area, $"{T("unserved")} {r.UnservedAccounts:N0}", r.UnservedAccounts > 0);
                Button(Row(area), "Build" + r.RegionId, T("orders"), () => { region = r.RegionId; target = null; tab = 1; Render(true); });
            }
        }

        private void Orders()
        {
            var card = WorkspaceUi.Card(body);
            var actions = Row(card);
            foreach (var a in Enum.GetValues<A>())
                Button(actions, "Pick" + a, Act(a), () => { action = a; target = null; receipt = null; Render(); }, a == action);
            bool global = action is A.PublishOpenProtocol or A.CancelOrder;
            bool manage = action is A.PauseAsset or A.ResumeAsset;
            if (!global)
            {
                var regions = Row(card);
                foreach (string id in Regions)
                    Button(regions, "Region" + id, Region(id), () => { region = id; target = null; receipt = null; Render(); }, region == id);
            }
            bool strategic = action is A.BuildLocal or A.LaunchAccess or A.ExpandAccess;
            bool chooseKind = strategic || action is A.PauseRetailAccess or A.ResumeRetailAccess;
            if (chooseKind)
            {
                var branch = Row(card);
                foreach (var k in Enum.GetValues<InternetAccessKind>())
                    Button(branch, "Kind" + k, Kind(k), () => { kind = k; receipt = null; Render(); }, kind == k);
            }
            if (manage || action is A.PeerOpen or A.BuildBackbone)
            {
                var options = world.Networks.Where(n => manage ? n.OwnerId == PlayerId && n.RegionId == region :
                    action == A.PeerOpen ? n.OwnerId != PlayerId && n.RegionId == region : n.OwnerId != PlayerId || n.RegionId != region)
                    .Select(n => (n.Id, Title: Site(n))).ToList();
                if (manage)
                {
                    var own = world.Networks.FirstOrDefault(n => n.OwnerId == PlayerId && n.RegionId == region);
                    if (own != null) options.AddRange(world.Links.Where(l => l.OwnerId == PlayerId && (l.A == own.Id || l.B == own.Id))
                        .Select(l => (l.Id, $"{Endpoint(l.A)} ↔ {Endpoint(l.B)} {On(l.Active)}")));
                }
                if (!options.Any(o => o.Id == target)) target = options.FirstOrDefault().Id;
                var partners = Row(card);
                int index = 0;
                foreach (var o in options)
                    Button(partners, "Target" + index++, o.Title, () => { target = o.Id; receipt = null; Render(); }, target == o.Id);
            }
            bool upgrade = action is A.UpgradeRouter or A.ExpandInternationalGateway or A.DeployCache;
            bool scalable = strategic || upgrade || action is A.BuildBackbone or A.PeerOpen;
            if (scalable)
            {
                var sizes = Row(card);
                foreach (int level in Enumerable.Range(1, InternetEvolution.MaxScale))
                {
                    string value = action switch
                    {
                        A.BuildLocal => $"{InternetEvolution.Router(level):G5} Mbps",
                        A.LaunchAccess or A.ExpandAccess => $"{T("capacity")} {InternetEvolution.Lines(level):N0}",
                        A.UpgradeRouter => $"+{NetworkInfrastructure.RouterUpgradeMbps(level):G5} Mbps",
                        A.ExpandInternationalGateway => $"+{NetworkInfrastructure.GatewayUpgradeMbps(level):G5} Mbps",
                        A.DeployCache => $"{NetworkInfrastructure.CacheStorageGb(level):G5} GB · {NetworkInfrastructure.CacheThroughputMbps(level):G5} Mbps",
                        _ => $"{InternetEvolution.LinkRate(level):G5} Mbps"
                    };
                    Button(sizes, "Scale" + level, value, () => { scale = level; receipt = null; Render(); }, scale == level);
                }
            }
            var order = new InternetOrder(action, global ? null : region, target, chooseKind ? kind : InternetAccessKind.Internet, scalable ? scale : 1);
            var q = InternetEvolution.Quote(world, order, input);
            var detail = WorkspaceUi.Card(body, rail: q.Allowed ? WorkspaceUi.Accent : WorkspaceUi.Warn);
            WorkspaceUi.Heading(detail, Act(action), T("risk"));
            Line(detail, $"{T("cash")} {Money(input.PlayerCash)}   ·   {Loc.Tr("ui.employees")} {input.PlayerEngineers:N2}");
            if (q.Reserve != 0 || q.EngineerMonths != 0)
            {
                Line(detail, $"{T("cost")} {Money(q.Capex)}   ·   {T("upkeep")} {Money(q.MonthlyInfrastructureOpex)}   ·   {q.EngineerMonths} {T("staff")}");
                Line(detail, $"{T("reserve")} {Money(q.Reserve)}", q.Reserve > input.PlayerCash);
            }
            if (q.Allowed && (scalable || manage || action is A.PauseRetailAccess or A.ResumeRetailAccess))
            {
                var economy = gm.PreviewInternetEconomy();
                var current = economy.Network ?? gm.PreviewInternetInfrastructure();
                var completed = gm.PreviewInternetOrderEconomy(order);
                var forecast = completed.Network ?? gm.PreviewInternetInfrastructure(order);
                var own = completed.Providers.Where(p => p.OwnerId == PlayerId).Select(p => p.ProviderId).ToHashSet();
                Line(detail, $"{T("forecast")} · {T("upkeep")} {Money(status.PlayerInfrastructureOpex)} → {Money(q.ProjectedInfrastructureOpex)}", name: "InternetProjectedUpkeep");
                foreach (var previous in economy.Providers.Where(p => p.OwnerId == PlayerId && !own.Contains(p.ProviderId)))
                    Line(detail, Region(previous.RegionId) + " · " + Kind(previous.Kind) + " → " + Act(action));
                foreach (var next in forecast.Providers.Where(p => own.Contains(p.ProviderId)))
                {
                    var prior = current.FindProvider(next.ProviderId);
                    if (next.RegionId != region && prior == next) continue;
                    string effect = prior == null ? T("forecast") + " · " + Experience(next) : Experience(prior, next);
                    Line(detail, Region(next.RegionId) + " · " + Kind(next.Kind) + " · " + effect);
                }
            }
            var reason = target == null && (action is A.PeerOpen or A.BuildBackbone) ? InternetBlock.NeedIndependentPeer : q.Block;
            Line(detail, Loc.Tr("net_block_" + reason), !q.Allowed, "InternetBlock");
            if (receipt != null) Line(detail, receipt, failed, "InternetReceipt");
            var row = Row(detail);
            foreach (var cap in Enum.GetValues<InternetCapability>())
            {
                string id = TechnologyId(cap);
                if (id == null || !q.RequiredTechnology.HasFlag(cap)) continue;
                bool known = input.PlayerCapabilities.HasFlag(cap);
                TreeLink(row, "Tech" + cap, On(known) + " " + Loc.Tr("tech." + id), id, !known);
            }
            Button(row, "Submit", Loc.Tr("ui.confirm") + " · " + Act(action), () =>
            {
                var now = gm.CanEditInternet && Current ? gm.InternetInputs() : null;
                bool valid = now != null && now.MonthIndex == input.MonthIndex &&
                    InternetEvolution.Quote(gm.InternetWorld, order, now) == q;
                InternetQuote actual = null;
                failed = !valid || !gm.TryInternetOrder(order, out actual);
                receipt = Act(action) + " · " + (!failed ? T("accepted") : actual is { Allowed: false } ? Loc.Tr("net_block_" + actual.Block) : T("changed"));
                if (!failed && q.Reserve > 0) receipt += $" · {T("reserve")} {Money(q.Reserve)}";
                Render();
            }, true).Disabled = !editable || !q.Allowed;
        }

        private static string Limit(InternetCapacityBottleneck limit) => Loc.Tr(limit switch
        {
            InternetCapacityBottleneck.AccessLines => "net_market_bottleneck_access_lines",
            InternetCapacityBottleneck.Backbone => "net_market_bottleneck_backbone",
            InternetCapacityBottleneck.AccessAndBackbone => "net_market_bottleneck_access_and_backbone",
            _ => "net_market_bottleneck_none"
        });
        private static void CashFlow(Container card, decimal revenue, decimal expense)
        {
            Line(card, $"{T("income")} {Money(revenue)}  −  {T("upkeep")} {Money(expense)}   ·   {T("net")} {Money(revenue - expense)}", revenue < expense);
        }
        private static string Experience(NetworkProviderExperience p, NetworkProviderExperience next = null)
        {
            string Compare(Func<NetworkProviderExperience, string> read) => next == null ? read(p) : read(p) + " → " + read(next);
            return Compare(x => Loc.Tr("net_infra_bottleneck_" + x.Bottleneck)) + " · RTT " + Compare(x => $"{x.RoundTripMilliseconds:N1} ms") +
                " · " + CapacityLabel("peak") + " " + Compare(x => $"{x.PeakLoadRatio:P1}") +
                "\n" + CapacityLabel("download") + " " + Compare(x => $"{x.DownloadMbps:G4} Mbps") +
                " · " + CapacityLabel("cache") + " " + Compare(x => $"{x.CacheHitShare:P1}") +
                "\n" + CapacityLabel("interactive") + " " + Compare(x => $"{x.InteractiveQuality:P1}") +
                " · " + CapacityLabel("transfer") + " " + Compare(x => $"{x.DownloadQuality:P1}");
        }
        private void Operations()
        {
            var market = gm.PreviewInternetEconomy();
            var infrastructure = market.Network ?? gm.PreviewInternetInfrastructure();
            var providers = market.Providers.Where(p => p.OwnerId == PlayerId).ToArray();
            var summary = WorkspaceUi.Card(body, rail: WorkspaceUi.Accent);
            WorkspaceUi.Heading(summary, T("operations") + " · " + T("forecast"), T("risk"));
            CashFlow(summary, providers.Sum(p => p.Revenue), providers.Sum(p => p.OperatingCost) + status.PlayerInfrastructureOpex);
            Line(summary, $"{T("overview")} · {T("upkeep")} {Money(status.PlayerInfrastructureOpex)}");
            if (gm.InternetMarket?.LastSnapshot is { } last)
            {
                var own = last.Providers.Where(p => p.OwnerId == PlayerId).ToArray();
                WorkspaceUi.Heading(summary, T("actual") + " · " + Act(A.LaunchAccess));
                CashFlow(summary, own.Sum(p => p.Revenue), own.Sum(p => p.OperatingCost));
            }
            if (providers.Length == 0)
            {
                Line(summary, T("empty"));
                Button(Row(summary), "Launch", Act(A.LaunchAccess), () => { action = A.LaunchAccess; target = null; receipt = null; tab = 1; Render(true); });
            }
            int index = 0;
            foreach (var p in providers)
            {
                var card = WorkspaceUi.Card(body);
                WorkspaceUi.Heading(card, Region(p.RegionId) + " · " + Kind(p.Kind), Limit(p.Bottleneck));
                Line(card, $"{T("users")} {p.Subscribers:N0} / {T("capacity")} {p.EffectiveCapacity:N0}   ·   {Act(A.ExpandAccess)} × {p.AccessLines:N0}   ·   {p.BackboneMbps:G4} Mbps");
                CashFlow(card, p.Revenue, p.OperatingCost);
                if (infrastructure.FindProvider(p.ProviderId) is {} experience)
                {
                    Line(card, Experience(experience), experience.PeakLoadRatio > 1, "InternetExperience" + index);
                    var fixes = Row(card);
                    void Plan(A choice) => Button(fixes, "Plan" + index + choice, Act(choice), () => {
                        action = choice; region = p.RegionId; kind = p.Kind; scale = 1;
                        target = null; receipt = null; tab = 1; Render(true);
                    });
                    switch (experience.Bottleneck)
                    {
                        case NetworkBottleneck.LastMile: Plan(A.ExpandAccess); break;
                        case NetworkBottleneck.Exchange: Plan(A.PeerOpen); break;
                        case NetworkBottleneck.Router: Plan(A.UpgradeRouter); break;
                        case NetworkBottleneck.Backbone: Plan(A.BuildBackbone); Plan(A.DeployCache); break;
                        case NetworkBottleneck.InternationalGateway: Plan(A.ExpandInternationalGateway); Plan(A.DeployCache); break;
                    }
                }
                Line(card, $"{T("price")} {Money(p.MonthlyPrice)}   ·   {Money(InternetEconomy.MinMonthlyPrice)} – {Money(InternetEconomy.MaxMonthlyPrice)}");
                if (receipt != null && priceRegion == p.ProviderId) Line(card, receipt, failed, "InternetReceipt");
                var row = Row(card);
                var price = new SpinBox { Name = "InternetPrice" + index, MinValue = InternetEconomy.MinMonthlyPrice,
                    MaxValue = InternetEconomy.MaxMonthlyPrice, Step = 1, Value = p.MonthlyPrice, Prefix = "¥", Editable = editable };
                row.AddChild(price);
                Button(row, "ApplyPrice" + index++, Loc.Tr("ui.confirm") + " · " + T("price"), () =>
                {
                    price.Apply();
                    long value = (long)price.Value;
                    failed = !gm.CanEditInternet || !Current || gm.InternetInputs().MonthIndex != input.MonthIndex ||
                        !gm.PreviewInternetEconomy().Providers.Contains(p) || !gm.TrySetInternetAccessPrice(p.ProviderId, p.RegionId, value);
                    priceRegion = p.ProviderId;
                    receipt = Region(p.RegionId) + " · " + (failed ? T("changed") : T("accepted") + " · " + Money(value));
                    Render();
                }, true).Disabled = !editable;
            }
        }
    }
}
