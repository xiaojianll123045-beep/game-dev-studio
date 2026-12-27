#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;

internal static class CommandReleaseCases
{
    private const BindingFlags ConsoleMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run(GameManager game)
    {
        TestOriginalCompanyConsoleDelay(game);
        TestRivalReleaseAtNewDate(game);
    }

    private static void TestOriginalCompanyConsoleDelay(GameManager game)
    {
        Require(game.CommandDeskAvailable && !game.CareerCheatsUsed && game.CommandControlledCompanyId == null,
            "release case requires a fresh command-enabled career");
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        // Give the ordinary release and playtest services a completed PC build.
        var project = new GameProject
        {
            Name = "QA Console Original Release", DesktopId = "qa-console-original-release",
            Genre = GameGenre.ACT, Theme = GameTheme.Modern, Platform = Platform.PC,
            Phase = DevPhase.ReadyToRelease, DevProgress = 1, MonthsSpent = 3, EstimatedMonths = 3,
            GameplayScore = 70, GraphicsScore = 60, StabilityScore = 80
        };
        dev.Projects.Add(project);
        Require(dev.TryApplyPlaytest(project, PlaytestChoice.Keep), "ordinary playtest could not accept the build");
        var preview = dev.PreviewReleaseDelay(project, 2, 0);
        Require(preview.BlockedReason == null, "original build is ineligible for the ordinary delay service");
        var playtest = project.Playtest;
        float trust = dev.PlayerTrust;
        float progress = project.DevProgress;
        int originalReleaseCount = dev.CompletedProjects.Count;

        var runtime = game.GetTree().Root.GetNode<ModConsole>("ConsoleRuntime");
        // Open the production terminal directly so this case is independent of native-window focus.
        typeof(ModConsole).GetMethod("OpenTerminal", ConsoleMembers).Invoke(runtime, [null, true]);
        var terminal = runtime.GetNode<Window>("Terminal");
        var input = (LineEdit)terminal.FindChild("Command", true, false);
        var output = (RichTextLabel)terminal.FindChild("Output", true, false);
        var confirm = (Button)typeof(ModConsole).GetField("_yes", ConsoleMembers).GetValue(runtime);
        try
        {
            string command = $"/execute as #0 run project delay {project.ExistingDesktopId} 2";
            input.Text = command;
            input.EmitSignal(LineEdit.SignalName.TextSubmitted, input.Text);
            Require(terminal.Visible && confirm.IsVisibleInTree() && project.Playtest == playtest && project.DelayCount == 0 &&
                dev.PlayerTrust == trust && !game.CareerCheatsUsed,
                $"console did not ask for confirmation before applying delay: {output.GetParsedText()}");
            confirm.EmitSignal(Button.SignalName.Pressed);
            Require(project.Playtest.ReleaseFromMonth == preview.ReleaseMonth && project.DelayCount == 1 &&
                project.Phase == DevPhase.Polishing && project.DevProgress == progress &&
                dev.PlayerTrust == trust - preview.TrustLoss && project.MarketingHype == preview.MarketingHype &&
                !project.IsReleased && dev.CompletedProjects.Count == originalReleaseCount && game.CareerCheatsUsed,
                $"console confirmation did not settle the original company project: {output.GetParsedText()}");
            Require(!dev.CanReleaseNow(project), "original company can release during its new hold");
            Print("ORIGINAL_DELAY", new { company = 0, work = project.ExistingDesktopId,
                from = playtest.ReleaseFromMonth, earliest = project.Playtest.ReleaseFromMonth,
                project.DelayCount, trustBefore = trust, trustAfter = dev.PlayerTrust, progress });
        }
        finally { terminal.EmitSignal(Window.SignalName.CloseRequested); }
    }

    private static void TestRivalReleaseAtNewDate(GameManager game)
    {
        var competitors = game.GetNode<CompetitorAI>("CompetitorAI");
        var (studio, desktop) = competitors.Studios.Where(s => s.CashCompany?.Id is > 0 &&
                game.CanCommandControl(s.CashCompany.Id) && game.PopulationPublishesGames(s.Name) &&
                game.RivalGameLabor(s, 1).Capacity >= 1 && !game.F17HasFirstLook(s.Name))
            .OrderBy(s => s.CashCompany.Id)
            .Select(s => (Studio: s, Desktop: game.B02RivalDesktopBuild(s, -1)))
            .FirstOrDefault(candidate => candidate.Desktop != null);
        Require(studio != null, "opening career has no operating desktop-game studio with a legal toolchain");
        int owner = studio.CashCompany.Id;
        int start = game.GameMonth;
        int earliest = start + 3;
        long serial = studio.LastWorkSerial = Math.Max(studio.LastWorkSerial, studio.Releases.Count) + 1;
        // The build has one small production task left. Ordinary month close must finish it.
        var project = new AIStudio.AIGameRelease
        {
            Name = "QA On-Time Rival Release", WorkSerial = serial, EngineSlot = -1,
            Genre = GameGenre.ACT, Theme = GameTheme.Modern, Score = 45,
            ReleaseMonth = start + 1, B02DesktopBuild = desktop,
            Production = new RivalGameProduction(1, FinishedWork: 0.99, Quality: 30, LastMonth: start)
        };
        competitors.UpcomingReleases.Add((studio, project, 1));
        string work = CompetitorAI.GetRivalWorkId(studio, project);
        var delay = StudioCommands.Execute(game, $"/execute as #{owner} run project delay {work} 2");
        Require(delay.Success && Pending().Single().game.CommandReleaseNotBefore == earliest,
            $"rival project delay failed: {delay.Code} {string.Join(" | ", delay.Lines)}");

        for (int month = start + 1; month < earliest; month++)
        {
            Step(month);
            var pending = Pending().Single();
            Require(pending.monthsUntil == 0 && pending.game.Production is { FinishedWork: 1 } &&
                pending.game.CommandReleaseNotBefore == earliest && !Released().Any(),
                $"rival did not finish normally or was published early in month {month}");
        }

        Step(earliest);
        var shipped = Released().Single();
        Require(!Pending().Any() && shipped.ReleaseMonth == earliest &&
            shipped.MarketSales is { Account: not null, AwaitingMarketOpen: false },
            "rival was not published to its normal market at the deferred month");
        Step(earliest + 1);
        Require(!Pending().Any() && Released().Single().ReleaseMonth == earliest,
            "rival release was queued or listed twice after the next monthly close");
        Print("RIVAL_RELEASE", new { company = owner, work, ready = start + 1, earliest,
            listed = shipped.ReleaseMonth, listings = Released().Count(), followup = game.GameMonth });

        System.Collections.Generic.IEnumerable<(AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil)> Pending() =>
            competitors.UpcomingReleases.Where(row => row.studio == studio && row.game.WorkSerial == serial);
        System.Collections.Generic.IEnumerable<AIStudio.AIGameRelease> Released() =>
            studio.Releases.Where(title => title.WorkSerial == serial);
        void Step(int month) => Require(game.StepIndustryMonth() && game.GameMonth == month,
            $"could not close real industry month {month}");
    }

    private static void Print(string step, object data) => GD.Print($"COMPANY_QA {step} {JsonSerializer.Serialize(data)}");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
