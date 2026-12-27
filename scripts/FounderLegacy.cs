using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum HeirType
{
    ProductVisionary, BusinessTycoon, TechArchitect, CreativeDirector, PeoplePerson
}

internal sealed record FounderSuccession(int Month, HeirType Heir);
internal sealed record FounderSuccessionSave(int FoundedYear, int EarlierTerms, FounderSuccession[] Elections);

public partial class FounderLegacy : Node
{
    private GameManager _gm => Services.GameManager;
    private GameDevManager _devMgr => Services.GameDevManager;

    private int _earlierTerms;
    private readonly List<FounderSuccession> _elections = new();
    private Panel _choice;
    private bool _headlessChoice;
    public int SuccessionCount => _earlierTerms + _elections.Count;
    public HeirType? CurrentHeir => _elections.LastOrDefault()?.Heir;
    // Imported earlier terms are completed history in the existing legacy save format.
    internal bool HasCompletedSuccession => SuccessionCount > 0;
    private bool ChoicePending => _headlessChoice || IsInstanceValid(_choice) && !_choice.IsQueuedForDeletion();
    public int FoundedYear { get; set; } = 1;
    public List<string> Milestones => _elections.Select((e, i) => Loc.TrF("interface.founder.succession",
        _gm.CalendarYearAt(e.Month), _earlierTerms + i + 1, Loc.Tr($"legacy.heir_{e.Heir}"))).ToList();

    internal FounderSuccessionSave Snapshot() => new(FoundedYear, _earlierTerms, _elections.ToArray());

    internal static FounderSuccessionSave Read(JsonElement root, int month)
    {
        // Older builds saved the effects but not the elections. Do not re-award elapsed terms.
        if (!root.TryGetProperty("founderSuccession", out var node)) return new(1, Math.Min(3, month / 120), Array.Empty<FounderSuccession>());
        var save = node.Deserialize<FounderSuccessionSave>();
        if (save == null || save.FoundedYear < 0 || save.EarlierTerms is < 0 or > 3 || save.Elections == null ||
            save.Elections.Length > 3 - save.EarlierTerms || save.Elections.Any(e => e == null || e.Month < 0 || e.Month > month || !Enum.IsDefined(e.Heir)) ||
            !save.Elections.Select(e => e.Month).SequenceEqual(save.Elections.Select(e => e.Month).Order()))
            throw new JsonException("Invalid founder succession history");
        return save;
    }

    internal void Restore(FounderSuccessionSave save)
    {
        if (ChoicePending) _gm.IsAnyModalOpen = false;
        if (IsInstanceValid(_choice)) _choice.QueueFree();
        _choice = null;
        _headlessChoice = false;
        FoundedYear = save.FoundedYear;
        _earlierTerms = save.EarlierTerms;
        _elections.Clear();
        _elections.AddRange(save.Elections);
    }

    public void CheckSuccession()
    {
        int year = _gm.GameYear;
        if (!ChoicePending && year - FoundedYear >= 10 * (SuccessionCount + 1) && SuccessionCount < 3)
            TriggerSuccession();
    }

    internal void CheckRetirementSuccession()
    {
        if (!ChoicePending && !HasCompletedSuccession) TriggerSuccession();
    }

    private void TriggerSuccession()
    {
        if (SuccessionDeferred) return;
        var host = _gm;
        host.IsAnyModalOpen = true;
        if (host.IndustryHeadless) { _headlessChoice = true; return; }
        var vp = _gm.GetViewport().GetVisibleRect().Size;
        var panel = new Panel { Position = new(vp.X * 0.12f, vp.Y * 0.1f), Size = new(vp.X * 0.76f, vp.Y * 0.8f) };
        Theme.ApplyPanel(panel, new Color(0.97f, 0.96f, 0.94f, 0.97f), new Color(0.5f, 0.3f, 0.8f, 0.5f), 12, 2, 6);
        _gm.UiLayer.AddChild(panel);
        _choice = panel;
        UiEscape.Bind(panel, panel.QueueFree);
        panel.TreeExited += () => {
            if (_choice != panel) return;
            _choice = null;
            host.IsAnyModalOpen = false;
        };

        var scroll = new ScrollContainer { Position = new Vector2(10, 10), Size = new Vector2(panel.Size.X - 20, panel.Size.Y - 20) };
        panel.AddChild(scroll);

        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(content);

        content.AddChild(MakeTitle(Loc.Tr("legacy.succession_title"), 22, new Color(0.4f, 0.2f, 0.7f)));
        content.AddChild(MakeText(Loc.TrF("legacy.desc", SuccessionCount + 1), 14, Theme.TextPrimary, true));

        foreach (HeirType heir in Enum.GetValues(typeof(HeirType)))
        {
            var btn = Theme.CreateButton(Loc.Tr($"legacy.heir_{heir}"), () => {
                if (_choice != panel || panel.IsQueuedForDeletion()) return;
                TryChooseHeir(heir);
            });
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            btn.AddThemeFontSizeOverride("font_size", 14);
            content.AddChild(btn);

            var hint = MakeText(Loc.Tr($"legacy.heir_{heir}_desc"), 11, Theme.TextSecondary, true);
            content.AddChild(hint);
        }
        AddSuccessionDeferralButton();
    }

    private Label MakeTitle(string text, int fontSize, Color color)
    {
        var l = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    private Label MakeText(string text, int fontSize, Color color, bool wrap)
    {
        var l = new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = wrap ? TextServer.AutowrapMode.Word : TextServer.AutowrapMode.Off };
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    internal bool TryChooseHeir(HeirType heir)
    {
        if (!ChoicePending || !Enum.IsDefined(heir)) return false;
        if (IsInstanceValid(_choice)) _choice.QueueFree();
        _choice = null;
        _headlessChoice = false;
        _gm.IsAnyModalOpen = false;
        // A slot with three inferred legacy terms has room to replace one with a recorded choice.
        if (_earlierTerms == 3) _earlierTerms--;
        ApplyHeir(heir);
        _gm.RetireDueStaff();
        return true;
    }

    private void ApplyHeir(HeirType heir)
    {
        _elections.Add(new(_gm.GameMonth, heir));
        switch (heir)
        {
            case HeirType.ProductVisionary:
                _devMgr.CompletedProjects.ForEach(p => p.FinalScore += 5);
                break;
            case HeirType.BusinessTycoon:
                _devMgr.IsListed = true;
                _devMgr.SharePrice = Mathf.Max(_devMgr.SharePrice, 50f);
                Services.ResourceManager?.EarnMoney(300000, "legacy");
                break;
        }
        _gm.ShowToast("👑", Loc.TrF("legacy.applied", Loc.Tr($"legacy.heir_{heir}")), new Color(0.5f, 0.3f, 0.8f));
    }
}
