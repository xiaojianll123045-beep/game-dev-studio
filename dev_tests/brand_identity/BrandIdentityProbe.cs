using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class BrandIdentityProbe : Node
{
    private const int Year = 1960;
    private const ulong Seed = 197601;
    private const string LegacyHash = "80518883814BF76776EBA970B08F25191F36F3115F8D517589FF035E836DFA62";
    private const string CurrentSlot = "user://brand-current.json";
    private const string LegacySlot = "user://brand-legacy.json";
    private const string ResavedSlot = "user://brand-legacy-resaved.json";
    private const string PlayerName = "原名・Brand QA";
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    public override async void _Ready()
    {
        try
        {
            string userPath = VerifyLaunch();
            GD.Print($"BRAND_IDENTITY PROFILE {userPath}");
            GlobalSettings.EnsureLoaded();
            Loc.Init();
            VerifyCodecAndOffice();
            var game = await StartCareer();
            await VerifySave(game);
            VerifySearchAndTrades(game);
            GD.Print("BRAND_IDENTITY PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"BRAND_IDENTITY FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private string VerifyLaunch()
    {
        Require(SceneFilePath == "res://dev_tests/brand_identity/brand_identity.tscn" && SteamManager.QaIsolationActive,
            "Launch the Debug scene through dev_tests/brand_identity/run.ps1 with Steam QA isolation active");
        string app = OS.GetEnvironment("APPDATA"), local = OS.GetEnvironment("LOCALAPPDATA");
        Require(Path.IsPathFullyQualified(app) && Path.IsPathFullyQualified(local), "Absolute isolated APPDATA and LOCALAPPDATA required");
        string profile = Full(app);
        string root = Full(ProjectSettings.GlobalizePath("res://.godot/brand-identity-qa"));
        string userPath = Full(ProjectSettings.GlobalizePath("user://"));
        Require(string.Equals(profile, Full(local), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Path.GetDirectoryName(profile), root, StringComparison.OrdinalIgnoreCase) &&
            userPath.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            $"Use a fresh profile directly under {root}; got {userPath}");
        Require(Guid.TryParse(OS.GetEnvironment("GDT_BRAND_QA_MVID"), out var expected) &&
            expected == typeof(GameManager).Module.ModuleVersionId, "Loaded Debug assembly MVID must match the launcher lock");
        return userPath;

        static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static void VerifyCodecAndOffice()
    {
        Loc.SetLang(0);
        const int v1 = 1 << 30;
        int last = v1 | (BrandLexicon.CombinationCount - 1);
        Require(BrandLexicon.CombinationCount == 10_208_000 && BrandNameCodec.CombinationIndex(v1) == 0 &&
            BrandNameCodec.CombinationIndex(last) == 10_207_999, "V1 combination endpoints");
        foreach (int invalid in new[] { 0, 1, -1, v1 | BrandLexicon.CombinationCount, v1 | (63 << 24) })
            Require(BrandNameCodec.CombinationIndex(invalid) < 0 && BrandNameCodec.Original(invalid) == "", "reject invalid code");
        Require(BrandNameCodec.Translated(v1, "unregistered_locale") == BrandNameCodec.Original(v1), "unknown locale falls back to English");
        Require(BrandNameCodec.Translated(v1, "zh") != BrandNameCodec.Original(v1), "bundled Chinese roots load");

        var office = new OfficeStudioView("studio/brand-qa", "Legacy Name", true, 0, Array.Empty<OfficeStudioRelease>(), null);
        var omitted = JsonSerializer.SerializeToElement(office);
        Require(!omitted.TryGetProperty("BinaryNameId", out _) && OfficeName(omitted) == office.Name, "missing office code keeps old Name");
        foreach (object invalid in new object[] { 0, -1, 1, uint.MaxValue, 1.5, "1073741824" })
        {
            var row = JsonSerializer.SerializeToElement(new { office.Id, office.Name, BinaryNameId = invalid });
            Require(OfficeName(row) == office.Name, $"office old-name fallback for {invalid}");
        }
        var valid = JsonSerializer.SerializeToElement(office with { BinaryNameId = v1 });
        Require(valid.GetProperty("Id").GetString() == office.Id && valid.GetProperty("Name").GetString() == office.Name &&
            valid.GetProperty("BinaryNameId").GetInt32() == v1 &&
            OfficeName(valid) == BrandNameCodec.Display(v1, Loc.CurrentLangCode, GameManager.DirectoryMode, office.Name), "office valid code is numeric and display-only");
        var local = CompanyBrandIdentity.Create("brand-qa", office.Name, v1);
        var shared = CompanyBrandIdentity.Create(office.Id, office.Name, v1);
        Require(local.Logo == shared.Logo && local.LogoSeed == shared.LogoSeed, "valid logo unaffected by studio/ prefix");
        GD.Print("BRAND_IDENTITY CODEC_OFFICE valid=true missing=true invalid=true prefixedId=true");
    }

    private static string OfficeName(JsonElement row) => (string)Invoke(typeof(StudioOfficeDesk), null, "StudioDisplayName", row);

    private async Task<GameManager> StartCareer()
    {
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.IndustryCareerStarted = true;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        Loc.SetLang(1);
        GD.Seed(Seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(Seed);
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(Year, region, WorldOpening.For(Year).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = PlayerName;
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 240 && game.AnnualHistory == null; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(game.AnnualHistory != null && game.HasStudioClock && game.GameMonth == 0, "production career at M0");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return game;
    }

    private async Task VerifySave(GameManager game)
    {
        var ai = (CompetitorAI)Field(game, "_competitor");
        var studio = ai.Studios.First(s => game.GetCompanyBrand(s).BinaryNameId.HasValue);
        string oldName = studio.Name;
        string key = IndustryReplay.StudioKey(oldName);
        int id = game.CompetitorCompanyId(oldName);
        var english = game.GetCompanyBrand(studio);
        Require(english.OriginalName.Length > 0 && english.BinaryNameId.HasValue, "annual brand handoff");
        Require(GameManager.RivalTechCompany(oldName) == "studio/" + key, "office prefix uses original stable key");
        var original = Manifest(game);
        GlobalSettings.Language = 1;
        Invoke(typeof(GameManager), game, "ChangeDeskLanguage", 0);
        Require(Loc.CurrentLangCode == "zh", "desk selects Chinese");
        var chinese = game.GetCompanyBrand(studio);
        Require(chinese.OriginalName == english.OriginalName && chinese.TranslatedName != english.TranslatedName &&
            chinese.LogoSeed == english.LogoSeed && chinese.Logo == english.Logo && chinese.BinaryNameId == english.BinaryNameId, "locale changes only rendered translation");
        Invoke(typeof(GameManager), game, "ChangeDeskLanguage", 1);
        game.CloseAll();
        Require(Loc.CurrentLangCode == "en" && original == Manifest(game) && game.Founder.CompanyName == PlayerName, "language round trip preserves old names, IDs and replay state");

        Require(game.ApplySaveSlot(CurrentSlot, true), "save current career");
        Require(game.ApplySaveSlot(CurrentSlot, false), "reload current career");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var returned = ai.Studios.Single(s => s.Name == oldName);
        Require(game.CompetitorCompanyId(oldName) == id && game.GetCompanyBrand(returned) == english &&
            Manifest(game) == original, "brand code, names, ID, logo and replay survive save/reload");

        using var current = SaveFileIO.Read(CurrentSlot);
        var payload = JsonNode.Parse(current.RootElement.GetRawText()).AsObject();
        var campaign = payload["industryCampaign"].AsObject();
        var history = campaign["AnnualHistory"].AsObject();
        foreach (var firm in history["Snapshot"]["Firms"].AsArray())
            firm.AsObject().Remove(nameof(WorldAnnualFirm.BinaryNameId));
        campaign["CompanyRegister"].AsObject().Remove(nameof(IndustryCompanyRegister.BrandNames));
        var snapshot = history["Snapshot"].Deserialize<WorldAnnualSnapshot>();
        string legacyHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));
        Require(legacyHash == LegacyHash, $"pre-brand 1960 hash from Atlas receipt: {legacyHash}");
        history["SnapshotHash"] = LegacyHash;
        campaign["AnnualHandoff"]["SnapshotHash"] = LegacyHash;
        SaveFileIO.WriteAtomic(LegacySlot, payload.ToJsonString());
        Require(game.ApplySaveSlot(LegacySlot, false), "production load of reconstructed pre-brand schema");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var oldBrand = game.GetCompanyBrand(ai.Studios.Single(s => s.Name == oldName));
        Require(game.AnnualHistory.SnapshotHash == LegacyHash && game.CompetitorCompanyId(oldName) == id &&
            oldBrand.BinaryNameId == null && oldBrand.OriginalName == oldName && oldBrand.TranslatedName == oldName &&
            game.Founder.CompanyName == PlayerName, "legacy name, old ID, no brand code and frozen hash");
        Require(game.ApplySaveSlot(ResavedSlot, true), "resave legacy career");
        using var resaved = SaveFileIO.Read(ResavedSlot);
        var restored = resaved.RootElement.GetProperty("industryCampaign");
        Require(!restored.GetProperty("CompanyRegister").TryGetProperty("BrandNames", out _) &&
            restored.GetProperty("AnnualHistory").GetProperty("SnapshotHash").GetString() == LegacyHash &&
            restored.GetProperty("AnnualHandoff").GetProperty("SnapshotHash").GetString() == LegacyHash, "resave retains pre-brand archive format and linked hash");
        GD.Print($"BRAND_IDENTITY SAVE id={id} key={key} code={english.BinaryNameId} legacyHash={LegacyHash}");
    }

    private static string Manifest(GameManager game)
    {
        string save = (string)Invoke(typeof(GameManager), game, "BuildSaveJson");
        using var document = JsonDocument.Parse(save);
        var root = document.RootElement;
        var campaign = root.GetProperty("industryCampaign");
        return JsonSerializer.Serialize(new {
            Competitors = root.GetProperty("competitors").EnumerateArray().Select(s => s.GetProperty("name").GetString()).ToArray(),
            Replay = campaign.GetProperty("Replay"),
            Register = campaign.GetProperty("CompanyRegister")
        });
    }

    private static void VerifySearchAndTrades(GameManager game)
    {
        var ai = (CompetitorAI)Field(game, "_competitor");
        var industry = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Members).GetValue(game);
        var register = industry.CompanyRegister;
        Require(register.Companies.Count > 0, "production registration exists");
        // Create equal Chinese display text without weakening the production code-uniqueness guard.
        int firstCode = 1 << 30;
        int secondCode = firstCode | 1;
        int language = BrandLexicon.LanguageIndex("zh");
        var lexicons = (Array)typeof(BrandLexicon).GetField("Localized", Members).GetValue(null);
        object lazy = lexicons.GetValue(language);
        var lexicon = lazy.GetType().GetProperty("Value").GetValue(lazy);
        var roots = (string[])lexicon.GetType().GetProperty("Themes").GetValue(lexicon);
        string previous = roots[2];
        roots[2] = roots[1];
        try
        {
            var a = AddIssuer(register, ai, "Brand QA Issuer Alpha", firstCode, 10, 3000);
            var b = AddIssuer(register, ai, "Brand QA Issuer Beta", secondCode, 20, 7000);
            int idA = game.CompetitorCompanyId(a.Name), idB = game.CompetitorCompanyId(b.Name);
            Require(idA > 0 && idB > 0 && idA != idB, "distinct registered issuer IDs");
            Loc.SetLang(0);
            var ba = game.GetCompanyBrand(a);
            var bb = game.GetCompanyBrand(b);
            Require(ba.OriginalName != bb.OriginalName && ba.TranslatedName == bb.TranslatedName &&
                ba.BinaryNameId != bb.BinaryNameId && ba.LogoSeed != bb.LogoSeed, "controlled identical translation with distinct source names and codes");
            Invoke(typeof(GameManager), game, "ShowCompanyPanel");
            var panel = (Node)Field(game, "_companyPanel");
            var search = (LineEdit)panel.FindChild("CompanyBrandSearch", true, false);
            Require(search != null, "enterprise search field");
            CheckRows(ba.TranslatedName, 2);
            CheckRows(ba.OriginalName, 1, a.Name);
            CheckRows(b.Name, 1, b.Name);
            var mode = (OptionButton)panel.FindChild("CompanyBrandMode", true, false);
            Require(mode != null, "enterprise name mode selector");
            int originalIndex = mode.GetItemIndex((int)BrandNameMode.Original);
            mode.Select(originalIndex);
            mode.EmitSignal(OptionButton.SignalName.ItemSelected, originalIndex);
            Require(GameManager.DirectoryMode == BrandNameMode.Original, "production name-mode toggle");
            CheckRows(ba.TranslatedName, 2);
            var markA = (Texture2D)Invoke(typeof(GameManager), game, "BrandMark", ba);
            Require(markA != null && ReferenceEquals(markA, Invoke(typeof(GameManager), game, "BrandMark", ba)), "Godot SVG generation and stable Logo cache");

            var cash = game.ResMgr;
            cash.Money = 10_000;
            Require(ai.TryTradeStudioShares(a, StudioShares.Public, 2, a.SharePrice) && a.PlayerShares == 2 && b.PlayerShares == 0 && cash.Money == 9980, "buy A only");
            Require(ai.TryTradeStudioShares(b, StudioShares.Public, 3, b.SharePrice) && a.PlayerShares == 2 && b.PlayerShares == 3 && cash.Money == 9920, "buy B only");
            float expected = cash.Money + StudioShares.SaleProceeds(1, a.SharePrice);
            Require(ai.TryTradeStudioShares(a, StudioShares.Player, 1, a.SharePrice) && a.PlayerShares == 1 &&
                b.PlayerShares == 3 && Math.Abs(cash.Money - expected) < 0.01f && a.Money == 3000 && b.Money == 7000, "sell A without mutating B or issuer cash");
            Require(cash.Cashbook.TakeLast(3).Select(s => s.Detail).SequenceEqual(new[] { a.Name, b.Name, a.Name }), "cashbook attributes all trades by legacy issuer name");
            Require(game.CompetitorCompanyId(a.Name) == idA && game.CompetitorCompanyId(b.Name) == idB, "trade retains both IDs");
            GD.Print($"BRAND_IDENTITY COLLISION idA={idA} idB={idB} codeA={ba.BinaryNameId} codeB={bb.BinaryNameId} cash={cash.Money}");

            void CheckRows(string query, int count, string only = null)
            {
                search.Text = query;
                search.EmitSignal(LineEdit.SignalName.TextChanged, query);
                var rows = (Node)Field(game, "_companyList");
                string[] keys = rows.GetChildren().Where(n => !n.IsQueuedForDeletion() && n.HasMeta("company_key"))
                    .Select(n => n.GetMeta("company_key").AsString()).Where(k => k == a.Name || k == b.Name).ToArray();
                Require(keys.Length == count && (only == null || keys[0] == only), $"query {query} returns the correct issuer rows");
            }
        }
        finally
        {
            roots[2] = previous;
        }
    }

    private static AIStudio AddIssuer(IndustryCompanyRegister registry, CompetitorAI ai, string name, int code, float price, float cash)
    {
        var studio = new AIStudio { Name = name, Money = cash, IsListed = true, SharesOutstanding = 100, SharePrice = price };
        studio.Shareholders[StudioShares.Founder] = 70;
        studio.Shareholders[StudioShares.Public] = 30;
        ai.Studios.Add(studio);
        string key = IndustryReplay.StudioKey(name);
        registry.Register(key);
        registry.RecordBrand(key, code);
        return studio;
    }

    private static object Field(object owner, string name) => owner.GetType().GetField(name, Members).GetValue(owner);
    private static object Invoke(Type type, object owner, string name, params object[] args) => type.GetMethod(name, Members).Invoke(owner, args);
    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }
}
