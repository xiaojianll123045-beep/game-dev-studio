using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

// Runtime fixtures use an isolated user directory and the normal game windows and callbacks.
public partial class U07Fixture : Node
{
    private GameManager U07Game;
    private GameProject U07Project;
    private Employee U07Learner;
    private string U07LanguageId;
    private const BindingFlags U07Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public void U07Prepare(GameManager game)
    {
        U07Game = game;
        var staff = game.GetNode<EmployeeManager>("EmployeeManager").Employees;
        game.ResMgr.EarnMoney(5000000, "outsource");
        var team = new Team { Name = "Atlas" };
        for (int i = 0; i < 42; i++)
        {
            var employee = new Employee { Id = 7000 + i, Name = $"Atlas {i + 1:00}", Salary = 5000 };
            employee.Hr.IsSupervisor = i is >= 2 and <= 4;
            if (i < 28) team.Members.Add(employee);
            staff.Add(employee);
        }
        game.GetNode<TeamManager>("TeamManager").Teams.Add(team);
        U07Learner = staff.First(e => e.Id == 7001);
        var mentor = staff.First(e => e.Id == 7000);
        mentor.Talent.PrimaryDomain = TalentDomain.Language;
        mentor.Talent.SetAbility(TalentAbility.LanguageDesign, 80);
        if (!game.TryStartPlayerLanguage(new LanguageResearchPlan { Name = "Atlas C", Tier = LanguageResearchTier.Complete }, out var research))
            throw new InvalidOperationException("language project");
        U07LanguageId = "language/" + research.Id;
        typeof(GameManager).GetMethod("PinProductCrew", U07Private).Invoke(game, new object[] { mentor, U07LanguageId });
        U07Project = new GameProject { Name = "Atlas", Phase = DevPhase.Planning };
        game.GetNode<GameDevManager>("GameDevManager").Projects.Add(U07Project);
    }
    public void U07OpenTraining() => typeof(GameManager).GetMethod("ShowStaffTraining", U07Private).Invoke(U07Game, new object[] { new[] { U07Learner } });
    public void U07Fault()
    {
        var path = StudioSaveLibrary.CreateIronman(StudioSaveLibrary.ActivePath);
        StudioSaveLibrary.ActivePath = path;
        typeof(GameManager).GetProperty("IsIronmanCareer", U07Private).SetValue(U07Game, true);
        var health = (IronmanSaveHealth)typeof(GameManager).GetField("_ironmanHealth", U07Private).GetValue(U07Game);
        var save = typeof(GameManager).GetMethod("QueueIronmanSave", U07Private);
        bool Write() => ((System.Threading.Tasks.Task<bool>)save.Invoke(U07Game, new object[] { true })).GetAwaiter().GetResult();
        if (!Write()) throw new IOException("fixture initial checkpoint failed");
        var drain = typeof(GameManager).GetMethod("DrainIronmanResults", U07Private);
        drain.Invoke(U07Game, null);
        var writer = typeof(GameManager).GetField("_ironmanWriter", U07Private);
        var original = (IronmanWriter)writer.GetValue(U07Game);
        var blocked = typeof(GameManager).GetProperty("IronmanClockBlocked", U07Private);
        var update = typeof(GameManager).GetMethod("UpdateIronmanSaves", U07Private);
        bool ClockBlocked() => (bool)blocked.GetValue(U07Game);
        void InjectFailures()
        {
            int injected = 0;
            writer.SetValue(U07Game, new IronmanWriter(new IronmanJournal(StudioSaveLibrary.FullPath(path), _ => {
                injected++;
                throw new IOException("U07 checkpoint fixture");
            })));
            try
            {
                for (int i = 0; i < IronmanSaveHealth.PauseAfterFailures; i++)
                {
                    if (Write()) throw new InvalidOperationException("U07 injected write unexpectedly succeeded");
                    drain.Invoke(U07Game, null);
                }
            }
            finally { writer.SetValue(U07Game, original); }
            if (injected != IronmanSaveHealth.PauseAfterFailures || health.Failures != injected || !ClockBlocked() || !U07Game.Paused)
                throw new InvalidOperationException("U07 write failures did not temporarily hold the clock");
        }

        foreach (bool manuallyPaused in new[] { false, true })
        {
            U07Game.Paused = manuallyPaused;
            if (ClockBlocked() || U07Game.Paused != manuallyPaused)
                throw new InvalidOperationException("U07 clock precondition failed");
            InjectFailures();
            long beforeRetry = health.CommittedTick;
            if (!U07Game.RetryIronmanCheckpoint()) throw new InvalidOperationException("U07 retry was unavailable");
            original.WaitForIdleAsync().GetAwaiter().GetResult();
            update.Invoke(U07Game, null);
            if (health.Failures != 0 || health.CommittedTick <= beforeRetry || ClockBlocked() || U07Game.Paused != manuallyPaused)
                throw new InvalidOperationException($"U07 retry did not restore clock intent (manually paused: {manuallyPaused})");
            GD.Print("U07 RECOVERY PASS manuallyPaused=", manuallyPaused, " checkpoint=", health.LastCheckpoint);
        }

        // Leave the screenshot/UI fixture faulted so its Retry button can still be exercised.
        InjectFailures();
        typeof(GameManager).GetField("_ironmanLastSave", U07Private).SetValue(U07Game, Stopwatch.GetTimestamp() + Stopwatch.Frequency * 300);
        GD.Print("U07 FAULT ", health.Failures, " ", health.LastCheckpoint);
    }
    public void U07VerifyRotation()
    {
        var employee = U07Game.GetNode<EmployeeManager>("EmployeeManager").Employees.Single(e => e.Id == 7005);
        var role = TalentAbility.LanguageDesign;
        var quote = U07Game.PreviewProductRotation(employee, U07LanguageId, role);
        if (employee.Hr.F19RotationProject != U07LanguageId) throw new InvalidOperationException("Rotation not assigned by UI");
        employee.Talent.SetAbility(role, quote.RequiredLevel);
        var work = typeof(GameManager).GetMethod("F19RecordResearchWork", U07Private);
        for (int i = 0; i < quote.RequiredMonths; i++)
        {
            U07Game.GameMonth++;
            work.Invoke(U07Game, new object[] { U07LanguageId, employee, role, .25d, false });
        }
        if (!employee.Talent.HasDomain(TalentDomain.Language)) throw new InvalidOperationException("Secondary domain missing");
        GD.Print("U07 ROTATION COMPLETE months=", quote.RequiredMonths, " secondary=", employee.Talent.SecondaryDomain1);
    }

    public string U07ReadState()
    {
        var roster = U07Game.GetNode<EmployeeManager>("EmployeeManager").Employees;
        var status = U07Game.ReadIronmanSaveStatus();
        return $"staff={roster.Count} cash={U07Game.ResMgr.Money} leave={U07Learner.TrainingLeaveMonths} target={U07Game.ReadGameDispatchPlan(U07Project)} slots={U07Game.Automation.ProductStaffTargets.GetValueOrDefault(U07LanguageId)} rotation={roster.First(e => e.Id == 7005).Hr.F19RotationProject} failures={status.ConsecutiveFailures} checkpoint={status.LastCheckpoint:O}";
    }
}
