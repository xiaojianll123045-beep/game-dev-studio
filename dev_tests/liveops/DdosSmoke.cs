#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class DdosSmoke : Node
{
    private sealed class AlwaysHit : Random { public override double NextDouble() => 0; }
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            // A new save asks about the tutorial before the inbox can open any events.
            Button decline = null;
            for (int frame = 0; frame < 60 && decline == null; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                decline = gm.GetNodeOrNull<Control>("TutorialLayer/TutorialOffer")?.FindChild("DeclineTutorial", true, false) as Button;
            }
            Check(decline?.IsVisibleInTree() == true, "new-save tutorial invitation did not appear");
            Press(decline);
            var ops = gm.GetNode<LiveOpsSystem>("LiveOpsSystem");
            var cash = Services.ResourceManager;
            typeof(LiveOpsSystem).GetField("_rng", Private).SetValue(ops, new AlwaysHit());
            object Call(string method, params object[] args) => typeof(GameManager)
                .GetMethod(method, Private, args.Select(arg => arg.GetType()).ToArray()).Invoke(gm, args);
            async Task Reload(string path, Action beforeFree = null)
            {
                Check(gm.ApplySaveSlot(path, false), "could not reload DDoS fixture");
                beforeFree?.Invoke();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            static void Press(Button b) => b.EmitSignal(BaseButton.SignalName.Pressed);
            Button[] Attacks()
            {
                Call("RenderStudioMessages");
                return gm.UiLayer.GetNode<Panel>("StudioDesk/StudioMessages")
                    .FindChildren("*", "Button", true, false).OfType<Button>()
                    .Where(b => b.Text == "◆  " + Loc.Tr("liveops.server_ddos")).ToArray();
            }
            Node AttackCard()
            {
                Press(Attacks().Single());
                return gm.UiLayer.GetChildren().OfType<DragPanel>()
                    .Single(p => p.Visible && !p.IsQueuedForDeletion() && p.Name.ToString().Contains("StudioEventDetail"));
            }
            Button Option(int i) => AttackCard().FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(b => b.Text == Loc.Tr(i == 0 ? "liveops.buy_protection" : "liveops.ignore_ddos"));
            void Advance(int months)
            {
                for (int i = 0; i < months; i++) { gm.GameMonth++; ops.MonthlyUpdate(); }
            }
            GameProject Release(string name, int sales, bool online = true)
            {
                var p = new GameProject { Name = name, Sales = sales, IsReleased = true, OnlineServices = online, Phase = DevPhase.Released, OriginalReleaseMonth = gm.GameMonth };
                Services.GameDevManager.CompletedProjects.Add(p);
                ops.InitGameMetrics(p);
                return p;
            }

            const string pending = "user://qa-ddos-pending.json", done = "user://qa-ddos-done.json", legacy = "user://qa-ddos-old.json";
            var host = Services.ServerManager;
            var offline = Release("Offline", 120000, false);
            var waiting = Release("Waiting", 120000);
            Advance(1); Check(host.HasNoServer && Attacks().Length == 0, "online release without equipment attacked");
            waiting.OnlineServices = false;
            Check(host.UpgradeServer(), "could not buy test server");
            Advance(1); Check(Attacks().Length == 0 && !offline.OnlineServices, "equipment enabled an offline game");
            Release("Small", 8000);
            Advance(1);
            Check(Attacks().Length == 0, "low DAU triggered a DDoS");
            Release("Game A", 120000); Release("Game B", 120000);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Advance(12);
            Check(!gm.UiLayer.GetChildren().OfType<DragPanel>().Any(p => p.Visible && p.Name == "StudioEventDetail"),
                "an attack opened a window without player input");
            Check(Attacks().Length == 1, "attacks stacked across titles or months");
            Check(AttackCard().FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text.Contains("Game A")), "missing affected title");
            Call("SaveGame", pending);
            var invalid = JsonNode.Parse(FileAccess.GetFileAsString(pending)).AsObject();
            invalid["server"]["Tier"] = 0;
            using (var f = FileAccess.Open(legacy, FileAccess.ModeFlags.Write)) f.StoreString(invalid.ToJsonString());
            await Reload(legacy); ops.RestorePendingChoice();
            Check(Attacks().Length == 0 && host.HasNoServer, "pending attack restored without hardware");
            await Reload(pending);
            var active = Services.GameDevManager.CompletedProjects.Single(p => p.Name == "Game A");
            var beforeOff = Option(0);
            Check(host.SetOnline(active, false) && Attacks().Length == 0, "disabled title kept its pending attack");
            var beforeCash = cash.Money; Press(beforeOff);
            Check(cash.Money == beforeCash, "stale attack charged an offline game");
            await Reload(pending);
            var stale = Option(1);
            await Reload(pending, () => Press(stale));
            ops.RestorePendingChoice();
            Check(Attacks().Length == 1, "pending attack was lost, duplicated, or resolved by an old button");
            cash.Money = 0;
            var paid = Option(0);
            Press(paid);
            Check(Attacks().Length == 1, "unaffordable protection resolved the attack");
            cash.Money = 80000;
            float prevCost = ops.GameMetrics["Game A"].OpCost;
            paid = Option(0);
            Press(paid); Press(paid);
            Check(Attacks().Length == 0 && cash.Money == 50000 && ops.GameMetrics["Game A"].OpCost == prevCost + 5000, "paid resolution double-settled");
            Call("SaveGame", done);
            await Reload(done);
            Check(ops.GameMetrics["Game A"].OpCost == prevCost + 5000, "saved protection lost");
            Advance(18);
            Check(Attacks().Length == 0, "resolved attack returned");
            await Reload(pending);
            var ignore = Option(1);
            var metrics = ops.GameMetrics["Game A"];
            float dau = metrics.DAU, balance = cash.Money;
            Press(ignore); Press(ignore);
            Check(metrics.DAU == dau * 0.9f && balance == cash.Money && Attacks().Length == 0, "ignore resolution double-settled");
            Advance(12);
            Check(Attacks().Length == 0, "ignored attack returned");

            var old = JsonNode.Parse(FileAccess.GetFileAsString(pending)).AsObject();
            old.Remove("liveOps");
            async Task LoadLegacy()
            {
                using (var f = FileAccess.Open(legacy, FileAccess.ModeFlags.Write)) f.StoreString(old.ToJsonString());
                await Reload(legacy);
                Check(ops.GameMetrics.Count == Services.GameDevManager.CompletedProjects.Count &&
                    ops.GameMetrics.Values.All(m => m.LastReceipt == null && !m.Paused), "legacy catalogue inherited a settlement from another slot");
                Release("Next release", 120000); Advance(1);
            }
            await LoadLegacy();
            Check(Attacks().Length == 0, "old released catalogue got another attack");
            old["completed"] = new JsonArray(); old["triggeredEvents"] = new JsonArray("ddos");
            await LoadLegacy();
            Check(Attacks().Length == 0, "old story attack ignored by migration");
            old["triggeredEvents"] = new JsonArray();
            await LoadLegacy();
            Check(Attacks().Length == 1, "studio without releases inherited another slot's history");
            // Exhaust the real release story pool, including the legacy DDoS event ID from data packs.
            // A detached story picker returns its titles without opening unrelated dialogs.
            var target = Services.GameDevManager.CompletedProjects.Last();
            target.NetworkScore = 80; target.MonthsSpent = 4;
            var eventData = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>>(
                "{\"id\":\"ddos\",\"title\":\"Test DDoS\",\"description\":\"Test event\"}");
            EventModDB.CustomEvents.Add(eventData);
            var crisis = gm.GetNode<CrisisEventTree>("CrisisEventTree");
            typeof(CrisisEventTree).GetField("_rng", Private).SetValue(crisis, new AlwaysHit());
            var pool = crisis.GetCrisisPool();
            var feature = pool.Single(node => node.Id == "feature_creep_1");
            var outage = pool.Single(node => node.Id == "server_crash_1");
            var conditions = new GameProject { Scale = .5f, NetworkScore = 1, MonthsSpent = 3, BugCount = 21 };
            foreach (var (progress, expected) in new[] { (.29f, false), (.30f, false), (.31f, true), (.69f, true), (.70f, false), (.8f, false) })
            {
                conditions.DevProgress = progress;
                Check(feature.Evaluate(conditions) == expected, $"feature creep progress boundary {progress}");
            }
            Check(!outage.Evaluate(conditions), "positive network score bypassed the minimum month");
            conditions.MonthsSpent = 4;
            Check(outage.Evaluate(conditions), "eligible network did not pass both clauses");
            bool Evaluates(string expression) => new CrisisNode { TriggerCondition = expression }.Evaluate(conditions);
            Check(Evaluates("1 > 0") && Evaluates("bug>20 && scale >= 0.5 && 1==network"), "literal operands and compact conditions");
            foreach (string expression in new[] { "", "1>0 &&", "bogus == 0", "bug>typo", "1=1", "1>0 junk", "NaN<1", "bug>0 || 1>0", "bug>0 && && 1>0" })
                Check(!Evaluates(expression), $"invalid crisis condition passed: {expression}");
            var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
            try {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                Check(Evaluates("0.5 <= scale"), "condition depended on the OS decimal separator");
            } finally { System.Globalization.CultureInfo.CurrentCulture = previousCulture; }
            GD.Print("CRISIS CONDITIONS PASS");
            void EventSources(ServerTier tier, bool enabled, bool attack, bool crash)
            {
                host.CurrentTier = tier; target.OnlineServices = enabled;
                var picker = new StoryEvents();
                for (int i = 0; i < 100; i++)
                {
                    if (picker.PickReleaseEvent(target, Services.GameDevManager) == null) break;
                    if (picker.GetTriggeredEvents().Contains("ddos"))
                        EventModDB.CustomEvents.Remove(eventData); // once is enough; let other candidates drain
                }
                var chosen = picker.GetTriggeredEvents(); picker.Free();
                Check(chosen.Contains("ddos") == attack && chosen.Contains("server_crash") == crash, $"release pool: {tier}, online={enabled}");
                if (!EventModDB.CustomEvents.Contains(eventData)) EventModDB.CustomEvents.Add(eventData);
                crisis.SetTriggeredEvents(new()); crisis.CheckEvents(target, null);
                Check(crisis.GetTriggeredEvents().Contains("server_crash_1") == crash, $"server crisis: {tier}, online={enabled}");
            }
            EventSources(ServerTier.None, true, false, false);
            EventSources(ServerTier.Basic, false, false, false);
            EventSources(ServerTier.Cloud, true, true, false);
            EventSources(ServerTier.Basic, true, true, true);
            EventModDB.CustomEvents.Remove(eventData);
            var chain = crisis.GetCrisisPool().Single(c => c.Id == "server_crash_1");
            var step = typeof(CrisisEventTree).GetMethod("ApplyCrisisChoice", Private);
            gm.GameMonth += 2;
            crisis.CheckEvents(target, null);
            gm.GameMonth += 2;
            crisis.CheckEvents(target, null);
            Check(!crisis.GetTriggeredEvents().Contains("server_chaos_1"), "unanswered parent automatically took the escalation branch");
            target.OnlineServices = false; float staleCash = cash.Money;
            step.Invoke(crisis, new object[]{chain, 0, target, null});
            Check(cash.Money == staleCash, "stale story choice charged offline title");
            target.OnlineServices = true; cash.Money = 90000;
            step.Invoke(crisis, new object[]{chain, 0, target, null}); // specifically queues a follow-up
            target.OnlineServices = false; gm.GameMonth += 2; crisis.CheckEvents(target, null);
            Check(!crisis.GetTriggeredEvents().Contains("server_chaos_1"), "offline title got delayed server crisis");
            GD.Print("EVENTS PASS: no equipment, offline, sufficient capacity, overloaded, stale/delayed choice");
            gm.QueueFree();
            await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
            GD.Print("DDOS PASS"); GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr($"DDOS FAIL: {ex}"); GetTree().Quit(1); }
    }
}
#endif
