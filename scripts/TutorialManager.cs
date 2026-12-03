using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Optional first-release walkthrough. The save stores the current chapter.</summary>
public partial class TutorialManager : Node
{
    // Chapter IDs are stored in saves. Keep presentation order separate.
    internal enum Chapter { Resources, Plan, Team, Develop, Release, Finance, Speed, Pause }
    internal static readonly Chapter[] Walkthrough = { Chapter.Resources, Chapter.Speed, Chapter.Pause, Chapter.Plan,
        Chapter.Team, Chapter.Develop, Chapter.Release, Chapter.Finance };
    internal static string KeyFor(Chapter chapter) => chapter.ToString().ToLowerInvariant();
    internal string ChapterHeading => Loc.TrF("tut.chapter", Array.IndexOf(Walkthrough, Current) + 1,
        Walkthrough.Length, Loc.Tr($"tut.{KeyFor(Current)}.title"));
    private GameManager _game;
    public bool TutorialCompleted { get; private set; }
    public int CurrentStepIndex { get; private set; } = -1;
    internal bool Active => CurrentStepIndex >= 0 && !TutorialCompleted;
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
        if (!TutorialCompleted && !Active) SetChapter(Chapter.Resources);
    }

    public void ResetTutorial()
    {
        TutorialCompleted = false;
        SeenPages.Clear();
        SetChapter(Chapter.Resources);
    }

    public void SkipAll()
    {
        CompleteTutorial();
    }

    internal void CompleteTutorial()
    {
        TutorialCompleted = true;
        CurrentStepIndex = -1;
        _game.MarkHUDDirty();
    }

    public void LoadProgress(int stepIndex, bool completed)
    {
        TutorialCompleted = completed;
        CurrentStepIndex = !TutorialCompleted && stepIndex >= 0 && stepIndex < Walkthrough.Length ? stepIndex : -1;
        _game.MarkHUDDirty();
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
        var next = _game.ReadTutorialBusinessChapter();
        // The playtest can send a build back into development before its release date.
        if (Current == Chapter.Release && next == Chapter.Develop) return;
        SetChapter(next);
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
        _game.MarkHUDDirty();
    }

    public List<GameGenre> GetAvailableGenres() => Enum.GetValues<GameGenre>().ToList();
    public List<GameTheme> GetAvailableThemes() => Enum.GetValues<GameTheme>().ToList();
    public bool CanResearchTech => true;
    public bool CanCommercializeEngine => true;
}
