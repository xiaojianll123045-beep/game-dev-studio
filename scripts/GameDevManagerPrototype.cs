using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public sealed partial class DesignBlueprint
{
    private static readonly Lazy<EngineeringBalance> Balance = new(() => JsonSerializer.Deserialize<EngineeringBalance>(
        Godot.FileAccess.GetFileAsString("res://scripts/industry_design/balance_config.json")) ?? throw new JsonException("Missing design balance"));
    internal static EngineeringBalance Rules => Balance.Value;
    public EngineeringAxes Engineering { get; set; }
    public PrototypeReceipt Prototype { get; set; }
    public int SignedRamKB { get; set; }
    public int SignedComplexity { get; set; }
    public int SignedComplexityCap { get; set; }
    public int MarketFatigue { get; set; }
    internal double EngineeringDebt => Rules.ResidualDebt * Engineering.Coverage + (Compression == 1 ? Rules.PackingDebt : 0);

    // Translate shipped features into the stable IDs used by the industry archive and rival credits.
    internal int FeatureMask()
    {
        if (Engineering is not {} a) return ModuleMask;
        int mark = Rules.FeatureThreshold;
        int mask = ModuleMask & GarageScrolling;
        if (a.Simulation >= mark) mask |= PhysicsShortcuts;
        if (a.Assets >= mark || a.Session >= mark) mask |= LargeMaps;
        if (a.Difficulty >= mark) mask |= Permadeath;
        if (a.Social >= mark) mask |= LocalCoop;
        if (a.Narrative >= mark) mask |= EnvironmentalNarrative;
        if (a.Session < mark && a.Difficulty < mark) mask |= PrecisionTrials;
        return mask;
    }
}

public partial class GameManager
{
    // These market dimensions require a capable engine and a feasible shipping environment.
    // The engineering sliders already account for the simulation and multiplayer testing work.
    internal int EngineeringPlayFeatures(DesignBlueprint design, GameEngine engine, bool online)
    {
        if (!HasIndustryCampaign || design?.Engineering is not { } axes) return 0;
        if (engine == null || !engine.HasPublishedVersion) return 0;
        int mask = 0, threshold = DesignBlueprint.Rules.FeatureThreshold;
        if (axes.Simulation >= threshold && engine.Capabilities.GetValueOrDefault("3d") > 0)
        {
            bool accelerated = design.Target is { } target
                ? target.Specification?.Accelerator is IndustryAccelerator.Graphics or IndustryAccelerator.Tensor
                : WorldTechnology.IsAvailable("frontier.wall.graphics") || WorldTechnology.IsAvailable("industry.wall.graphics_api");
            if (accelerated) mask |= DesignBlueprint.Exploration3D;
        }
        if (online && F18NetworkGamesAvailable && axes.Social >= threshold && axes.Systems >= threshold && engine.Capabilities.GetValueOrDefault("net") > 0)
            mask |= DesignBlueprint.OnlineCoop;
        return mask;
    }
}

internal enum PrototypeChoice { Redesign, Commit, Reduce }

public partial class GameDevManager
{
    private void SignPrototype(GameProject p, IndustryProjectQuote economics)
    {
        p.Blueprint.Prototype = new() { TotalBudget = economics.EngineeringBudget, PrototypeFee = economics.SigningFee,
            RouteDifficulty = _gm.NewDesignRoute(p.DesktopId) };
    }

    private void ReviewPrototype(GameProject p)
    {
        var d = p.Blueprint;
        var state = d.Prototype;
        if (state.Phase != PrototypePhase.Research) return;
        var r = DesignBlueprint.Rules;
        var team = ProductionTeam(p);
        var members = team?.Members.Where(WorkingToday).OrderByDescending(m => m.PlanningLevel).ThenBy(m => m.Id).ToArray() ?? [];
        state.Crew = r.Crew(p.Scale, members.Length);
        state.Gate = (team?.Members.Count ?? 0) > r.LargeTeam ? r.LargeTeamGate : r.Gate;
        if (!state.RouteReviewed)
        {
            state.RouteDifficulty = _gm.ReviewDesignRoute(state.RouteDifficulty);
            state.RouteReviewed = true;
        }
        double load = Math.Max(d.SignedComplexity / (double)Math.Max(1, d.SignedComplexityCap),
            d.AcceptedComputeUsed / (double)Math.Max(1, d.AcceptedComputeLimit));
        state.Confidence = r.Confidence(d.Engineering, load * state.RouteDifficulty, ConceptFunEarned(p) / GameProject.MaxScore,
            members.Take(state.Crew).Any(m => m.Trait == EmployeeTrait.Genius), p.DesktopId, state.Iterations);
        state.Confidence = Math.Min(1, state.Confidence + _gm.CampusPrototypeBonus);
        state.Phase = PrototypePhase.Review;
        _gm.ProbeGarageDateMemory(p);
        if (state.Confidence >= state.Gate && ResolvePrototype(p, PrototypeChoice.Commit)) return;
        state.ReviewMonth = _gm.ClosingPostingMonth ?? _gm.GameMonth;
        _gm.ShowToast(p.Name, EngineeringText.Get("review", state.Confidence, state.Gate, state.Crew), Theme.AccentDark);
        _gm.MarkHUDDirty();
    }

