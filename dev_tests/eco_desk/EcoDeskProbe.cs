#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class EcoDeskProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = OS.GetEnvironment("APPDATA");
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless" ||
                !Path.IsPathFullyQualified(profile) || Path.GetFullPath(profile) != Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/eco-desk-qa")) ||
                !Path.GetFullPath(OS.GetUserDataDir()).StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Isolation required");
            const string slot = "user://checkpoint.json";
            bool old = OS.GetCmdlineUserArgs().Contains("m12");
            if (old && (!SaveFileIO.Inspect(slot, out _, out bool draft) || draft)) throw new InvalidOperationException("Missing isolated M12");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = !old;
            GlobalSettings.LoadGame = old;
            GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = old ? slot : "";
            StudioSaveLibrary.ActivePath = old ? slot : null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            if (!old) game.SetIndustryReplaySeed(701);
            game.Founder.HasCreated = !old;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!game.ProducerAvailable || game.GameMonth != (old ? 12 : 0)) throw new InvalidOperationException("Wrong opening " + game.GameMonth);
            if (OS.GetCmdlineUserArgs().Contains("language")) await game.EcoCompareLanguageScene();
            else await game.EcoDeskProbe();
            GD.Print("ECO_DESK_PASS month=" + game.GameMonth);
            GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PrintErr("ECO_DESK_FAIL " + ex); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    private void EcoDispatchUi()
    {
        foreach (bool mixed in new[] { false, true })
        {
            var undo = IndustryKernelMonthUndo.Begin(this);
            try
            {
                var plan = EcoCostPrepareSample(mixed);
                var plans = EcoCostSnapshot().Plans;
                int index = Array.FindIndex(plans, p => p.Id == plan.Id);
                ShowExecutiveDesk(9);
                void Press(string id)
                {
                    if (_executiveWindow.FindChild(id, true, false) is not Button b || b.Disabled || !b.IsVisibleInTree())
                        throw new InvalidOperationException("Dispatch missing " + id);
                    b.EmitSignal(BaseButton.SignalName.Pressed);
                }
                int Teams() => _teamMgr.Teams.Count(t => t.CurrentProject != null);
                int Orders() => _devMgr.Projects.Sum(p => p.Commissions.Count);
                var money = _res.Money;
                int teams = Teams(), orders = Orders();
                Press("Plan" + index); Press("ExecuteCost"); Press("Cancel");
                if (_res.Money != money || teams != Teams() || orders != Orders()) throw new InvalidOperationException("Cancel");
                Press("ExecuteCost"); Press("Confirm");
                if (Teams() != teams + (mixed ? 0 : 1) || Orders() != orders + (mixed ? 1 : 0)) throw new InvalidOperationException("Dispatch failed " + plan.Id);
                var after = _res.Money;
                if (TryExecuteEcoCost(plan, out string reason) || _res.Money != after || Orders() != orders + (mixed ? 1 : 0)) throw new InvalidOperationException("Retry");
                GD.Print($"ECO_DISPATCH id={plan.Id} cancel=ok before={money} after={after} quote={plan.Upfront} teams={Teams()} orders={Orders()} retry={reason}");
            }
            finally { undo.Restore(); undo.Release(); }
        }
    }

    internal async Task EcoDeskProbe()
    {
        if (OS.GetCmdlineUserArgs().Contains("dispatch")) { EcoDispatchUi(); return; }
        static void Check(bool ok, string detail) { if (!ok) throw new InvalidOperationException(detail); }
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        T Find<T>(string key) where T : Control => _executiveWindow.FindChild(key, true, false) as T
            ?? throw new InvalidOperationException("Missing " + key);
        void Press(string name)
        {
            var btn = Find<Button>(name);
            Check(btn.IsVisibleInTree() && !btn.Disabled, name);
            btn.EmitSignal(BaseButton.SignalName.Pressed);
        }
        if (OS.GetCmdlineUserArgs().Contains("crisis"))
        {
            BlackSwanManager.RestoreReplay(this, [new("economic_crisis", 6, 6, false, 0, new(), false, 2)]);
            for (int i = 0; i < 180 && !Alive(_studioEventDetail); i++) await Frame();
            for (int i = 0; i < 20; i++) await Frame();
            Check(ImportantEventWaiting && !AdvanceIndustryOneMonth() && GameMonth == 0, "urgent gate");
            var panel = _studioEventDetail;
            Check(Alive(panel) && IsTopManagementPanel(panel), "detail");
            GD.Print($"ECO_CRISIS_PANEL key={_openStudioEvent?.Key} title={_openStudioEvent?.Title}");
            Check(_openStudioEvent?.Key == "black_swan:economic_crisis", "wrong event");
            var buttons = panel.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.IsVisibleInTree() && !b.Disabled).ToArray();
            foreach (var b in buttons) GD.Print($"ECO_CRISIS_BUTTON text={b.Text}");
            string expected = Loc.Tr("interface.swan.economic_crisis.option_b");
            var option = buttons.Single(b => (b.Text == expected || b.Text == expected.TrimStart('\ud83d', '\udee1', '\ufe0f', ' ')) ||
                b.GetParent().GetChildren().OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text == Loc.Tr("interface.swan.economic_crisis.detail_b")));
            for (Node node = option.GetParent(); node != null; node = node.GetParent())
                if (node is ScrollContainer scroll) scroll.EnsureControlVisible(option);
            for (int i = 0; i < 20; i++) await Frame();
            var viewport = option.GetViewport();
            var point = option.GetGlobalTransformWithCanvas() * (option.Size / 2);
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
            Check(viewport.GuiGetHoveredControl() == option, "covered");
            GD.Print($"ECO_CRISIS month={GameMonth} paused={ImportantEventWaiting} label={option.Text} previewCount={option.GetParent().FindChildren("*", "Label", true, false).OfType<Label>().Count(l => l.Text == Loc.Tr("interface.swan.economic_crisis.detail_b"))}");
            foreach (var down in new[] { true, false })
            {
                viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point,
                    ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
                await Frame();
            }
            for (int i = 0; i < 60 && Alive(panel); i++) await Frame();
            var crisis = BlackSwanManager.ActiveEvents.Single(e => e.Id == "economic_crisis");
            Check(crisis.PlayerResponded && crisis.PlayerChoice == 1 && !ImportantEventWaiting, "choice");
            Check(AdvanceIndustryOneMonth() && GameMonth == 1 && Kernel.Month == 1, "resume");
            GD.Print("ECO_CRISIS_PASS choice=1 month=1");
            return;
        }
        var original = GroupPolicy;
        Check(!original.AutoInvest && !original.AutoAcceptOrders, "unexpected legacy authority");
        var languages = OS.GetCmdlineUserArgs().Contains("all")
            ? Loc.LangNames.OrderBy(code => code == "ar").ToArray() : new[] { "zh", "en", "de", "ar" };
        foreach (var lang in languages)
        {
            Loc.SetLang(Array.IndexOf(Loc.LangNames, lang));
            var money = _res.Money;
            ShowExecutiveDesk();
            await Frame();
            Check(Loc.CurrentLangCode == lang && _executiveWindow.IsLayoutRtl() == (lang == "ar"), "direction " + lang);
            int overflow = 0;
            for (int page = 0; page < 10; page++)
            {
                Press("ExecutiveTab" + page);
                await Frame(); await Frame();
                var content = Find<VBoxContainer>("ExecutivePage" + page);
                Check(content.GetChildCount() > 0 && content.IsVisibleInTree(), "page " + page);
                foreach (var control in _executiveWindow.FindChildren("*", "Control", true, false).OfType<Control>().Where(c => c.IsVisibleInTree()))
                {
                    string text = control switch { Label l => l.Text, Button b => b.Text, _ => "" };
                    Check(!text.StartsWith("eco.", StringComparison.Ordinal), "untranslated " + text);
                    if (control is Button button && button.Size.X + 1 < button.GetMinimumSize().X) overflow++;
                }
                if (page == 7)
                {
                    var field = Find<LineEdit>("EcoFieldreserve");
                    field.Text = "-1"; Press("EcoPolicyConfirm");
                    Check(GroupPolicy == original && Find<Label>("EcoPolicyStatus").Text == Loc.Tr("eco.cost.reason.invalid"), "invalid policy");
                    field.Text = "4217"; Press("EcoPolicyConfirm");
                    Check(GroupPolicy.CashReserve == 4217 && !GroupPolicy.AutoInvest, "policy commit");
                    field.Text = original.CashReserve.ToString(); Press("EcoPolicyConfirm");
                    Check(GroupPolicy == original, "restore original policy");
                }
            }
            Check(money == _res.Money, "preview changed cash");
            GD.Print($"ECO_DESK_UI {lang} pages=10 rtl={Loc.IsRTL} window={_executiveWindow.Size} undersized={overflow} cash={money} policy=pass");
            await EcoCompareProbe();
            CloseManagementPanel(_executiveWindow);
            await Frame(); await Frame();
        }
    }
}
#endif
