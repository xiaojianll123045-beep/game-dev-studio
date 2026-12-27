using Godot;
using System;

public partial class GameManager
{
    private const string BrandPreferencePath = "user://company_display.cfg";
    private string _brandQuery = "";
    private static BrandNameMode? _directoryMode;
    private event Action BrandModeChanged;

    internal static BrandNameMode DirectoryMode
    {
        get
        {
            if (_directoryMode.HasValue) return _directoryMode.Value;
            using var config = new ConfigFile();
            var mode = BrandNameMode.Translated;
            if (config.Load(BrandPreferencePath) == Error.Ok &&
                Enum.TryParse<BrandNameMode>(config.GetValue("directory", "mode", "").AsString(), out var saved) &&
                Enum.IsDefined(typeof(BrandNameMode), saved)) mode = saved;
            _directoryMode = mode;
            return mode;
        }
    }

    private CompanyBrand DirectoryBrand(AIStudio studio) => studio == null
        ? GetCompanyBrand("player", Founder.CompanyName) : GetCompanyBrand(studio);

    private (string Primary, string Secondary) BrandLines(CompanyBrand brand)
    {
        string original = brand.OriginalName;
        string translated = string.IsNullOrWhiteSpace(brand.TranslatedName) ? original : brand.TranslatedName;
        bool distinct = !string.Equals(original, translated, StringComparison.OrdinalIgnoreCase);
        return DirectoryMode switch
        {
            BrandNameMode.Original => (original, ""),
            BrandNameMode.OriginalFirst when distinct => (original, translated),
            BrandNameMode.TranslationFirst when distinct => (translated, original),
            _ => (translated, "")
        };
    }

    private string DirectorySortName(AIStudio studio) => BrandLines(DirectoryBrand(studio)).Primary;

    private bool MatchesDirectoryName(AIStudio studio, string key)
    {
        var brand = DirectoryBrand(studio);
        bool Match(string value) => value?.Contains(_brandQuery, StringComparison.OrdinalIgnoreCase) == true;
        return Match(brand.OriginalName) || Match(brand.TranslatedName) || Match(key);
    }

    private void AddBrandFilters(Container parent)
    {
        _brandQuery = "";
        var bar = new HBoxContainer();
        parent.AddChild(bar);
        string hint = Loc.Tr("brand.search");
        var search = new LineEdit { Name = "CompanyBrandSearch", PlaceholderText = hint, TooltipText = hint,
            AccessibilityName = hint, ClearButtonEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        bar.AddChild(search);
        var mode = new OptionButton { Name = "CompanyBrandMode", FitToLongestItem = false, ClipText = true,
            AccessibilityName = Loc.Tr("brand.display"), CustomMinimumSize = new(135, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        Theme.StyleOptionButton(mode);
        bar.AddChild(mode);
        mode.AddItem(Loc.Tr("brand.translated"), (int)BrandNameMode.Translated);
        mode.AddItem(Loc.Tr("brand.original"), (int)BrandNameMode.Original);
        mode.AddItem(Loc.Tr("brand.translation_first"), (int)BrandNameMode.TranslationFirst);
        mode.AddItem(Loc.Tr("brand.original_first"), (int)BrandNameMode.OriginalFirst);
        mode.Select(mode.GetItemIndex((int)DirectoryMode));
        mode.TooltipText = mode.AccessibilityName + " · " + mode.Text;

        void RefreshDirectory()
        {
            _selectedCompanies.Clear();
            _lastClickIndex = -1;
            _lastCompanyClicked = "";
            _hoveredCompany = null;
            ShowCompanyPanel();
            _companyScroll.ScrollVertical = 0;
        }
        search.TextChanged += value =>
        {
            if (_brandQuery == value.Trim()) return;
            _brandQuery = value.Trim();
            RefreshDirectory();
        };
        mode.ItemSelected += index =>
        {
            _directoryMode = (BrandNameMode)mode.GetItemId((int)index);
            mode.TooltipText = mode.AccessibilityName + " · " + mode.Text;
            using var config = new ConfigFile();
            config.SetValue("directory", "mode", DirectoryMode.ToString());
            if (config.Save(BrandPreferencePath) != Error.Ok) GD.PushWarning("Could not save company display preference");
            BrandModeChanged?.Invoke();
            RefreshDirectory();
        };
    }

    private void AddBrandCard(Container parent, CompanyBrand brand, Label status)
    {
        var card = new HBoxContainer { Name = "CompanyBrandCard" };
        card.AddThemeConstantOverride("separation", 12);
        parent.AddChild(card);
        card.AddChild(BrandIcon(brand, 52));
        var names = WorkspaceUi.Stack(2);
        card.AddChild(names);
        var title = WorkspaceUi.Text("", 19);
        var subtitle = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
        names.AddChild(title);
        names.AddChild(subtitle);
        names.AddChild(status);
        void RefreshNames()
        {
            var lines = BrandLines(brand);
            title.Text = lines.Primary;
            subtitle.Visible = lines.Secondary.Length > 0;
            subtitle.Text = lines.Secondary;
        }
        RefreshNames();
        BrandModeChanged += RefreshNames;
        card.TreeExiting += () => BrandModeChanged -= RefreshNames;
    }
}
