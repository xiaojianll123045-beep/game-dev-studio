using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string MarketText(string key, params object[] values) => Loc.TrF("recruitment." + key, values);
    private static string MarketDomainLabel(TalentMarketDomain domain) => TalentProfile.DomainLabel((TalentDomain)domain);
    private static string MarketRankLabel(int rank) => TalentProfile.RankName(rank);

    private void OpenTalentMarket()
    {
        UpdateTalentSupply();
        var panel = MakePanel(MarketText("title"));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(body);

        void Label(Control host, string text, int size = 14)
        {
            var label = MkPLabel(text, size, DeskInk);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            host.AddChild(label);
        }
        Button Action(Control host, string text, Action command)
        {
            var button = MkPButton(text, 150, 34);
            host.AddChild(button);
            button.Pressed += command;
            return button;
        }
        Control Field(Control host, string label)
        {
            var field = new VBoxContainer();
            host.AddChild(field);
            Label(field, label == "sort_by" ? StoreStaffText.Tr("recruitment.sort_by") : MarketText(label));
            return field;
        }
        SpinBox Number(Control host, string label, int min, int max, int value)
        {
            var input = new SpinBox { MinValue = min, MaxValue = max, Step = 1, Value = value };
            Field(host, label).AddChild(input);
            return input;
        }
        OptionButton Picker(Control host, string label, IEnumerable<string> options, int selected)
        {
            var picker = new OptionButton();
            foreach (string option in options) picker.AddItem(option);
            picker.Select(selected);
            Field(host, label).AddChild(picker);
            return picker;
        }

        var domains = Enum.GetValues<TalentMarketDomain>().Select(MarketDomainLabel).ToArray();
        Label(body, MarketText("info", TalentMarket.PostingFee, TalentMarket.OfferFee));
        var jobs = new HFlowContainer();
        body.AddChild(jobs);
        var jobDomain = Picker(jobs, "domain", domains, 0);
        var ranks = Enumerable.Range(0, 21).Select(MarketRankLabel).ToArray();
        var low = Picker(jobs, "low", ranks, 0);
        var high = Picker(jobs, "high", ranks, 8);
        var openings = Number(jobs, "count", 1, int.MaxValue, 1);
        var cap = Number(jobs, "cap", 1, int.MaxValue, 10000);
        var head = new HFlowContainer();
        body.AddChild(head);
        var headDomain = Picker(head, "domain", domains, 0);
        var headRank = Picker(head, "searchrank", ranks.Skip(TalentMarket.SearchMinRank), 0);
        headRank.TooltipText = MarketText("headhint");
        var headPrice = MkPLabel("", 14, DeskMuted);
        head.AddChild(headPrice);
        void UpdateHeadPrice()
        {
            int rate = (int)(TalentMarket.BaseWage(headRank.Selected + TalentMarket.SearchMinRank) * CurrentRegionalWageIndex(HomeRegion));
            headPrice.Text = MarketText("searchprice", TalentMarket.SearchFee(rate), TalentMarket.SuccessFee(rate));
        }
        headRank.ItemSelected += _ => UpdateHeadPrice();
        UpdateHeadPrice();
        var campus = new HFlowContainer();
        body.AddChild(campus);
        var campusDomain = Picker(campus, "domain", domains, (int)Recruitment.CampusDomain);
        var campusQuota = Number(campus, "count", 0, int.MaxValue, Recruitment.CampusQuota);
        campusQuota.TooltipText = MarketText("campushelp");
        var campusPercent = Number(campus, "percent", 1, 200, Recruitment.CampusWagePercent);

        var filter = Recruitment.Filter;
        var filterRow = new HFlowContainer();
        body.AddChild(filterRow);
        var filterAbility = Number(filterRow, "ability", 0, 100, filter.MinAbility);
        var filterWage = Number(filterRow, "wage", 1, int.MaxValue, filter.MaxWage);
        var filterOrigin = new LineEdit { Text = filter.Experience, CustomMinimumSize = new(170, 0) };
        Field(filterRow, "origin").AddChild(filterOrigin);
        var filterSkill = Picker(filterRow, "all", new[] { MarketText("all") }.Concat(Enum.GetValues<TalentAbility>()
            .Select(TalentProfile.AbilityLabel)), filter.Specialty + 1);
        var sort = Picker(filterRow, "sort_by", new[] { MarketText("sort_rank"), MarketText("sort_ability"), MarketText("sort_wage") }, filter.Sort);
        var status = MkPLabel("", 14, DeskMuted);
        body.AddChild(status);
        var results = new VBoxContainer();
        body.AddChild(results);
        var selected = new HashSet<long>();
        var page = 0;
        int selectedJob = 0;
        void Error() => status.Text = MarketText("insufficient");
        void Saved() => status.Text = MarketText("saved");
        TalentFilter CurrentFilter() => new((int)filterAbility.Value, filterOrigin.Text.Trim(), (int)filterWage.Value,
            sort.Selected, filterSkill.Selected - 1);
        TalentAbility Specialty(TalentApplicant p) => TalentProgression.Abilities((TalentDomain)p.Domain)[p.Specialty];
        void Refresh()
        {
            foreach (Node child in results.GetChildren()) { results.RemoveChild(child); child.QueueFree(); }
            Label(results, MarketText("signed", Recruitment.Pending.Count(h => h.Company == TalentMarket.Player)));
            var positions = Recruitment.Jobs.Where(j => j.Company == TalentMarket.Player && !j.Temporary).ToArray();
            if (!positions.Any(j => j.Id == selectedJob)) selectedJob = positions.FirstOrDefault()?.Id ?? 0;
            foreach (var position in positions) {
                var row = new HFlowContainer();
                results.AddChild(row);
                var choose = Action(row, MarketText("vacancy", MarketDomainLabel(position.Domain), MarketRankLabel(position.MinRank),
                    MarketRankLabel(position.MaxRank), position.Remaining, position.WageCap), () => {
                        selectedJob = position.Id; page = 0; selected.Clear(); Refresh();
                    });
                choose.Disabled = position.Id == selectedJob;
                Action(row, MarketText("close"), () => { Recruitment.CancelJob(position.Id, TalentMarket.Player); Refresh(); });
            }
            if (positions.FirstOrDefault(j => j.Id == selectedJob) is {} job) ShowApplications(job);
            foreach (var search in Recruitment.Searches.Where(s => s.Company == TalentMarket.Player)) {
                if (search.Results == null) {
                    Label(results, MarketText("searchwaiting", Math.Max(0, search.Due - GameMonth)));
                    continue;
                }
                var hits = Recruitment.SearchResults(search).ToArray();
                if (hits.Length == 0) Label(results, MarketText("searchnone"));
                foreach (var (company, person) in hits) {
                    int reference = MarketWage(person);
                    var row = new HFlowContainer();
                    results.AddChild(row);
                    Label(row, MarketText("candidate", MarketPersonName(person), MarketRankLabel(person.Rank), company, reference));
                    Label(row, RecruitmentLanguageLine(ServiceLanguages(person)));
                    int minimum = Math.Min(int.MaxValue - 1, person.Salary) + 1;
                    var preview = PreviewTalentPoaching(company, person.Id, Math.Max(reference, minimum));
                    var pay = Number(row, "quote", minimum, Math.Max(minimum, preview.MaximumWage), Math.Max(reference, minimum));
                    var poach = Action(row, MarketText("poach"), () => {
                        var quote = PreviewTalentPoaching(company, person.Id, (float)pay.Value);
                        if (quote.Available && TrySubmitTalentPoaching(company, person.Id, (float)pay.Value)) { Saved(); Refresh(); }
                        else status.Text = quote.Reason ?? MarketText("insufficient");
                    });
                    var terms = WorkspaceUi.Text("");
                    results.AddChild(terms);
                    void UpdateQuote() {
                        var quote = PreviewTalentPoaching(company, person.Id, (float)pay.Value);
                        poach.Disabled = !quote.Available;
                        terms.Text = $"{MarketText("quote")} ¥{quote.MarketWage:N0} / ¥{quote.MaximumWage:N0} · {MarketText("searchprice", quote.Deposit, quote.SuccessFee)}\n" +
                            $"{U07Text("release")} ¥{quote.ReleaseFee:N0} · {MarketText("poach")} ¥{quote.OutreachFee:N0} · {U07Text("committed")} ¥{quote.Commitment:N0} {quote.Reason}";
                    }
                    UpdateQuote();
                    pay.ValueChanged += _ => UpdateQuote();
                }
                Action(results, MarketText("dismiss"), () => { Recruitment.DismissSearch(search.Id, TalentMarket.Player); Refresh(); });
            }
        }
        void ShowApplications(TalentVacancy job)
        {
            var criteria = CurrentFilter();
            foreach (var candidate in Recruitment.Applicants.Where(p => p.Arrival <= GameMonth && p.Domain == job.Domain &&
                p.Rank >= job.MinRank && p.Rank <= job.MaxRank && (!job.GraduatesOnly || p.Source == TalentSource.Graduate)))
            {
                var release = PreviewTalentCovenantRelease(candidate.Id);
                if (release.Fee <= 0) continue;
                string caption = $"{MarketPersonName(candidate)} · {U07Text("release")} ¥{release.Fee:N0}";
                var button = Action(results, caption, () => { if (TryReleaseTalentCovenant(candidate.Id)) Saved(); Refresh(); });
                button.Disabled = !release.Available;
                if (release.Reason != null) Label(results, release.Reason);
            }
            var pool = Recruitment.Matches(job, GameMonth).Where(p => p.Ability >= criteria.MinAbility &&
                (criteria.Specialty < 0 || (int)Specialty(p) == criteria.Specialty) &&
                (criteria.Experience.Length == 0 || (p.Origin ?? "").Contains(criteria.Experience, StringComparison.CurrentCultureIgnoreCase)))
                .Select(p => (Person: p, Wage: MarketWage(p))).Where(p => p.Wage <= criteria.MaxWage && p.Wage <= job.WageCap);
            var ordered = (criteria.Sort switch {
                1 => pool.OrderByDescending(p => p.Person.Ability),
                2 => pool.OrderBy(p => p.Wage),
                _ => pool.OrderByDescending(p => p.Person.Rank)
            }).ThenBy(p => p.Person.Id).ToArray();
            if (ordered.Length == 0) { Label(results, MarketText("no_applicants")); return; }
            var actions = new HFlowContainer();
            results.AddChild(actions);
            var monthly = Number(actions, "quote", 1, job.WageCap, Math.Min(job.WageCap, ordered[0].Wage));
            void Send(long id)
            {
                var person = Recruitment.Reveal(id);
                if (person == null || Recruitment.Offer(job.Id, id, (int)monthly.Value, MarketWage(person), GameMonth, PayMarketFee,
                        CurrentRegionalWageIndex(HomeRegion)) == null) Error();
            }
            Action(actions, MarketText("offer_batch"), () => { foreach (long id in selected.Order()) Send(id); selected.Clear(); Refresh(); });
            page = Math.Clamp(page, 0, (ordered.Length - 1) / TalentPageSize);
            Action(actions, MarketText("prev"), () => { page--; Refresh(); }).Disabled = page == 0;
            Action(actions, MarketText("next"), () => { page++; Refresh(); }).Disabled = (page + 1) * TalentPageSize >= ordered.Length;
            foreach (var item in ordered.Skip(page * TalentPageSize).Take(TalentPageSize)) {
                var person = item.Person;
                string name = MarketPersonName(person);
                if (person.Name == null) Recruitment.NamePerson(person.Id, name);
                else Recruitment.Reveal(person.Id);
                var row = new HFlowContainer();
                results.AddChild(row);
                var mark = new CheckBox { ButtonPressed = selected.Contains(person.Id), Text = MarketText("candidate", name,
                    MarketRankLabel(person.Rank), TalentProfile.AbilityLabel(Specialty(person)), item.Wage) };
                mark.TooltipText = MarketText("detail", TalentProfile.AbilityLabel(Specialty(person)), person.Ability,
                    person.Origin is null ? MarketText("no_origin") : person.Origin == TalentMarket.Player ? Founder.CompanyName : person.Origin);
                mark.Toggled += on => { if (on) selected.Add(person.Id); else selected.Remove(person.Id); };
                row.AddChild(mark);
                Label(row, RecruitmentLanguageLine(ServiceLanguages(person)));
                int competition = Recruitment.Offers.Where(o => o.ApplicantId == person.Id && o.VacancyId != job.Id)
                    .Join(Recruitment.Jobs, offer => offer.VacancyId, j => j.Id, (_, j) => j.Company)
                    .Where(company => company != TalentMarket.Player).Distinct().Count();
                if (competition > 0) Label(row, MarketText("competition", competition));
                var active = Recruitment.Offers.FirstOrDefault(o => o.VacancyId == job.Id && o.ApplicantId == person.Id);
                if (active?.State == TalentOfferState.Counter)
                    Action(row, MarketText("counter", active.Counter) + " · " + MarketText("accept"), () => {
                        if (!Recruitment.AcceptCounter(job.Id, person.Id, GameMonth)) Error(); Refresh();
                    });
                else if (active?.State == TalentOfferState.Ready) Label(row, MarketText("ready", active.Salary));
                else if (active?.State == TalentOfferState.Rejected) Label(row, MarketText("rejected"));
                Action(row, MarketText("offer"), () => { Send(person.Id); Refresh(); });
            }
        }
        Action(jobs, MarketText("post"), () => {
            var domain = (TalentMarketDomain)jobDomain.Selected;
            int maximum = (int)cap.Value;
            var created = Recruitment.Post(TalentMarket.Player, domain, low.Selected, high.Selected, (int)openings.Value,
                maximum, MarketAttraction(domain, maximum), GameMonth, PayMarketFee);
            if (created == null) Error();
            else { selectedJob = created.Id; selected.Clear(); page = 0; Saved(); Refresh(); }
        });
        Action(head, MarketText("headhunt"), () => {
            if (TryCommissionTalentSearch((TalentMarketDomain)headDomain.Selected, headRank.Selected + TalentMarket.SearchMinRank)) {
                Saved(); Refresh();
            } else Error();
        });
        Action(campus, MarketText("campus"), () => {
            Recruitment.CampusDomain = (TalentMarketDomain)campusDomain.Selected;
            Recruitment.CampusQuota = (int)campusQuota.Value;
            Recruitment.CampusWagePercent = (int)campusPercent.Value;
            Saved();
        });
        Action(filterRow, MarketText("save_filter"), () => { Recruitment.Filter = CurrentFilter(); page = 0; selected.Clear(); Saved(); Refresh(); });
        Action(filterRow, MarketText("refresh"), () => { page = 0; selected.Clear(); Refresh(); });
        Action(filterRow, MarketText("withdraw"), () => { Recruitment.Withdraw(TalentMarket.Player); Refresh(); });
        Refresh();
    }
}
