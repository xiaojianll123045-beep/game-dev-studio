using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public partial class GameManager
{
    private const int VoiceMaxTitleLength = 24;
    private static readonly (string Zh, string En, int Fee, int Quality)[] VoiceArtists = {
        ("林汐 · 普通话流行", "Lin Xi · Mandarin pop", 750, 37), ("岑羽 · 粤语与普通话民谣", "Cen Yu · Cantonese / Mandarin folk", 1650, 48),
        ("桐音 · 日语电子", "Kiri · Japanese electronica", 2800, 57), ("露弥 · 英语与普通话舞曲", "Lumi · English / Mandarin dance", 4300, 64) };
    private static readonly (string Zh, string En, int Days, int Cost, int Quality)[] VoiceTiers = {
        ("轻量制作", "Basic", 8, 1200, 4), ("标准制作", "Standard", 16, 3400, 10), ("精细制作", "Premium", 28, 7600, 16) };
    private static readonly (string Zh, string En)[] VoiceStages = { ("签约录制", "Recording"), ("音素调校", "Phoneme tuning"), ("试唱与质检", "Demo and QA"), ("待发行", "Ready to publish"), ("已发行", "Published") };
    private static readonly (string Zh, string En)[] VoiceModes = { ("标准", "Standard"), ("打磨", "Polish"), ("精修", "Fine-tune") };
    private sealed class VoiceProduct
    {
        public string Name { get; set; }
        public int Artist { get; set; }
        public int Tier { get; set; }
        public int[] PhaseDays { get; set; }
        public int BaseQuality { get; set; }
        public int Mode { get; set; }
        public int Work { get; set; }
        public int PolishWork { get; set; }
        public int Published { get; set; }
        public int Licenses { get; set; }
        public int Revenue { get; set; }
        [JsonIgnore] public int Required => PhaseDays.Sum() * 100;
        [JsonIgnore] public int Quality => Math.Min(100, BaseQuality + PolishWork / Required);
        [JsonIgnore] public int Price => 300 + Quality * Quality / 10 + Tier * 200;
        [JsonIgnore] public int Stage => Published > 0 ? 4 : Work >= Required ? 3 : Work < PhaseDays[0] * 100 ? 0 : Work < (PhaseDays[0] + PhaseDays[1]) * 100 ? 1 : 2;
        public bool AdvanceWork()
        {
            if (Work >= Required) return false;
            int added = Math.Min(Required - Work, Mode == 2 ? 68 : Mode == 1 ? 80 : 100);
            Work += added;
            PolishWork += added * Mode * 2;
            return Work == Required;
        }
        public int SaleOrders(int day)
        {
            int age = day - Published;
            if (Published <= 0 || age < 1 || age > 100) return 0;
            return (2 + Quality * Quality / 2000) * (101 - age) / (100 + 4 * age);
        }
    }

    private sealed class VoiceLibrary { public List<VoiceProduct> Releases { get; set; } = new(); }
    private VoiceLibrary _voice = new();
    private bool VoiceProjectOccupied => _voice.Releases.Any(v => v.Published == 0);
    private static VoiceLibrary ReadVoice(string json)
    {
        if (string.IsNullOrEmpty(json)) return new();
        var library = JsonSerializer.Deserialize<VoiceLibrary>(json);
        if (library?.Releases == null || library.Releases.Any(v => v == null || string.IsNullOrWhiteSpace(v.Name) ||
            v.Artist < 0 || v.Artist >= VoiceArtists.Length || v.Tier < 0 || v.Tier >= VoiceTiers.Length ||
            v.PhaseDays?.Length != 3 || v.PhaseDays.Any(d => d < 1 || d > 100) || v.BaseQuality is < 1 or > 110 ||
            v.Mode is < 0 or > 2 || v.Work < 0 || v.Work > v.Required || v.PolishWork < 0 || v.PolishWork > v.Work * 4 ||
            v.Published < 0 || v.Published > 0 && v.Work != v.Required || v.Licenses < 0 || v.Revenue < 0) ||
            library.Releases.Count(v => v.Published == 0) > 1) throw new JsonException("Invalid voice library");
        return library;
    }
    private string VoiceSave() => JsonSerializer.Serialize(_voice);
    private void VoiceLoad(string json) => _voice = ReadVoice(json);
    private void VoiceAdvanceDay()
    {
        foreach (var v in _voice.Releases)
        {
            if (v.AdvanceWork()) ShowToast(BusinessText("声库制作完成", "Voice bank completed"), v.Name, DeskTeal);
            int orders = v.SaleOrders(BusinessDay);
            if (orders == 0) continue;
            int income = v.Price * orders;
            _res.EarnMoney(income, "voice_license", v.Name);
            v.Revenue += income;
            v.Licenses += orders;
            if (orders >= 4) _fanMgr.ChangeFans(orders / 4);
        }
    }

    private void PublishVoice(VoiceProduct v)
    {
        if (v.Stage != 3 || !_voice.Releases.Contains(v)) return;
        v.Published = BusinessDay;
        _fanMgr.ChangeFans(8 + v.Quality / 2);
        ShowVoiceDesk();
    }

    private static OptionButton VoiceOption(VBoxContainer box, IEnumerable<string> names, int selected = 0)
    {
        var choice = new OptionButton();
        Theme.StyleOptionButton(choice);
        foreach (string name in names) choice.AddItem(name);
        if (choice.ItemCount > 0) choice.Select(Math.Clamp(selected, 0, choice.ItemCount - 1));
        box.AddChild(choice);
        return choice;
    }

    private void ShowVoiceDesk()
    {
        if (!EnterStudioPack("voice")) return;
        var page = BusinessPage("歌声合成声库", "Singing voice banks");
        RegisterLesson(page, "voice", "money.voice");
        var current = _voice.Releases.LastOrDefault(v => v.Published == 0);
        if (current == null) ShowVoicePlanning(page);
        else
        {
            var status = BusinessLabel(page, "", "");
            var mode = VoiceOption(page, VoiceModes.Select(m => BusinessText(m.Zh, m.En)), current.Mode);
            mode.ItemSelected += _ => current.Mode = mode.Selected;
            var publish = BusinessButton(page, "发行声库", "Publish voice bank", () => PublishVoice(current));
            void Update()
            {
                var stage = VoiceStages[current.Stage];
                status.Text = $"{current.Name}   ·   {BusinessText(stage.Zh, stage.En)}   ·   {current.Work * 100 / current.Required}%   ·   " + BusinessText($"品质 {current.Quality}", Loc.InlineFormat($"Quality {current.Quality}"));
                if (current.Stage == 3) status.Text += BusinessText("\n发行次日起，有授权订单的当天到账。", "\nStarting the day after release, license orders pay on the day of sale.");
                mode.Disabled = current.Stage == 3;
                publish.Disabled = current.Stage != 3;
            }
            Update();
            BusinessDaily(Update);
        }
        foreach (var release in _voice.Releases.Where(r => r.Published > 0).Reverse())
        {
            var card = WorkspaceUi.Card(page);
            var entry = BusinessLabel(card, "", "");
            AddTitleCashbookButton(card, "voice", release.Name);
            void UpdateRelease()
            {
                int reviews = (release.Licenses + 4) / 5;
                string ratings = reviews == 0 ? "" : $"   ·   ★{(10 + (release.Quality * 40 + 50) / 100) / 10f:F1} ({reviews})";
                entry.Text = $"{release.Name}   ·   " + BusinessText($"授权 {release.Licenses} 份，每份 ¥{release.Price:N0}，累计到账 ¥{release.Revenue:N0}",
                    Loc.InlineFormat($"{release.Licenses} licenses at ¥{release.Price:N0}, received to date ¥{release.Revenue:N0}")) + ratings;
                if (reviews > 0)
                    entry.Text += "\n“" + (release.Quality >= 80 ? BusinessText("咬字清楚，长音和换气都很自然。", "Clear diction and natural sustained notes.") : release.Quality >= 60 ? BusinessText("适合做歌曲小样，调校起来不费劲。", "Easy to tune for a song demo.") : BusinessText("音色有辨识度，但部分字音需要手动修正。", "A distinctive voice, though some syllables need adjusting.")) + "”";
            }
            UpdateRelease();
            BusinessDaily(UpdateRelease);
        }
    }

    private void ShowVoicePlanning(VBoxContainer page)
    {
        var title = new LineEdit { MaxLength = VoiceMaxTitleLength, PlaceholderText = BusinessText("新声库名称", "New voice bank name") };
        page.AddChild(title);
        BusinessLabel(page, "签约声源与制作规格", "Voice artist and production tier");
        var artist = VoiceOption(page, VoiceArtists.Select(a => $"{BusinessText(a.Zh, a.En)}   ·   ¥{a.Fee:N0}"));
        var tier = VoiceOption(page, VoiceTiers.Select(t => $"{BusinessText(t.Zh, t.En)}   ·   ¥{t.Cost:N0}"));
        VoicePlanningStages(page, title, artist, tier);
    }

    private void VoicePlanningStages(VBoxContainer page, LineEdit title, OptionButton artist, OptionButton tier)
    {
        var skillTypes = new[] { SkillType.Audio, SkillType.Art, SkillType.AI };
        var selectedLeads = new Employee[3];
        (Employee Person, string Name, bool Available)[] leadOptions = Array.Empty<(Employee, string, bool)>();
        string[] effortNames = { BusinessText("精简", "Lean"), BusinessText("标准", "Standard"), BusinessText("深入", "Thorough") };
        var effort = new OptionButton[3];
        var lead = new OptionButton[3];
        var weight = new SpinBox[3];
        bool Available(Employee e) => ProjectLeads.Present(e) && _empMgr.Employees.Contains(e);
        BusinessLabel(page, "为三个阶段分配负责人、工期和品质投入（合计 100%）。", "Choose a lead, effort and quality allocation for each phase (100% total).");
        var grid = new HBoxContainer();
        page.AddChild(grid);
        for (int i = 0; i < 3; i++)
        {
            var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            grid.AddChild(column);
            BusinessLabel(column, VoiceStages[i].Zh, VoiceStages[i].En);
            effort[i] = VoiceOption(column, effortNames, 1);
            var leadPicker = VoiceOption(column, Array.Empty<string>());
            leadPicker.FitToLongestItem = false;
            leadPicker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            int stage = i;
            leadPicker.ItemSelected += index =>
            {
                selectedLeads[stage] = leadOptions[(int)index].Person;
                leadPicker.TooltipText = leadPicker.Text;
            };
            lead[i] = leadPicker;
            weight[i] = new SpinBox { MinValue = 0, MaxValue = 100, Step = 1, Value = new[] { 60, 25, 15 }[i], Suffix = "%" };
            column.AddChild(weight[i]);
        }
        void RefreshLeads()
        {
            var choices = _empMgr.Employees.OrderByDescending(e => e.IsFounder)
                .Concat(selectedLeads.Where(e => e != null)).Distinct().Select(e =>
                {
                    string name = e.IsFounder ? BusinessText("创始人", "Founder") : e.DisplayName;
                    bool available = Available(e);
                    return (Person: e, Name: available ? name : Loc.TrF("career.unavailable", name), Available: available);
                }).Prepend((Person: (Employee)null, Name: BusinessText("自动选人", "Best available"), Available: true)).ToArray();
            if (leadOptions.SequenceEqual(choices)) return;
            leadOptions = choices;
            for (int stage = 0; stage < lead.Length; stage++)
            {
                var picker = lead[stage];
                picker.Clear();
                foreach (var option in leadOptions)
                {
                    picker.AddItem(option.Name);
                    picker.SetItemDisabled(picker.ItemCount - 1, !option.Available);
                }
                int selected = Array.FindIndex(leadOptions, option => option.Person == selectedLeads[stage]);
                picker.Select(selected);
                picker.TooltipText = leadOptions[selected].Name;
            }
        }
        var preview = BusinessLabel(page, "", "");
        VoiceProduct Plan()
        {
            int a = artist.Selected, t = tier.Selected;
            var product = new VoiceProduct { Name = title.Text.Trim(), Artist = a, Tier = t, PhaseDays = new int[3], BaseQuality = VoiceArtists[a].Quality + VoiceTiers[t].Quality };
            for (int i = 0; i < 3; i++)
            {
                int baseline = VoiceTiers[t].Days / (i == 0 ? 2 : 4);
                int adjustment = effort[i].Selected - 1;
                product.PhaseDays[i] = baseline + adjustment * Math.Max(1, (baseline + 2) / 4);
                Employee selected = selectedLeads[i];
                int skill = 0;
                if (selected == null)
                    skill = _empMgr.Employees.Where(ProjectLeads.Present).Select(e => 10 * e.GetSkillLevel(skillTypes[i])).DefaultIfEmpty(0).Max();
                else if (Available(selected))
                    skill = 10 * selected.GetSkillLevel(skillTypes[i]);
                product.BaseQuality += adjustment + (Math.Clamp(skill, 0, 100) * (int)weight[i].Value * 20 + 5000) / 10000;
            }
            return product;
        }
        var start = BusinessButton(page, "支付并开始录制", "Pay and start recording", () =>
        {
            var plan = Plan();
            if (Block(plan) != "" || !_res.SpendMoney(VoiceArtists[plan.Artist].Fee + VoiceTiers[plan.Tier].Cost, "voice_production", plan.Name)) return;
            _voice.Releases.Add(plan);
            ShowVoiceDesk();
        });
        string Block(VoiceProduct p)
        {
            if (VoiceProjectOccupied || SoftwareProjectOccupied) return BusinessText("请先处理当前的制作项目。", "Finish the current production first.");
            if (string.IsNullOrWhiteSpace(p.Name) || p.Name.Any(char.IsControl) || p.Name.EnumerateRunes().Take(VoiceMaxTitleLength + 1).Count() > VoiceMaxTitleLength) return BusinessText("请输入 1–24 字的名称。", "Enter a name of 1–24 characters.");
            if (_voice.Releases.Any(v => string.Equals(v.Name, p.Name, StringComparison.OrdinalIgnoreCase))) return BusinessText("已有同名声库。", "This voice bank name is in use.");
            if (weight.Sum(w => w.Value) != 100) return BusinessText("品质投入须合计 100%。", "Quality allocations must total 100%.");
            if (selectedLeads.Any(e => e != null && !Available(e))) return BusinessText("所选负责人已无法参与。", "A selected lead is unavailable.");
            return _res.Money < VoiceArtists[p.Artist].Fee + VoiceTiers[p.Tier].Cost ? BusinessText("公司现金不足。", "Insufficient company cash.") : "";
        }
        void Refresh()
        {
            RefreshLeads();
            var p = Plan();
            int cost = VoiceArtists[p.Artist].Fee + VoiceTiers[p.Tier].Cost;
            string error = Block(p);
            preview.Text = BusinessText($"制作费与签约费共 ¥{cost:N0}   ·   {p.PhaseDays.Sum()} 天   ·   预计品质 {p.Quality}",
                Loc.InlineFormat($"Total cost ¥{cost:N0}   ·   {p.PhaseDays.Sum()} days   ·   Estimated quality {p.Quality}")) + (error.Length == 0 ? "" : "\n" + error);
            start.Disabled = error.Length != 0;
        }
        foreach (var selector in effort.Concat(lead).Append(artist).Append(tier)) selector.ItemSelected += _ => Refresh();
        foreach (var spin in weight) spin.ValueChanged += _ => Refresh();
        title.TextChanged += _ => Refresh();
        BusinessDaily(Refresh);
        Refresh();
    }
}
