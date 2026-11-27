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
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            var ops = gm.GetNode<LiveOpsSystem>("LiveOpsSystem");
            var cash = Services.ResourceManager;
            typeof(LiveOpsSystem).GetField("_rng", Private).SetValue(ops, new AlwaysHit());
            object Call(string method, params object[] args) => typeof(GameManager)
                .GetMethod(method, Private, args.Select(arg => arg.GetType()).ToArray()).Invoke(gm, args);
            async Task Reload(string path, Action beforeFree = null)
            {
                Call("LoadGame", path);
                Call("ClearHUD");
                beforeFree?.Invoke();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Call("BuildHUD");
            }
            Panel[] Attacks() => gm.UiLayer.GetChildren().OfType<Panel>()
                .Where(p => !p.IsQueuedForDeletion() && p.GetChildren().OfType<Label>().Any(l => l.Text.Contains("DDoS"))).ToArray();
            Button Option(int i) => Attacks().Single().GetChildren().OfType<Button>().ElementAt(i);
            static void Press(Button b) => b.EmitSignal(BaseButton.SignalName.Pressed);
            void Advance(int months)
            {
                for (int i = 0; i < months; i++) { gm.GameMonth++; ops.MonthlyUpdate(); }
            }
            void Release(string name, int sales)
            {
                var p = new GameProject { Name = name, Sales = sales };
                Services.GameDevManager.CompletedProjects.Add(p);
                ops.InitGameMetrics(p);
            }

            const string pending = "user://qa-ddos-pending.json", done = "user://qa-ddos-done.json", legacy = "user://qa-ddos-old.json";
            Release("Small", 8000);
            Advance(1);
            Check(Attacks().Length == 0, "low DAU triggered a DDoS");
            Release("Game A", 120000); Release("Game B", 120000);
            Advance(12);
            Check(Attacks().Length == 1, "attacks stacked across titles or months");
            Check(Attacks()[0].GetChildren().OfType<Label>().Any(l => l.Text.Contains("Game A")), "missing affected title");
            Call("SaveGame", pending);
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
                Check(ops.GameMetrics.Count == 0, "cross-slot catalogue leak");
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
            GD.Print("DDOS PASS"); GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr($"DDOS FAIL: {ex}"); GetTree().Quit(1); }
    }
}
#endif
