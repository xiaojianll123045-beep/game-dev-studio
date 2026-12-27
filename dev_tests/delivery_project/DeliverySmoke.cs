#if DEBUG
using Godot;
using System;
using System.Reflection;
using System.Text.Json;
public partial class DeliverySmoke : Node
{
    public override async void _Ready()
    {
        try {
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            gm.TestDeliveryProjects();
            await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
            GetTree().Quit();
        } catch(Exception ex) { GD.Print("DELIVERY_FAIL "+ex); GetTree().Quit(1); }
    }
}
public partial class GameManager
{
    internal void TestDeliveryProjects()
    {
        void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
        var rng = new Random(7);
        var crew = new Team { Name="项目组" };
        var member = new Employee { PlanningLevel=4 };
        crew.Members.Add(member); _teamMgr.Teams.Add(crew);
        OutsourceTask Offer() { var t = new OutsourceTask {Name="关卡设计", Duration=4, Remaining=4, RequiredSkill=SkillType.Planning, RequiredLevel=2, Reward=10000}; OutsourceTaskPool.Add(t); return t; }
        foreach(int delay in new[]{0,1,2,99}) {
            var t=Offer(); float cash=_res.Money;
            member.PlanningLevel=2; Check(DeliveryEstimate(crew,t)==4,"regular estimate");
            member.PlanningLevel=4; Check(DeliveryEstimate(crew,t)==2,"fast estimate");
            Check(TryStartDeliveryContract(crew,t) && !TryStartDeliveryContract(crew,t) && _res.Money==cash+5000,"deposit");
            ProcessOutsourceMonthly(rng);
            using var doc=JsonDocument.Parse(SerializeTeam(crew));
            var restored=ReadTeamSave(doc.RootElement).Team.CurrentContract.Value;
            Check(restored.DepositPaid==5000 && restored.DeliveryTask.EstimatedDuration==2 && restored.DeliveryTask.F17WorkDone==2,"restore");
            member.TrainingLeaveMonths=1;
            for(int i=0;i<Math.Min(delay,t.MaximumDuration-1);i++) ProcessOutsourceMonthly(rng);
            member.TrainingLeaveMonths=0; ProcessOutsourceMonthly(rng);
            int expected=delay==99?5000:10000-750*delay;
            Check(crew.CurrentContract==null && _res.Money==cash+expected,$"delay={delay} delta={_res.Money-cash}");
            GD.Print($"DELIVERY_PASS eta={t.EstimatedDuration} limit={t.MaximumDuration} elapsed={t.MonthsSpent} total={expected}");
        }
        var cancel=Offer(); float before=_res.Money; Check(TryStartDeliveryContract(crew,cancel),"cancel sign");
        _teamMgr.DisbandTeam(crew); Check(_res.Money==before && !OutsourceTaskPool.Contains(cancel),"refund");
        GD.Print("DELIVERY_CANCEL_PASS");
        _teamMgr.Teams.Add(crew); if(crew.Members.Count==0) crew.Members.Add(member);
        ShowContractTeamPicker(Offer(),()=>{});
    }
}
#endif