    internal bool ResolvePrototype(GameProject p, PrototypeChoice choice)
    {
        if (p?.Blueprint?.Prototype is not { Phase: PrototypePhase.Review } s || !Enum.IsDefined(choice) || p.IsReleased ||
            p.Phase != DevPhase.ConceptPlanning || p.StagePlan?.Target != PlanTarget.Concept || p.StagePlan.WorkDone < PlanningWork(p) || !Projects.Contains(p)) return false;
        var r = DesignBlueprint.Rules;
        if (_gm.PendingGarageDate(p)) return false;
        bool failed = s.Confidence < s.Gate;
        if (choice == PrototypeChoice.Redesign && !failed) return false;
        long outstanding = Math.Max(0, s.Remainder - s.ProductionPaid);
        long payment = choice switch { PrototypeChoice.Redesign => s.PrototypeFee,
            PrototypeChoice.Reduce => (long)Math.Ceiling(outstanding * r.CutScale), _ => outstanding };
        if (payment > 0 && !_res.SpendMoney(payment, "project_development", p.Name, "cashbook.tx.production")) return false;
        p.DevelopmentCost += payment;
        if (choice == PrototypeChoice.Redesign)
        {
            s.SunkBudget += s.PrototypeFee;
            s.Iterations++;
            s.ResumeMonth = _gm.GameMonth + r.Delay(p.DesktopId, s.Iterations);
            s.Phase = PrototypePhase.Redesign;
            p.StagePlan = null;
        }
        else
        {
            s.ProductionPaid += payment;
            s.Phase = PrototypePhase.Production;
            if (choice == PrototypeChoice.Reduce)
            {
                s.Reduced = true;
                p.Scale *= (float)r.CutScale;
                p.EstimatedMonths = Math.Max(1, p.EstimatedMonths * (float)r.CutScale);
                s.Confidence = Math.Max(0, s.Confidence - r.CutConfidence);
            }
            else if (failed && !s.Rebooted) s.RebootAt = r.RebootAt(p.DesktopId, s.Iterations, s.Confidence, s.Gate);
            CompleteStagePlan(p, PlanTarget.Concept);
        }
        _gm.MarkHUDDirty();
        return true;
    }

    private bool ResumePrototype(GameProject p, Team team)
    {
        if (p.Blueprint?.Prototype is not { Phase: PrototypePhase.Redesign } s) return false;
        if (_gm.GameMonth >= s.ResumeMonth)
        {
            s.Phase = PrototypePhase.Research;
            RequestStagePlan(p, PlanTarget.Concept, team.Planner);
        }
        return true;
    }

    private bool CheckPrototypeReboot(GameProject p, Team team)
    {
        if (p.Blueprint?.Prototype is not { Phase: PrototypePhase.Production, Rebooted: false, RebootAt: > 0 } s ||
            p.DevProgress < (float)s.RebootAt) return false;
        var r = DesignBlueprint.Rules;
        double burn = r.Burn(p.DesktopId, s.Iterations);
        long sunk = (long)Math.Round(s.ProductionPaid * p.DevProgress * burn);
        s.SunkBudget += sunk;
        s.ProductionPaid -= sunk;
        s.Rebooted = true;
        s.RebootAt = 0;
        s.Iterations++;
        s.Phase = PrototypePhase.Redesign;
        // Completed modules keep their earned quality. Lost working time is paid back as calendar delay.
        s.ResumeMonth = _gm.GameMonth + Math.Max(1, (int)Math.Ceiling(p.MonthsSpent * burn));
        p.Phase = DevPhase.ConceptPlanning;
        p.StagePlan = null;
        if (team != null) foreach (var m in team.Members.Where(m => team.ProductionAttendance(m, _gm.WorkMonthDays) > 0))
        {
            m.Fatigue = Math.Min(100, m.Fatigue + r.FatigueLoss);
            m.MentalHealth = Math.Max(0, m.MentalHealth - r.FatigueLoss);
            m.ChangeDisposition(true, -r.LoyaltyLoss, "staff.loyalty_prototype");
        }
        _gm.ShowToast(p.Name, EngineeringText.Get("reboot", sunk, s.ResumeMonth - _gm.GameMonth), Theme.Danger);
        _gm.MarkHUDDirty();
        return true;
    }
}
