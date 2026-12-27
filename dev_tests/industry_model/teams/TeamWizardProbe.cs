using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// Isolated, windowed regression. Only the fixture changes the roster; wizard inputs are mouse events.
public partial class TeamWizardProbe : Node
{
    private NewGameWizard view;
    private string tag;
    private T Read<T>(string field) => (T)typeof(NewGameWizard).GetField(field,
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
    private OptionButton Picker => (OptionButton)Read<Dictionary<string, Control>>("fields")["team"];
    private NewGameDraft Draft => Read<NewGameDraft>("draft");
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
    private async Task Frames(int count = 8)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private async Task Shot(string step)
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetTree().Root.GetTexture().GetImage();
        string path = $"res://agent_logs/industry_model/221-{tag}-{step}.png";
        Check(!Godot.FileAccess.FileExists(path) && image.SavePng(path) == Error.Ok, "capture failed: " + path);
        GD.Print("SHOT ", path);
    }
    private async Task Mouse(Window host, Vector2 p)
    {
        Check(host.GetVisibleRect().HasPoint(p), "pointer outside window");
        host.PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = Vector2.Down * 8 }, true);
        await Frames(3);
        foreach (bool down in new[] {true, false}) {
            host.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = p,
                GlobalPosition = p, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
            await Frames(3);
        }
        await Frames();
    }
    private async Task Click(Control button)
    {
        var pos = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        GD.Print($"CLICK {button.Name} {pos}");
        await Mouse(button.GetWindow(), pos);
    }
    private async Task Page(string button, int page)
    {
        await Click(Read<Button>(button));
        Check(Read<int>("page") == page, $"expected page {page}, got {Read<int>("page")}, {Read<NewGameIssue>("issue")}");
    }
    private int Index(Team team) => Enumerable.Range(0, Picker.ItemCount).Single(i => Picker.GetItemText(i).Contains(team.Name));
    private async Task Choose(Team team)
    {
        var picker = Picker;
        int i = Index(team);
        long eventIndex = -1;
        picker.ItemSelected += selected => eventIndex = selected;
        if (!picker.GetPopup().Visible) await Click(picker);
        var menu = picker.GetPopup();
        Check(menu.Visible && !picker.IsItemDisabled(i), "popup unavailable");
        await Shot("choices");
        var rect = menu.IsEmbedded() ? new Rect2(menu.Position,menu.Size) : menu.GetVisibleRect();
        var point = rect.Position + new Vector2(rect.Size.X/2,rect.Size.Y*(i+0.5f)/menu.ItemCount);
        await Mouse(menu.IsEmbedded() ? picker.GetWindow() : menu,point);
        GD.Print($"PICK row={i} signal={eventIndex} selected={Picker.Selected} draft={Draft.TeamId} target={team.DesktopId}");
        Check(eventIndex == i && Draft.TeamId == team.DesktopId && Picker.Selected == Index(team), "mouse selection mismatch");
    }
    public override async void _Ready()
    {
        try {
            tag = OS.GetEnvironment("QA_TEAM_TAG");
            var userDir = OS.GetUserDataDir().Replace('\\','/');
            Check(tag.StartsWith("wizard-") && tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
                userDir.Contains("/.godot/qa-joint/r38-" + tag + "-"), "isolated profile required: " + userDir);
            await Frames(2);
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 0;
            Loc.Init();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(701);
            game.Founder.HasCreated = true;
            game.Paused = true;
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            await Frames(90);
            var staffing = game.GetNode<TeamManager>("TeamManager");
            var em = game.GetNode<EmployeeManager>("EmployeeManager");
            var rooms = game.GetNode<RoomManager>("RoomManager");
            if (rooms.FreeWorkstations == 0) {
                bool placed = false;
                for (int y = 0; y < rooms.GridSize.Y && !placed; y++)
                    for (int x = 0; x < rooms.GridSize.X && !placed; x++)
                        placed = rooms.PlaceFurniture(OfficeFurniture.WorkstationId, new Vector2I(x, y), 0);
                Check(placed && rooms.FreeWorkstations > 0, "fixture workstation placement failed");
            }
            var dev = game.GetNode<GameDevManager>("GameDevManager");
            Team a = staffing.Teams.Single(t => t.Members.Count > 0);
            Team Make(string label) {
                var person = new Employee { Name = label, Salary = 2000, Satisfaction = 90 };
                person.Talent.SetAbility(TalentAbility.Program,55);
                person.Talent.EvaluateRank();
                Check(em.HireAtPrice(person,0) == EmployeeManager.DrawStatus.Ready, "fixture hire refused: " + label);
                return staffing.CreateTeam(label,[person]);
            }
            var b = Make("Studio B");
            bool refresh = tag.EndsWith("-refresh");
            if (refresh) staffing.SetTeamTask(b, TeamTask.ResearchTech);
            GD.Print($"START A={a.DesktopId} eligible={dev.CanTakeProject(a)} B={b.DesktopId} eligible={dev.CanTakeProject(b)}");
            Check(dev.CanTakeProject(a) && dev.CanTakeProject(b) == !refresh, "team preconditions");
            var tutor = game.GetNode<TutorialManager>("TutorialManager");
            var genres = GameInitialUnlocks.StartGenres.Concat(Enum.GetValues<GameGenre>()).Distinct()
                .Where(g => tutor.GetAvailableGenres().Contains(g) && GameInitialUnlocks.IsGenreUnlocked(g,game.WorldTechnology)).ToArray();
            var themes = GameInitialUnlocks.StartThemes.Concat(Enum.GetValues<GameTheme>()).Distinct()
                .Where(t => tutor.GetAvailableThemes().Contains(t) && GameInitialUnlocks.IsThemeUnlocked(t,game.WorldTechnology)).ToArray();
            GameProject created = null;
            new NewGameWorkflow(game,()=>genres,()=>themes).Open(p=>created=p,()=>{});
            await Frames(20);
            view = GetTree().Root.FindChildren("*","",true,false).OfType<NewGameWizard>().Single();
            GD.Print($"DEFAULT {Draft.TeamId} A={a.DesktopId} B={b.DesktopId}");
            Check(Draft.TeamId == a.DesktopId, "default is not A");
            await Page("next",2);
            await Page("next",3);
            GD.Print($"OPEN disabledA={Picker.IsItemDisabled(Index(a))} disabledB={Picker.IsItemDisabled(Index(b))}");
            Check(!Picker.IsItemDisabled(Index(a)) && Picker.IsItemDisabled(Index(b)) == refresh, "opening availability");
            await Shot("initial");
            if (tag.EndsWith("-select")) {
                await Choose(b);
                await Shot("selected");
                await Page("back",2);
                await Page("next",3);
                await Shot("returned");
                Check(Draft.TeamId == b.DesktopId && Picker.Selected == Index(b), "selection lost on return");
                await Click(Read<Button>("next"));
                await Shot("submitted");
                GD.Print($"ASSIGN project={created?.Name} plan={created?.WizardPlan?.TeamId} B={b.DesktopId} task={b.Task} currentMatch={b.CurrentProject == created} AFree={a.CurrentProject == null}");
                Check(created != null && created.WizardPlan.TeamId == b.DesktopId && dev.Projects.Contains(created) &&
                    b.CurrentProject == created && a.CurrentProject == null, "project owner mismatch");
            } else {
                Check(tag.EndsWith("-refresh"), "unsupported case");
                staffing.SetTeamTask(b,TeamTask.None);
                await Frames(100);
                bool released = dev.CanTakeProject(b) && !Picker.IsItemDisabled(Index(b));
                GD.Print($"BUSY_TO_IDLE eligible={dev.CanTakeProject(b)} disabled={Picker.IsItemDisabled(Index(b))}");
                await Shot("released");
                staffing.SetTeamTask(a,TeamTask.ResearchTech);
                await Frames(100);
                bool occupied = !dev.CanTakeProject(a) && Picker.IsItemDisabled(Index(a));
                GD.Print($"IDLE_TO_BUSY eligible={dev.CanTakeProject(a)} disabled={Picker.IsItemDisabled(Index(a))} label={Picker.Text}");
                await Click(Picker);
                await Shot("changed-list");
                Check(Picker.GetPopup().Visible && Read<int>("page") == 3 && released && occupied,
                    $"page 3 stale: busy-to-idle refreshed={released} idle-to-busy refreshed={occupied}");
                await Choose(b);
                await Shot("released-selected");
                Check(a.Task == TeamTask.ResearchTech && dev.CanTakeProject(b), "unexpected task change before submission");
                await Click(Read<Button>("next"));
                await Shot("released-submitted");
                GD.Print($"RELEASE_ASSIGN project={created?.Name} plan={created?.WizardPlan?.TeamId} B={b.DesktopId} task={b.Task} currentMatch={created != null && b.CurrentProject == created} ATask={a.Task} AProject={a.CurrentProject?.Name}");
                Check(created != null && created.WizardPlan.TeamId == b.DesktopId && dev.Projects.Contains(created) &&
                    b.CurrentProject == created && b.Task == TeamTask.DevelopGame &&
                    a.CurrentProject == null && a.Task == TeamTask.ResearchTech, "released B did not take the project or A was reassigned");
            }
            GD.Print("TEAM_WIZARD_PASS ",tag);
            GetTree().Quit();
        } catch (Exception e) {
            GD.Print("TEAM_WIZARD_FAIL ", e);
            if (!string.IsNullOrEmpty(tag) && tag.StartsWith("wizard-") && tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                try { await Shot("failure"); } catch (Exception capture) { GD.Print(capture.Message); }
            GetTree().Quit(1);
        }
    }
}
