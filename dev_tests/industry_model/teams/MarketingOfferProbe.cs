using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// Each case runs in a different disposable profile. Never alter the original checkpoints.
public partial class MarketingOfferProbe : Node
{
    private const string Slot = "user://marketing-input.json";
    private const string Keyed = ".godot/industry_longrun/r41-1980-save48/checkpoint.json";
    private const string Unkeyed = ".godot/industry_longrun/091c532a4b9c43829b7aeb37b24a43ff/1980-segmented-036-048/attempt-c286fe796a0b46e989226ae37accb2b7/checkpoint.json";
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameManager game;
    private string mode;
    private static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    private async Task Frames(int count = 8)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private static Button[] Buttons(Node parent, Func<Button, bool> match) =>
        parent.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.IsVisibleInTree() && match(b)).ToArray();
    private async Task Click(Button button)
    {
        var host = button.GetWindow();
        var point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        Check(button.IsVisibleInTree() && !button.Disabled, "button hidden or disabled: " + button.Text);
        var scroller = button.GetParent();
        while (scroller != null)
        {
            if (scroller is ScrollContainer scroll)
            {
                scroll.EnsureControlVisible(button);
                await Frames(4);
                point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
            }
            scroller = scroller.GetParent();
        }
        Check(host.GetVisibleRect().HasPoint(point), "button not scrolled into view: " + button.Text);
        GD.Print($"MARKETING_MOUSE {mode} {button.Text} {point}");
        host.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point, Relative = Vector2.Down * 8 }, true);
        await Frames(3);
        foreach (bool down in new[] { true, false })
        {
            host.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point,
                GlobalPosition = point, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
            await Frames(3);
        }
        await Frames();
    }
    private static JsonElement ReadFile(string path)
    {
        using var doc = SaveFileIO.Read(path);
        return doc.RootElement.Clone();
    }
    private static string[] Keys(JsonElement data) => data.GetProperty("studioEventMonths").EnumerateObject()
        .Select(item => item.Name).Where(name => name.StartsWith("marketing:", StringComparison.Ordinal)).ToArray();
    private static string Key(GameProject p, int month) => FormattableString.Invariant($"marketing:{p.DesktopId}:{month}");
    private string[] Save(string label)
    {
        string path = $"user://marketing-{label}.json";
        Check(!Godot.FileAccess.FileExists(path), "existing isolated output: " + path);
        var method = typeof(GameManager).GetMethod("SaveGame", Access, null, [typeof(string)], null);
        Check((bool)method.Invoke(game, [path]) && SaveFileIO.Inspect(path, out _, out bool draft) && !draft,
            "official re-save failed: " + path);
        var keys = Keys(ReadFile(path));
        GD.Print($"MARKETING_SAVE {mode} {label} m={game.GameMonth} keys=[{string.Join(",", keys)}]");
        return keys;
    }
    private static string ExpectedWorld(string input, string resaved, string sha)
    {
        // Only the two archived inputs have this documented migration. New saves
        // compare as-is, with no changes to production canonicalization.
        if (sha is not ("15ECF877A9A7B08BECAC14D92989FDB737C65405B5C1BD6E8374676CF1043D57" or
            "9AEC6B32CC2BCB6973A1623A27461C16EDBD1F5D4499286117FF299B3D06CDF0"))
            return IndustryReplayWorld.Hash(input);

        const string projectId = "50572c58805a4ce6b480fe29290f805b";
        const string teamId = "b8fce35f9459490a978ed15101ac2f89";
        const string flag = "SprintPlanningPending";
        var expected = JsonNode.Parse(input);
        var actual = JsonNode.Parse(resaved);
        Check(expected["teams"][0]["desktopId"].GetValue<string>() == teamId &&
            actual["teams"][0]["desktopId"].GetValue<string>() == teamId, "legacy team identity changed");
        Migrate(expected["projects"][0], actual["projects"][0], "/projects/0");
        Migrate(expected["teams"][0]["project"], actual["teams"][0]["project"], "/teams/0/project");
        return IndustryReplayWorld.Hash(expected.ToJsonString());

        static void Migrate(JsonNode oldProject, JsonNode newProject, string path)
        {
            Check(oldProject["desktopId"].GetValue<string>() == projectId &&
                newProject["desktopId"].GetValue<string>() == projectId &&
                oldProject["phase"].GetValue<int>() == (int)DevPhase.Marketing &&
                newProject["phase"].GetValue<int>() == (int)DevPhase.Marketing &&
                oldProject["continuation"][flag]?.GetValue<bool>() == true &&
                newProject["continuation"][flag]?.GetValue<bool>() == false,
                "expected only legacy true→false migration at " + path + "/continuation/" + flag);
            oldProject["continuation"][flag] = false;
            GD.Print("MARKETING_LEGACY_MIGRATION ", path, "/continuation/", flag, " true->false");
        }
    }
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Check(args.Length is 1 or 2, "use <keyed|unkeyed|veto> [isolated-checkpoint.json]");
            mode = args[0];
            var dir = OS.GetUserDataDir().Replace('\\', '/');
            Check(mode is "keyed" or "unkeyed" or "veto", "use keyed, unkeyed, or veto");
            Check(dir.Contains("/.godot/qa-joint/marketing-" + mode + "-", StringComparison.Ordinal), "isolated QA profile required: " + dir);
            var fixtureRoot = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/industry_longrun"));
            var original = Path.GetFullPath(ProjectSettings.GlobalizePath(args.Length == 2
                ? (Path.IsPathRooted(args[1]) || args[1].StartsWith("res://", StringComparison.Ordinal) ? args[1] : "res://" + args[1])
                : "res://" + (mode == "keyed" ? Keyed : Unkeyed)));
            Check(original.StartsWith(fixtureRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                Path.GetExtension(original) == ".json", "input must be an isolated long-run checkpoint");
            var originalHash = SHA256.HashData(File.ReadAllBytes(original));
            var slotPath = ProjectSettings.GlobalizePath(Slot);
            Directory.CreateDirectory(Path.GetDirectoryName(slotPath));
            File.Copy(original, slotPath);
            Check(SaveFileIO.Inspect(Slot, out _, out bool draft) && !draft, "not a valid isolated career");
            var savedKeys = Keys(ReadFile(Slot));
            Check(savedKeys.Length == (mode == "keyed" ? 1 : 0), "unexpected input keys");

            await Frames(2);
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = false;
            GlobalSettings.LoadGame = true;
            GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = Slot;
            StudioSaveLibrary.ActivePath = Slot;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var before = new List<int>();
            int after = 0;
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            ModAPI.RegisterCancelHook(ModAPI.GameHook.BeforeMarketing, () => { before.Add(game.GameMonth); return mode == "veto"; });
            ModAPI.RegisterActionHook(ModAPI.GameHook.AfterMarketing, () => after++);
            game.Paused = true;
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            var dev = game.GetNode<GameDevManager>("GameDevManager");
            for (int i = 0; i < 300 && (game.GameMonth != 48 || dev.Projects.Count == 0); i++) await Frames(1);
            var project = dev.Projects.Single(p => p.Name == "Ledger 002" && !p.IsReleased);
            Check(game.GameMonth == 48 && game.ReplayStreams?.Seed == 1980 && project.Phase == DevPhase.Marketing &&
                project.MarketingSprintMonths == 4 && project.MarketingSprintSpent == 3, "M48 active sprint fixture mismatch");
            string key = Key(project, 48);
            Check(savedKeys.SequenceEqual(Save("immediate")) && (savedKeys.Length == 0 || savedKeys[0] == key) &&
                before.Count == 0 && after == 0, "immediate restore/re-save changed marketing keys or fired a hook");
            using var resavedSlot = SaveFileIO.Read("user://marketing-immediate.json");
            using var originalSlot = SaveFileIO.Read(original);
            string resaved = resavedSlot.RootElement.GetRawText();
            string expectedWorld = ExpectedWorld(originalSlot.RootElement.GetRawText(), resaved, Convert.ToHexString(originalHash));
            string resavedWorld = IndustryReplayWorld.Hash(resaved);
            GD.Print($"MARKETING_WORLD {mode} input={expectedWorld} saved={resavedWorld}");
            Check(expectedWorld == resavedWorld, "immediate re-save changed canonical world");
            await Frames(75);
            Check(before.Count == 0 && after == 0, "waiting frames generated a marketing hook");
            var inboxButton = Buttons(game, b => b.Name == "DesktopInboxButton").Single();
            async Task<Control> OpenInbox()
            {
                await Click(inboxButton);
                var window = game.FindChild("DesktopInbox", true, false) as Control;
                Check(window != null && window.IsVisibleInTree() && window.FindChild("InboxRows", true, false) != null &&
                    Buttons(window, b => b.Name == "InboxMarkAllRead").Length == 1,
                    "mouse did not open the visible desktop notification center");
                return window;
            }
            var inbox = await OpenInbox();
            string title = Loc.TrF("dev.marketing_title", 1).Trim().ReplaceLineEndings(" ");
            Button[] Offers(Control window, string expectedTitle) => Buttons(window,
                b => b.Name == "Summary" && b.AccessibilityName == expectedTitle);
            var offers = Offers(inbox, title);
            GD.Print($"MARKETING_INBOX {mode} visible={inbox.IsVisibleInTree()} matches={offers.Length}");
            if (mode == "keyed")
            {
                Check(offers.Length == 1, "expected one visible marketing row; summaries: " +
                    string.Join(" | ", Buttons(inbox, b => b.Name == "Summary").Select(b => b.AccessibilityName)));
                var summary = offers[0];
                await Click(summary);
                var row = summary.GetParent().GetNode<Control>("Detail");
                Check(summary.ButtonPressed && row.IsVisibleInTree(), "marketing summary did not expand");
                await Click(Buttons(row, b => b.Text == "Details").Single());
                var detail = game.FindChild("StudioEventDetail", true, false) as Control;
                Check(detail != null && detail.IsVisibleInTree(), "mouse did not open marketing detail");
                var action = MarketingAction.Choices[0];
                int price = action.Price(game.GameAdvertisingCostFactor(48));
                var choice = Buttons(detail, b => b.Text == action.PriceLabel(price)).Single();
                float cash = game.ResMgr.Money, hype = project.MarketingHype;
                int spent = project.MarketingSprintSpent;
                double tracked = project.TrackedMarketingSpend ?? 0;
                await Click(choice);
                Check(after == 1 && before.Count == 0 && Math.Abs((cash - game.ResMgr.Money) - price) < .1f &&
                    project.MarketingSprintSpent == spent + 1 && project.MarketingHype > hype &&
                    project.TrackedMarketingSpend == tracked + price, "actual choice did not apply exactly once");
                Check(game.FindChild("StudioEventDetail", true, false) is not Control openDetail ||
                    !openDetail.IsVisibleInTree(), "applied marketing detail did not close");
                inbox = await OpenInbox();
                Check(Offers(inbox, title).Length == 0 && Save("applied").Length == 0, "chosen offer survived in UI or save");
                GD.Print("MARKETING_INBOX keyed applied visible=true matches=0");
                GD.Print($"MARKETING_RESULT paid={price} hype={hype}->{project.MarketingHype} spent={spent}->{project.MarketingSprintSpent} before={before.Count} after={after}");
            }
            else
            {
                Check(offers.Length == 0 && Save("waited").Length == 0 && project.MarketingOfferedMonth != 48,
                    "missing saved offer appeared in the inbox or re-save");
                if (mode == "veto")
                {
                    await Click(Buttons(inbox, b => b.Name == "WindowClose").Single());
                    // Isolated fixture only: rewind the sprint to the last day of its assigned plan.
                    // Finish through production daily planning, not OfferMarketingTurn or a synthetic inbox item.
                    project.Phase = DevPhase.Developing;
                    project.MarketingSprintStarted = false;
                    project.MarketingStartMonth = -1;
                    project.StagePlan = new ProjectStagePlan { Target = PlanTarget.Marketing, PlannerId = -1 };
                    project.StagePlan.WorkDone = GameDevManager.PlanningWork(project) - 1;
                    project.StagePlan.WorkCredit = .999;
                    dev.AdvanceStagePlanningDay();
                    Check(project.Phase == DevPhase.Marketing && project.MarketingSprintSpent == 0 &&
                        before.SequenceEqual(new[] { 48 }) && Save("veto-first").Length == 0, "first completed stage did not veto exactly once");
                    await Frames(75);
                    Check(before.SequenceEqual(new[] { 48 }), "veto retried on later frames");
                    Check(game.AdvanceIndustryOneMonth(), "formal month advance refused in veto fixture");
                    await Frames(75);
                    Check(game.GameMonth == 49 && project.MarketingSprintSpent == 1 &&
                        before.SequenceEqual(new[] { 48, 49 }) && after == 0 && Save("veto-next").Length == 0,
                        "next eligible turn did not veto exactly once without queueing");
                    inbox = await OpenInbox();
                    string vetoTitle = Loc.TrF("dev.marketing_title", project.MarketingSprintMonths - project.MarketingSprintSpent)
                        .Trim().ReplaceLineEndings(" ");
                    Check(Offers(inbox, vetoTitle).Length == 0, "vetoed turn appeared in visible desktop inbox");
                    GD.Print($"MARKETING_VETO months={string.Join(",", before)} after={after} inboxMatches=0");
                }
            }
            Check(originalHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(original))), "original checkpoint changed");
            GD.Print("MARKETING_OFFER_PASS ", mode);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.Print("MARKETING_OFFER_FAIL ", mode, " ", error);
            GetTree().Quit(1);
        }
    }
}
