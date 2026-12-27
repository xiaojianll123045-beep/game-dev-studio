using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class AcquisitionMouse : Node
{
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(198001);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            while (game.Engines.Count == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await game.CheckAcquisitionMouse(OS.GetCmdlineUserArgs());
            GD.Print("ACQUISITION_MOUSE_PASS");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal async Task CheckAcquisitionMouse(string[] args)
    {
        void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); }
        async Task Frames(int n = 5) { while (n-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        int step = 0;
        async Task Mouse(Control control, string text = "")
        {
            Check(control != null && control.IsVisibleInTree(), $"Missing visible mouse target at step {step+1}");
            for (Node ancestor = control.GetParent(); ancestor != null; ancestor = ancestor.GetParent())
                if (ancestor is ScrollContainer sc) sc.EnsureControlVisible(control);
            await Frames();
            var xy = control.GetGlobalTransformWithCanvas() * (control.Size / 2);
            var pos = GetViewport().GetFinalTransform() * xy;
            string path = Path.Combine(args[0], (++step).ToString());
            var cmd = new { hwnd = DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle), x = Mathf.RoundToInt(pos.X), y = Mathf.RoundToInt(pos.Y), control = control.Name.ToString(), text, lang = Loc.CurrentLangCode };
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(cmd));
            File.Move(path + ".tmp", path + ".json");
            while (!File.Exists(path + ".ack")) await Frames(1);
            await Frames();
        }
        async Task Snapshot(string name)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Check(GetViewport().GetTexture().GetImage().SavePng(Path.Combine(args[0], name + ".png")) == Error.Ok, name);
        }
        void ClearWindows() { CloseUnprotectedManagementPanels(false); }
        DragPanel Window(string name) => _openPanels.OfType<DragPanel>().FirstOrDefault(p => p.GetMeta("offer_target", "").AsString() == name);
        T Widget<T>(Control parent, string name) where T : Control => parent?.FindChild(name, true, false) as T;
        void AssertReason(DragPanel w, string target, string reason, double price = 0) => Check(Widget<Label>(w,"AcquisitionStatus").Text == RivalAcquisitionFailureText(target,new(reason,price)), reason);
        float cash; int rows;
        void Baseline() { cash = _res.Money; rows = _res.Cashbook.Count; }
        void Uncharged() => Check(_res.Money == cash && _res.Cashbook.Count == rows, "Unexpected charge");
        Paused = true;
        Check(LoadGame(args[1]), "frozen legacy career");
        Paused = true;
        ClearWindows();
        Loc.CurrentLang = 0;
        var firms = MarketRivals.Firms.Where(f => CanBuyRival(f,RivalPlayer) && !RivalAtValidation(f)).OrderBy(f => f.Name,StringComparer.Ordinal).Take(4).ToArray();
        Check(firms.Length == 4,"need four independent targets");
        string a = firms[0].Name, b = firms[1].Name, lender = firms[2].Name, held = firms[3].Name;
        var privateStudio = RivalStudio(a);
        privateStudio.IsListed = false;
        var listed = RivalStudio(b);
        listed.IsListed = true; listed.SharePrice = 10; listed.SharesOutstanding = 100000;
        listed.Shareholders.Clear(); listed.Shareholders[StudioShares.Founder] = listed.SharesOutstanding;
        Endings.SetTakeoverTarget(RivalStudio(held));
        const string save = "user://acquisition-ui-legacy-pending.json";
        Check(SaveGame(save) && LoadGame(save) && Endings.PendingTakeover == held,"old pending target");
        Paused = true;
        _calendar = _calendar with { Epoch = 2000 - GameMonth / 12 };
        Crisis.DistressedRival = a;
        _res.Money = 100000000;
        Baseline();
        // Select the actor in the ordinary directory. Only fixture navigation/scrolling is automated in process.
        async Task<DragPanel> Desk(string tab, string target = null)
        {
            ShowIndustryDesk(tab);
            var desk = (DragPanel)_openPanel;
            await Frames(12);
            if (target != null)
            {
                var picker = Widget<OptionButton>(desk,"RivalProfilePicker");
                int i = Enumerable.Range(0,picker.ItemCount).First(x => picker.GetItemText(x) == target);
                picker.Select(i); picker.EmitSignal(OptionButton.SignalName.ItemSelected, i);
                await Frames(3);
            }
            return desk;
        }
        var legacyDesk = await Desk("rivals", held);
        Check(legacyDesk.FindChildren("*","Label",true,false).OfType<Label>().Any(l => l.Text == RivalAcquisitionFailureText(held,new("locked"))),"visible legacy lock");
        var crisis = await Desk("crisis");
        var request = Widget<Button>(crisis,"AcquisitionFriendly");
        var estimate = RivalAcquisitionEstimate(FindRivalFirm(a),RivalStudio(a),false,RivalPlayer);
        Check(request.Text.Contains(estimate.ToString("N0")),"private estimate before disclosure");
        await Mouse(request);
        var first = Window(a);
        Check(first != null && Widget<Label>(first,"AcquisitionTerms").Text == RivalText("friendly",a,FindRivalFirm(a).AcquisitionOffer.Price),"private firm quote");
        Uncharged();
        await Mouse(first.GetNode<Button>("WindowMinimize"));
        var market = await Desk("rivals", b);
        await Mouse(Widget<Button>(market,"AcquisitionHostile"));
        var second = Window(b);
        Check(first.IsMinimized && second != null && FindRivalFirm(b).AcquisitionOffer.Hostile && FindRivalFirm(a).AcquisitionOffer != null,"parallel targets");
        await Snapshot("parallel-hostile");
        await Mouse(Widget<Button>(second,"AcquisitionCounter"));
        AssertReason(second,b,"invalid_counter");
        await Mouse(Widget<LineEdit>(second,"AcquisitionAmount"), "1");
        await Mouse(Widget<Button>(second,"AcquisitionCounter"));
        AssertReason(second,b,"counter_too_low");
        Check(Widget<Button>(second,"AcquisitionCounter").Disabled && !Widget<Button>(second,"AcquisitionAccept").Disabled,"one rejected counter, asking price available");
        Uncharged();
        await Snapshot("rejected-counter");
        await Mouse(Widget<Button>(second,"AcquisitionDismiss"));
        Check(FindRivalFirm(b).AcquisitionOffer == null && FindRivalFirm(a).AcquisitionOffer != null,"cancel only B"); Uncharged();
        crisis = await Desk("crisis");
        await Mouse(Widget<Button>(crisis,"AcquisitionFriendly") ?? Widget<Button>(crisis,"AcquisitionReview"));
        Check(!first.IsMinimized && Window(a) == first,"reopen same offer");
        await Mouse(first.GetNode<Button>("WindowClose"));
        Check(FindRivalFirm(a).AcquisitionOffer == null,"title close cancels"); Uncharged();
        market = await Desk("rivals", b);
        await Mouse(Widget<Button>(market,"AcquisitionFriendly"));
        second = Window(b);
        double agreed = FindRivalFirm(b).AcquisitionOffer.Price - 1;
        await Mouse(Widget<LineEdit>(second,"AcquisitionAmount"), agreed.ToString("0"));
        await Mouse(Widget<Button>(second,"AcquisitionCounter"));
        Check(FindRivalFirm(b).AcquisitionOffer.Price == agreed && Widget<Label>(second,"AcquisitionTerms").Text == RivalText("friendly",b,agreed),"accepted counter has new terms"); Uncharged();
        _res.Money = 1; Baseline();
        await Mouse(Widget<Button>(second,"AcquisitionAccept")); AssertReason(second,b,"funds",agreed); Uncharged();
        _res.Money = 100000000; Baseline();
        await Mouse(Widget<Button>(second,"AcquisitionAccept"));
        Check(Window(b) == null && Math.Abs(cash-_res.Money-agreed) <= 8 && _res.Cashbook.Count == rows+1 && Endings.IsRetained(b),"one negotiated debit and transfer");
        Check(LoadGame(save),"resume after settlement"); Paused = true;
        _res.Money = 100000000;
        RefreshDiplomats();
        foreach (var actor in Diplomacy.Actors.Where(actor => actor.Id > 0))
            if (DipPair(actor.Name,RivalPlayer) is {} existing) DipBuyer(actor.Name,RivalPlayer,existing).Threat = 0;
        DipBuyer(lender,RivalPlayer,DipPair(lender,RivalPlayer,true)).Threat = 1;
        RivalStudio(lender).PostCash(10000000, StudioCashKind.PaidIn,"mouse-fixture");
        market = await Desk("rivals", b);
        await Mouse(Widget<Button>(market,"AcquisitionHostile")); second = Window(b); Baseline();
        await Mouse(Widget<Button>(second,"AcquisitionAccept")); AssertReason(second,b,"rescue_loan"); Uncharged();
        await Snapshot("rescue-loan");
        await Mouse(Widget<Button>(second,"AcquisitionDismiss"));
        for (int lang=0; lang<Loc.LangNames.Length; lang++)
        {
            Loc.CurrentLang = lang;
            market = await Desk("rivals", a);
            await Mouse(Widget<Button>(market,"AcquisitionFriendly")); first = Window(a);
            await Mouse(Widget<Button>(first,"AcquisitionCounter")); AssertReason(first,a,"invalid_counter");
            Check(!Widget<Button>(first,"AcquisitionCounter").Disabled,"invalid amount keeps opportunity");
            await Snapshot("lang-"+Loc.CurrentLangCode);
            await Mouse(Widget<Button>(first,"AcquisitionDismiss")); Uncharged();
        }
        market = await Desk("rivals", a);
        await Mouse(Widget<Button>(market,"AcquisitionFriendly")); first = Window(a);
        Check(LoadGame(save),"reload during negotiation"); Paused = true;
        Check(FindRivalFirm(a).AcquisitionOffer == null && RivalRestriction(FindRivalFirm(held),RivalPlayer) == "locked","no transient offer restored, legacy target remains locked");
        market = await Desk("rivals", a);
        await Mouse(Widget<Button>(market,"AcquisitionFriendly")); first = Window(a);
        Check(first != null && !Widget<Button>(first,"AcquisitionCounter").Disabled,"fresh quote after loading");
        await Mouse(Widget<Button>(first,"AcquisitionDismiss"));
        GD.Print($"Checked {Loc.LangNames.Length} languages, {step} native mouse actions");
    }
}
