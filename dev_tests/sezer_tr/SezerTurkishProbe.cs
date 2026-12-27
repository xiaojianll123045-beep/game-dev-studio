#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

public partial class SezerTurkishProbe : Node
{
    private static readonly Regex Foreign = new(@"[Ͱ-ԯ֐-ࣿ฀-๿぀-ヿ㐀-鿿가-힯豈-﫿�]", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"[{][0-9]+[^}]*[}]");
    private static readonly Regex RawKey = new(@"^(?:[a-z][a-z0-9_]*[.]){2,}[a-zA-Z0-9_]+$");
    private const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<string> _findings = new();

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async Task Frames(int count = 4)
    {
        for (int n = 0; n < count; n++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task<T> WaitFor<T>(Func<T> probe, string target) where T : class
    {
        for (int n = 0; n < 450; n++)
        {
            if (probe() is { } value) return value;
            await Frames(1);
        }
        throw new InvalidOperationException("Missing " + target);
    }

    private static IEnumerable<T> Visible<T>(Node root) where T : Control => root.FindChildren("*", "", true, false)
        .OfType<T>().Where(control => control.IsVisibleInTree() && !control.IsQueuedForDeletion());

    private static Button NamedButton(Node root, string name) => Visible<Button>(root).FirstOrDefault(b => b.Name == name && !b.Disabled);
    private static Button TextButton(Node root, string text) => Visible<Button>(root).FirstOrDefault(b => b.Text == text && !b.Disabled);
    private static void Press(Button button) => button.EmitSignal(BaseButton.SignalName.Pressed);

    private void Check(bool result, string finding)
    {
        if (result) return;
        _findings.Add(finding);
        GD.Print("SEZER TR FAIL " + finding);
    }

    private void Surface(string surface, Node root, params string[] expected)
    {
        var texts = Visible<Control>(root).Select(c => c switch
        {
            RichTextLabel rich => rich.GetParsedText(),
            Label label => label.Text,
            Button button => button.Text,
            LineEdit entry => entry.Text,
            _ => ""
        }).Where(text => !string.IsNullOrWhiteSpace(text)).Distinct().ToArray();
        foreach (string sample in expected)
            Check(texts.Contains(sample), $"{surface} missing [{sample}]");
        foreach (string text in texts)
            Check((!Foreign.IsMatch(text) || Loc.LangLabels.Contains(text)) && !RawKey.IsMatch(text) && !Placeholder.IsMatch(text),
                $"{surface} unexpected [{text}]");
        Check(texts.Length > 0, surface + " has no visible text");
        GD.Print($"SEZER TR SURFACE {surface} ({texts.Length}) [{string.Join(" | ", expected)}]");
    }

    private void CheckTutorialAssets(int turkish)
    {
        GlobalSettings.EnsureLoaded();
        Loc.Init();
        Loc.SetLang(turkish);
        var expected = new (string Key, string Text)[]
        {
            ("tut.monthly.continue", "Görev çubuğunda “Devam” düğmesine bas, ardından simülasyonu duraklatmayı dene. Boşluk tuşuyla da zamanı durdurup yeniden başlatabilirsin."),
            ("tut.monthly.pause", "Görev çubuğundaki “Duraklat” düğmesine bas. Simülasyon duraklatılmışken sözleşmeleri inceleyebilir ve ekip atayabilirsin."),
            ("tut.monthly.resume", "Bir ay ilerlemek için “Sonraki ay”, ekibinin çalışmayı sürdürmesi için “Devam” düğmesine bas."),
            ("tut.monthly.contract", "“Sonraki ay” düğmesiyle bir ay ilerle veya simülasyonu akışına bırak. Ekibin işi teslim edip kalan ödemeyi aldığında ilk oyununu planlayabilirsin."),
            ("tut.monthly.clock", "Görev çubuğu geçerli ayı gösterir. Bir ayın hesaplarını kapatmak için “Sonraki ay”, her ay otomatik kapanış için “Devam” düğmesine bas. Hızı 1×, 2× veya 3× olarak ayarla. Zamanı durdurmak için “Duraklat” düğmesine bas."),
            ("tut.plan.action", "Proje planlamasını aç"),
            ("recruit.pay_example", "R maaş kademesindeki bir SSR çalışan, aylık ¥10,000 ile işe başlar. UR rütbesine terfi ettiğinde maaş kademesi SR’ye yükselir ve taban maaşı ¥15,000 olur."),
            ("tut.team.title", "Geliştirme ekibini ata"),
            ("tut.team.nudge", "Konsept planlamasına başlamak için boşta olan bir ekip seç."),
            ("tut.team.action", "Ekip atama ekranını aç"),
            ("tut.develop.title", "Geliştirmeyi ilerlet ve mesajları kontrol et"),
            ("tut.develop.nudge", "Konsepti onayla ve zamanı ilerlet. Yapım başladığında sprint mesajını kontrol et."),
            ("tut.develop.action", "Proje ilerlemesini aç"),
            ("tut.release.title", "Oynanış testi geri bildirimini incele ve oyunu yayımla"),
            ("tut.release.nudge", "Oynanış testi geri bildirimini incele ve oyunu ne zaman yayımlayabileceğini kontrol et."),
            ("tut.finance.nudge", "İlk oyunun yayımlandı. Hesap defterine hangi ödemelerin işlendiğine bak, ardından bir sonraki adımına karar ver."),
            ("tut.spotlight.assign", "Boşta olan bir ekibin yanındaki atama düğmesine bas. İşaretli bir çalışan, belirtilen maaş kademesinden ücret alır ve o kademedeki bir iş arkadaşı ayrılırsa da ücretini korur."),
            ("tut.spotlight.wait_concept", "Ekibin konsepti tamamlayana kadar zamanın ilerlemesine izin ver. Yapım kendiliğinden başlar."),
            ("tut.spotlight.sprint_plan", "Bütçene uygun görevleri seç ve sprinti başlat."),
            ("tut.spotlight.budget", "Bütçeyi kontrol et, ardından projeyi oluşturup ekibi ata."),
            ("tut.window.production.title", "Yapımı ilerlet"),
            ("tut.window.contracts.title", "Boşta olan bir ekiple sözleşmelerden gelir elde et"),
            ("tut.window.contracts.next", "Boşta olan bir ekibin varsa uygun sözleşmelere göz at."),
        };
        foreach (var (key, text) in expected)
        {
            string actual = Loc.Tr(key);
            Check(actual == text && !Foreign.IsMatch(actual) && !Placeholder.IsMatch(actual), $"{key}: [{actual}]");
            GD.Print($"SEZER TR TUTORIAL {key}: [{actual}]");
        }
        foreach (var chapter in TutorialManager.Walkthrough.Skip(2))
        {
            string key = "tut." + TutorialManager.KeyFor(chapter) + ".";
            foreach (string part in new[] { "title", "nudge", "body", "action" })
            {
                string text = Loc.Tr(key + part);
                Check(text != key + part && text != Loc.TrForLanguage(1, key + part) &&
                    !Foreign.IsMatch(text) && !Placeholder.IsMatch(text), $"{key}{part}: [{text}]");
            }
        }
        Check(Loc.TrF("tut.chapter", 6, 9, Loc.Tr("tut.team.title")) == "Adım 6/9 · Geliştirme ekibini ata", "step 6 header format");
        Check(Loc.TrF("tut.chapter", 7, 9, Loc.Tr("tut.develop.title")) == "Adım 7/9 · Geliştirmeyi ilerlet ve mesajları kontrol et", "step 7 header format");
    }

    private async void Run()
    {
        var tree = GetTree();
        if (!SteamManager.QaIsolationActive || DisplayServer.GetName() == "headless")
        {
            GD.PrintErr("SEZER TR requires native Windows and the Steam QA profile guard");
            tree.Quit(78);
            return;
        }
        try
        {
            int turkish = Array.IndexOf(Loc.LangNames, "tr");
            if (OS.GetCmdlineUserArgs().Contains("--tutorial-assets"))
            {
                CheckTutorialAssets(turkish);
                GD.Print(_findings.Count == 0 ? "SEZER TR TUTORIAL ASSETS PASS" : $"SEZER TR TUTORIAL ASSETS FAILED ({_findings.Count})");
                tree.Quit(_findings.Count == 0 ? 0 : 1);
                return;
            }
            Check(Loc.ResolveLanguage(-1, "turkish", "en_US") == turkish && Loc.ResolveLanguage(-1, "", "tr_TR") == turkish
                && Loc.ResolveLanguage(turkish, "schinese", "zh_CN") == turkish, "Turkish language routing");
            Reparent(tree.Root);
            tree.ChangeSceneToFile("res://scenes/menu.tscn");
            var menu = await WaitFor(() => tree.CurrentScene as MenuManager, "menu scene");
            var firstLaunch = await WaitFor(() => menu.FindChild("FirstLaunchNotice", true, false), "first launch notice");
            Surface("first launch", firstLaunch, "Erken Erişim Bildirimi", "Anladım");
            Press(TextButton(firstLaunch, "Anladım"));
            await WaitFor(() => TextButton(menu, Loc.Tr("menu.new_game")), "main menu");
            Check(Loc.CurrentLangCode == "tr" && TranslationServer.GetLocale().StartsWith("tr", StringComparison.Ordinal), "Turkish engine locale");
            Surface("main menu", menu, Loc.Tr("menu.new_game"));
            Press(await WaitFor(() => TextButton(menu, Loc.Tr("menu.settings")), "settings entry"));
            var picker = await WaitFor(() => NamedButton(menu, "SettingsLanguage"), "settings language entry");
            Surface("settings", menu, "Ayarlar");
            Press(picker);
            var languages = await WaitFor(() => menu.FindChild("LanguagePage", true, false) as Control, "language browser");
            Surface("language browser", languages, "✓  Türkçe", "Otomatik (Steam / sistem)");
            Press(await WaitFor(() => NamedButton(languages, "Language_tr"), "Turkish language option"));
            await Frames(20);
            menu = tree.CurrentScene as MenuManager ?? throw new InvalidOperationException("Menu lost after choosing Turkish");
            Check(Loc.PreferenceIndex == turkish && GlobalSettings.Language == turkish, "Turkish preference selected");
            if (NamedButton(menu, "WindowClose") is { } close) Press(close);
            await Frames(8);
            Press(await WaitFor(() => TextButton(menu, Loc.Tr("menu.new_game")), "new game entry"));
            var game = await WaitFor(() => tree.CurrentScene as GameManager, "new game scene");
            var opening = await WaitFor(() => game.FindChild("CareerOpening", true, false) as ConfirmationDialog, "opening form");
            var openingOk = opening.GetOkButton();
            await WaitFor(() => openingOk.Disabled ? null : openingOk, "enabled opening confirmation");
            Surface("opening form", opening, Loc.Tr("opening.founder"));
            opening.Hide();
            opening.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            await Frames();
            var start = await WaitFor(() => NamedButton(game, "FounderStart"), "founder start");
            Surface("founder setup", game, start.Text);
            Press(start);
            await Frames();
            if (game.FindChild("FounderUnusedPointsConfirm", true, false) is ConfirmationDialog { Visible: true } unused)
            {
                Surface("founder unused points", unused, Loc.Tr("founder.start"));
                unused.Hide();
                unused.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            }
            var offer = await WaitFor(() => game.FindChild("TutorialOffer", true, false) as Control, "tutorial offer");
            Surface("tutorial offer", offer, Loc.Tr("tut.offer.title"), Loc.Tr("tut.offer.start"));
            Press(NamedButton(offer, "StartTutorial"));
            var guide = await WaitFor(() => Visible<Control>(game).FirstOrDefault(c => c.Name == "TutorialSpotlight"), "tutorial card");
            Surface("tutorial card", guide, Loc.TrF("tut.chapter", 1, TutorialManager.Walkthrough.Length, "Hesap defterini aç"));
            var tutorial = game.GetNode<TutorialManager>("TutorialManager");
            tutorial.SkipAll();
            await Frames();
            new GameDevPopup(game).ShowNewProject();
            var primary = await WaitFor(() => NamedButton(game, "WizardPrimary"), "first-game wizard primary button");
            Surface("first game wizard", game, primary.Text);
            var wizard = Visible<DragPanel>(game).Single(panel => panel.IsAncestorOf(primary));
            game.CloseManagementPanel(wizard);
            await Frames();

            var intelligence = new VBoxContainer();
            AddChild(intelligence);
            var belief = new CompetitorBelief(0, 1, false, 0, 0, 0, 0, 0, null, null, null, null, null, 0, null, null, null, null)
            { Recruitment = new CompetitorRecruitmentObservation(game.GameMonth, game.GameMonth, "corporate", 7) };
            typeof(GameManager).GetMethod("DrawCompetitorPlanningSignals", InstancePrivate).Invoke(game, new object[] { intelligence, belief });
            var hiring = Visible<Label>(intelligence).Single(l => l.Text.StartsWith("İşe alım odağı · ", StringComparison.Ordinal)).Text;
            Check(hiring.EndsWith("Tahmini açık pozisyon sayısı: 7", StringComparison.Ordinal), "Turkish recruitment count");
            Surface("competitor recruitment", intelligence, hiring);
            intelligence.QueueFree();
            Check(Loc.Tr("stage_plan.concept") != Loc.TrForLanguage(1, "stage_plan.concept"), "Turkish keyed stage translates");
            const string fallback = "Sezer synthetic fallback";
            Loc.MergeBuiltInDictionary("en", new() { ["sezer.probe.fallback"] = fallback });
            Check(Loc.Tr("sezer.probe.fallback") == fallback, "missing Turkish key falls back to English");
            Check(Loc.Tr("sezer.probe.missing") == "sezer.probe.missing", "unknown key stays visible for diagnosis");

            var signals = typeof(GameManager).GetMethod("ExecutiveSignals", InstancePrivate);
            var known = typeof(GameManager).GetField("_knownDecisions", InstancePrivate);
            var tick = typeof(GameManager).GetMethod("CheckExecutiveSkip", InstancePrivate);
            var prior = (IEnumerable<(string Id, string Text)>)signals.Invoke(game, null);
            known.SetValue(game, prior.Select(signal => signal.Id).ToHashSet());
            var project = new GameProject { Name = "Kâğıt Kuyruklu Yıldız", Phase = DevPhase.Planning,
                StagePlan = new ProjectStagePlan { Target = PlanTarget.Concept } };
            Services.GameDevManager.Projects.Add(project);
            string reason = "Kâğıt Kuyruklu Yıldız · Planlama bekleniyor: " + Loc.Tr("stage_plan.concept");
            try { tick.Invoke(game, null); }
            finally { Services.GameDevManager.Projects.Remove(project); }
            var notice = await WaitFor(() => Visible<Control>(game).FirstOrDefault(c => c.Name == "Notice" &&
                Visible<Label>(c).Any(l => l.Text == "Hızlı ilerleme duraklatıldı")), "executive pause notice");
            Surface("dynamic executive notice", notice, "Hızlı ilerleme duraklatıldı", reason);
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        GD.Print(_findings.Count == 0 ? "SEZER TR PASS" : $"SEZER TR FAILED ({_findings.Count})");
        tree.Quit(_findings.Count == 0 ? 0 : 1);
    }
}
#endif
