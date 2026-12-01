using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Optional first-release walkthrough. The save stores the current chapter.</summary>
public partial class TutorialManager : Node
{
    internal enum Chapter { Resources, Plan, Team, Develop, Release, Finance }
    internal static readonly string[] ChapterKeys = { "resources", "plan", "team", "develop", "release", "finance" };
    private GameManager _game;
    public bool TutorialCompleted { get; private set; }
    public int CurrentStepIndex { get; private set; } = -1;
    internal bool Active => CurrentStepIndex >= 0 && !TutorialCompleted;
    internal Chapter Current => (Chapter)CurrentStepIndex;
    internal int DisplayStep => Active ? CurrentStepIndex : -1;

    public override void _Ready()
    {
        _game = GetNode<GameManager>("..");
        TutorialCompleted = GlobalSettings.TutorialCompleted;
    }

    public void StartTutorial()
    {
        if (!TutorialCompleted && !Active) SetChapter(Chapter.Resources);
    }

    public void ResetTutorial()
    {
        TutorialCompleted = false;
        GlobalSettings.TutorialCompleted = false;
        GlobalSettings.WindowGuidesEnabled = true;
        GlobalSettings.SeenWindowGuides.Clear();
        GlobalSettings.Save();
        SetChapter(Chapter.Resources);
    }

    public void SkipAll()
    {
        GlobalSettings.WindowGuidesEnabled = false;
        CompleteTutorial();
    }

    internal void CompleteTutorial()
    {
        TutorialCompleted = true;
        CurrentStepIndex = -1;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.Save();
        _game.MarkHUDDirty();
    }

    public void LoadProgress(int stepIndex, bool completed)
    {
        TutorialCompleted = completed || GlobalSettings.TutorialCompleted;
        CurrentStepIndex = !TutorialCompleted && stepIndex >= 0 && stepIndex < ChapterKeys.Length ? stepIndex : -1;
        _game.MarkHUDDirty();
    }

    internal void FinishResources()
    {
        if (!Active || Current != Chapter.Resources) return;
        SetChapter(_game.ReadTutorialBusinessChapter());
    }

    internal void RecheckCondition()
    {
        if (!Active || Current == Chapter.Resources) return;
        var next = _game.ReadTutorialBusinessChapter();
        // The playtest can send a build back into development before its release date.
        if (Current == Chapter.Release && next == Chapter.Develop) return;
        SetChapter(next);
    }

    public void NotifyAction(string action)
    {
        if (action is "project_created" or "development_started" or "project_polishing" or "game_released")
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
