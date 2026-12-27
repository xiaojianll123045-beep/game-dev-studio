#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public abstract partial class ResearchNetworkCase : Node
{
    protected GameManager Game;
    protected ResourceManager Wallet => Game.GetNode<ResourceManager>("ResourceManager");
    protected int Year, Language;
    protected const int Seed = 198001;
    protected abstract Task Run();
    protected static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
    protected async Task Frames(int count = 3)
    {
        while (count-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    protected T Find<T>(string name) where T : Node => GetTree().Root.FindChild(name, true, false) as T;
    protected async Task<T> WaitFor<T>(string name) where T : Node
    {
        for (int i = 0; i < 240; i++)
        {
            if (Find<T>(name) is T n) return n;
            await Frames(1);
        }
        throw new TimeoutException(name);
    }
    private async Task Press(Button b)
    {
        Require(b.IsVisibleInTree() && !b.Disabled, $"unavailable: {b.Name}");
        b.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
    }
    public override async void _Ready()
    {
        try
        {
            ProcessMode = ProcessModeEnum.Always;
            await Frames();
            string profile = ProjectSettings.GlobalizePath("res://agent_logs/first_career/work/").Replace('\\','/').TrimEnd('/') + "/";
            Require(OS.GetUserDataDir().Replace('\\','/').StartsWith(profile, StringComparison.OrdinalIgnoreCase), "isolated profile required: " + profile);
            var asm = typeof(SimHistoryCareer).Assembly;
            var dll = ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll");
            using var stream = System.IO.File.OpenRead(System.IO.Path.ChangeExtension(dll, ".pdb"));
            using var pdb = System.Reflection.Metadata.MetadataReaderProvider.FromPortablePdbStream(stream);
            var reader = pdb.GetMetadataReader();
            var document = reader.Documents.Select(h => reader.GetDocument(h)).Single(d => reader.GetString(d.Name).EndsWith("SimHistoryCareer.cs"));
            var source = ProjectSettings.GlobalizePath("res://dev_tests/sim_history/SimHistoryCareer.cs");
            var expected = reader.GetBlobBytes(document.Hash);
            var bytes = System.IO.File.ReadAllBytes(source);
            var actual = expected.Length == 20 ? System.Security.Cryptography.SHA1.HashData(bytes) : System.Security.Cryptography.SHA256.HashData(bytes);
            GD.Print($"RN ASSEMBLY {asm.Location} dll={dll} MVID={asm.ManifestModule.ModuleVersionId} pdb={Convert.ToHexString(expected)} source={Convert.ToHexString(actual)}");
            Require(expected.SequenceEqual(actual), "stale history PDB");
            var args = OS.GetCmdlineUserArgs();
            Year = int.Parse(args[0]); Language = int.Parse(args[1]);
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.TutorialCompleted = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.Language = GlobalSettings.DisplayMode = 0;
            Loc.Init(); Loc.SetLang(0);
            GD.Seed(Seed);
            Game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            Game.SetIndustryReplaySeed(Seed);
            GetTree().Root.AddChild(Game);
            GetTree().CurrentScene = Game;
            var opening = await WaitFor<ConfirmationDialog>("CareerOpening");
            await Frames(5);
            var years = Find<OptionButton>("OpeningYear");
            int index = years.GetItemIndex(Year);
            Require(index >= 0 && !years.IsItemDisabled(index), "unsupported year " + Year);
            years.Select(index);
            years.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            await Frames();
            await Press(opening.GetOkButton());
            await WaitFor<Control>("FounderCreation");
            await Frames(5);
            await Press(Find<Button>("FounderStart"));
            await Press((await WaitFor<ConfirmationDialog>("FounderUnusedPointsConfirm")).GetOkButton());
            Game.Paused = true;
            await Frames(10);
            if (Find<Button>("DeclineTutorial") is { } skip && skip.IsVisibleInTree()) await Press(skip);
            Game.Paused = true;
            Require(Game.GameMonth == 0 && Game.HasStudioClock && Game.CampaignStartYear == Year, "bad opening");
            Loc.SetLang(Language);
            await Frames();
            await Run();
            GD.Print($"RN PASS {Name} year={Year} language={Language} seed={Seed}");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr($"RN FAIL {Name} {Year}/{Language}: {e}"); GetTree().Quit(1); }
    }
}
#endif
