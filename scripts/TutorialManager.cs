using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Optional first-release walkthrough. The save stores the current chapter.</summary>
public partial class TutorialManager : Node
{
    // Chapter IDs are stored in saves. Keep presentation order separate.
    internal enum Chapter { Resources, Plan, Team, Develop, Release, Finance, Speed, Pause, Contract }
    internal static readonly Chapter[] Walkthrough = { Chapter.Resources, Chapter.Speed, Chapter.Pause, Chapter.Contract, Chapter.Plan,
        Chapter.Team, Chapter.Develop, Chapter.Release, Chapter.Finance };
    internal static string KeyFor(Chapter chapter) => chapter.ToString().ToLowerInvariant();
    internal string ChapterHeading => Loc.TrF("tut.chapter", Array.IndexOf(Walkthrough, Current) + 1,
        Walkthrough.Length, _game.TutorialChapterText(Current, "title"));
    private GameManager _game;
    public bool TutorialCompleted { get; private set; }
    internal bool FirstContractDelivered { get; private set; }
    public int CurrentStepIndex { get; private set; } = -1;
    internal bool Suspended { get; private set; }
    internal bool Active => CurrentStepIndex >= 0 && !TutorialCompleted && !Suspended;
    internal Chapter Current => (Chapter)CurrentStepIndex;
    internal int DisplayStep => Active ? CurrentStepIndex : -1;

    internal bool PageGuidesEnabled { get; set; } = true;
    internal HashSet<string> SeenPages { get; } = new(StringComparer.Ordinal);

    public override void _Ready()
    {
        _game = GetNode<GameManager>("..");
    }

    public void StartTutorial()
    {
        if (!TutorialCompleted && CurrentStepIndex < 0) SetChapter(Chapter.Resources);
    }

    public void ResetTutorial()
    {
        TutorialCompleted = false;
        // Replaying the instructions must preserve this company’s delivery history and page preferences.
        Suspended = false;
        SetChapter(Chapter.Resources);
    }

    internal void Suspend()
    {
        if (!Active) return;
        Suspended = true;
        _game.MarkHUDDirty();
    }

    internal void Resume()
    {
        if (!Suspended) return;
        Suspended = false;
        RecheckCondition();
        _game.MarkHUDDirty();
    }

    public void SkipAll()
    {
        _game.SetIndustryRescueMode(false);
        CompleteTutorial();
    }

    internal void CompleteTutorial()
    {
        Suspended = false;
        TutorialCompleted = true;
        CurrentStepIndex = -1;
        _game.MarkHUDDirty();
    }

    public void LoadProgress(int stepIndex, bool completed)
    {
        // Preserve the chapter reached by saves made before the contract lesson existed.
        bool pastIntro = (Chapter)stepIndex is Chapter.Plan or Chapter.Team or Chapter.Develop or Chapter.Release or Chapter.Finance;
        RestoreProgress(stepIndex, completed, pastIntro);
    }

    internal void RestoreProgress(int stepIndex, bool completed, bool firstContractDelivered, bool suspended = false)
    {
        FirstContractDelivered = firstContractDelivered;
        TutorialCompleted = completed;
        CurrentStepIndex = !TutorialCompleted && Array.IndexOf(Walkthrough, (Chapter)stepIndex) >= 0 ? stepIndex : -1;
        Suspended = suspended && CurrentStepIndex >= 0;
        _game.MarkHUDDirty();
    }

    internal void NextLesson()
    {
        if (!Active) return;
        if (Current is Chapter.Resources or Chapter.Speed or Chapter.Pause) { FinishIntroStep(Current); return; }
        int next = Array.IndexOf(Walkthrough, Current) + 1;
        if (next == Walkthrough.Length) CompleteTutorial();
        else SetChapter(Walkthrough[next]);
    }

    internal void FinishIntroStep(Chapter step)
    {
        if (!Active || Current != step) return;
        switch (step)
        {
            case Chapter.Resources: SetChapter(Chapter.Speed); break;
            case Chapter.Speed: SetChapter(Chapter.Pause); break;
            case Chapter.Pause: SetChapter(_game.ReadTutorialBusinessChapter()); break;
        }
    }

    internal void RecheckCondition()
    {
        if (!Active || Current is Chapter.Resources or Chapter.Speed or Chapter.Pause) return;
        var business = _game.ReadTutorialBusinessChapter();
        // Reading ahead does not sign contracts or create projects. Do not snap back on HUD refresh.
        if (Array.IndexOf(Walkthrough, business) > Array.IndexOf(Walkthrough, Current)) SetChapter(business);
    }

    internal void RecordContractDelivery()
    {
        if (FirstContractDelivered) return;
        FirstContractDelivered = true;
        if (Active && Current == Chapter.Contract)
        {
            SeenPages.Add("contracts");
            _game.CloseFirstContractWindows();
        }
        RecheckCondition();
    }

    public void NotifyAction(string action)
    {
        if (action is "project_created" or "concept_planning_started" or "development_started" or "project_polishing" or "game_released")
            RecheckCondition();
    }

    private void SetChapter(Chapter chapter)
    {
        if (CurrentStepIndex == (int)chapter) return;
        CurrentStepIndex = (int)chapter;
        if (chapter == Chapter.Contract) _game.EnsureTutorialContractOffer();
        _game.MarkHUDDirty();
    }

    public List<GameGenre> GetAvailableGenres() => _game.EraGenres().ToList();
    public List<GameTheme> GetAvailableThemes() => Enum.GetValues<GameTheme>().ToList();
    public bool CanResearchTech => true;
    public bool CanCommercializeEngine => true;
}
