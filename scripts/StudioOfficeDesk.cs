using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal static class StudioOfficeDesk
{
    internal static string DuplicateCompanyName => Loc.HasKey("multiplayer.status.duplicate_name")
        ? Loc.Tr("multiplayer.status.duplicate_name")
        : Loc.IsChineseVariant ? "该公司名称已被使用，请换一个名称。"
        : Loc.Inline("This company name is taken. Choose another name.");
    private static string Status(string id) => id switch {
        "duplicate_name" => DuplicateCompanyName,
        "open" => Loc.Tr("multiplayer.shared.status.open"),
        "queued" => Loc.Tr("multiplayer.shared.status.queued"),
        "working" => Loc.Tr("campus.window.developing"),
        "delivered" => Loc.Tr("development.project.delivered"),
        "applied" => Loc.Tr("multiplayer.shared.status.applied"),
        "withdrawn" => Loc.Tr("multiplayer.shared.status.withdrawn"),
        "declined" => Loc.Tr("development.publisher.refused"),
        "expired" => Loc.Tr("multiplayer.shared.status.closed"),
        "stale" => Loc.Tr("multiplayer.shared.status.stale"),
        "save_failed" => Loc.Tr("save.write_failed"),
        "snapshot_failed" => Loc.Tr("multiplayer.shared.status.snapshot_failed"),
        "busy" => Loc.Tr("multiplayer.shared.status.busy"),
        "unassigned" => Loc.Tr("multiplayer.shared.status.unassigned"),
        "unavailable" => Loc.Tr("multiplayer.shared.status.unavailable"),
        "conflict" => Loc.Tr("multiplayer.shared.status.conflict"),
        _ => Loc.Tr("multiplayer.shared.unknown")
    };

    private static string Kind(OfficeVerb verb) => verb switch {
        OfficeVerb.Acquire => Loc.Tr("industry_model.history.kind.Acquisition"),
        OfficeVerb.License => Loc.Tr("multiplayer.shared.license"),
        OfficeVerb.Joint => Loc.Tr("multiplayer.shared.joint"),
        OfficeVerb.ListWork => Loc.Tr("multiplayer.shared.tender"),
        OfficeVerb.Bid => Loc.Tr("multiplayer.shared.bid"),
        OfficeVerb.Withdraw => Loc.Tr("multiplayer.shared.withdraw"),
        OfficeVerb.Accept => Loc.Tr("multiplayer.shared.accept_pay"),
        OfficeVerb.Decline => Loc.Tr("popup.reject"),
        OfficeVerb.StartProject => Loc.Tr("dev.new_project"),
        OfficeVerb.PublishProject => Loc.Tr("dev.release"),
        _ => Loc.Tr("multiplayer.shared.unknown")
    };

    private static OptionButton Pick(VBoxContainer parent,string label,string[] choices)
    {
        parent.AddChild(WorkspaceUi.Text(label));
        var select = new OptionButton();
        foreach (var item in choices) select.AddItem(item);
        parent.AddChild(select); return select;
    }
    private static string ResearchStatus(string status) => status switch {
        "active" => Loc.Tr("multiplayer.shared.research.active"),
        "completed" => Loc.Tr("multiplayer.shared.research.completed"),
        "stopped" => Loc.Tr("multiplayer.shared.research.stopped"),
        "reused" => Loc.Tr("multiplayer.shared.research.reused"),
        "failed" => Loc.Tr("corp.failed"),
        "unfunded" => Loc.Tr("ui.insufficient_funds"),
        _ => Loc.Tr("multiplayer.shared.unknown")
    };

    private static string DescribeRecord(string section, JsonElement row, OfficeView view, Func<string,string> company)
    {
        string Value(string field) => row.GetProperty(field).ToString();
        string Date(int month) => Loc.TrF("industry.date", view.Clock.OriginYear + month / 12, month % 12 + 1);
        switch (section) {
            case "technology": {
                var evidence = row.Deserialize<WorldTechEvidence>();
                string kind = evidence.Kind switch {
                    WorldTechEvidenceKind.Actual => Loc.Tr("multiplayer.shared.evidence.actual"),
                    WorldTechEvidenceKind.Legacy => Loc.Tr("multiplayer.shared.evidence.legacy"),
                    WorldTechEvidenceKind.Snapshot => Loc.Tr("multiplayer.shared.evidence.snapshot"),
                    WorldTechEvidenceKind.Acquisition when WorldTechOpenSource.IsPublication(evidence) => Loc.Tr("eng.OpenSource"),
                    WorldTechEvidenceKind.Acquisition when evidence.Source == "technology_license" => Kind(OfficeVerb.License),
                    WorldTechEvidenceKind.Acquisition => Loc.Tr("multiplayer.shared.evidence.acquisition"),
                    WorldTechEvidenceKind.PartialProgress => Loc.Tr("multiplayer.shared.evidence.partial"),
                    _ => Loc.Tr("multiplayer.shared.unknown")
                };
                var lines = new List<string> { GameManager.OfficeTechnologyName(evidence.TechId), kind };
                if (evidence.SourceCompanyId is string from && evidence.CompanyId is string to) lines.Add(company(from) + " → " + company(to));
                else if ((evidence.CompanyId ?? evidence.SourceCompanyId) is string party) lines.Add(company(party));
                if (evidence.Month is int month) lines.Add(Date(month));
                return string.Join(" · ", lines);
            }
            case "studios": {
                var releases = row.GetProperty("Releases");
                var lines = new List<string> { company(Value("Id")), Loc.TrF("multiplayer.office_stats", "—", row.GetProperty("Fans").GetInt32(), "—", releases.GetArrayLength()) };
                foreach (var release in releases.EnumerateArray())
                    lines.Add(release.GetProperty("Name").GetString() + " · " + Date(release.GetProperty("ReleaseMonth").GetInt32()));
                return string.Join("\n", lines);
            }
            default: return Loc.Tr("multiplayer.shared.unknown");
        }
    }

    private static string StudioDisplayName(JsonElement studio)
    {
        string fallback = studio.GetProperty("Name").GetString();
        if (!studio.TryGetProperty("BinaryNameId", out var id) || id.ValueKind != JsonValueKind.Number ||
            !id.TryGetUInt32(out uint code) || code == 0) return fallback;
        return BrandNameCodec.Display(unchecked((int)code), Loc.CurrentLangCode, GameManager.DirectoryMode, fallback);
    }

    private static void AddWorldDetails(VBoxContainer parent,OfficeView view,Func<string,string> company)
    {
        var areas = new[] { ("technology",Loc.Tr("multiplayer.shared.evidence")), ("studios",Loc.Tr("multiplayer.shared.studios")) };
        var group = Pick(parent,Loc.Tr("multiplayer.shared.records"),areas.Select(a => a.Item2).ToArray());
        var index = new SpinBox { MinValue = 1,Step = 1 }; parent.AddChild(index);
        var record = new TextEdit { Editable = false, CustomMinimumSize = new Vector2(0,100), WrapMode = TextEdit.LineWrappingMode.Boundary };
        parent.AddChild(record);
        const int copyRecord = (int)TextEdit.MenuItems.Max;
        var menu = record.GetMenu();
        menu.AddSeparator();
        menu.AddItem(Loc.Tr("multiplayer.shared.copy_record"), copyRecord);
        JsonElement selected = default;
        menu.IdPressed += id => {
            if (id == copyRecord && selected.ValueKind != JsonValueKind.Undefined) DisplayServer.ClipboardSet(selected.GetRawText());
        };
        JsonElement Rows() {
            var value = view.Sections[areas[group.Selected].Item1];
            return group.Selected == 0 ? value.GetProperty("evidence") : value;
        }
        void Refresh() {
            var rows = Rows();
            int size = rows.ValueKind == JsonValueKind.Array ? rows.GetArrayLength() : 0;
            index.MaxValue = Math.Max(1,size);
            selected = size == 0 ? default : rows[Math.Clamp((int)index.Value,1,size)-1];
            menu.SetItemDisabled(menu.GetItemIndex(copyRecord), size == 0);
            record.Text = size == 0 ? Loc.Tr("multiplayer.shared.empty") : DescribeRecord(areas[group.Selected].Item1, selected, view, company);
        }
        group.ItemSelected += _ => { index.Value = 1; Refresh(); };
        index.ValueChanged += _ => Refresh();
        Refresh();
    }
    internal static void DrawOwnOffice(VBoxContainer parent, StudioMultiplayer room, OfficeView view, OfficeCompanyView firm)
    {
        var box = WorkspaceUi.Card(parent);
        var snapshot = view.Sections["studios"].EnumerateArray().FirstOrDefault(s => s.GetProperty("Id").GetString() == firm.Id);
        string displayName = snapshot.ValueKind == JsonValueKind.Object ? StudioDisplayName(snapshot) : firm.Name;
        WorkspaceUi.Heading(box, displayName, Loc.TrF("interface.card.cash_stats", firm.Cash,
            view.Desk.Projects.Where(project => project.Owner == firm.Id).Sum(project => project.Revenue)));
        var projects = view.Desk.Projects.Where(project => project.Owner == firm.Id).ToArray();
        foreach (var project in projects.OrderByDescending(project => project.Started))
        {
            var entry = WorkspaceUi.Card(box);
            WorkspaceUi.Heading(entry, project.Plan.Name, project.Plan.Genre.Name() + " · " + project.Plan.Theme.Name());
            if (project.Released.HasValue)
            {
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("multiplayer.office_release", project.Plan.Name, project.Score) +
                    " · " + Loc.Tr("ui.sales") + " " + project.Units.ToString("N0")));
                continue;
            }
            if (view.Clock.Month < project.Ready)
            {
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("development.publisher.in_development", project.Ready - view.Clock.Month)));
                continue;
            }
            var release = WorkspaceUi.ActionButton(Loc.Tr("dev.release"), () => room.SubmitOfficePublication(project.Id), primary: true);
            release.Name = "OfficePublishProject";
            release.Disabled = !room.CanSubmitOfficeProject;
            entry.AddChild(release);
        }
        if (projects.Any(project => project.Released == null)) return;
        if (view.Desk.Planning is not { Genres.Length: > 0, Themes.Length: > 0 } plan)
        {
            box.AddChild(WorkspaceUi.Text(Status("unavailable")));
            return;
        }

        var name = new LineEdit { Name = "OfficeProjectName", PlaceholderText = Loc.Tr("devmenu.project_name"), MaxLength = 80 };
        box.AddChild(name);
        var genre = Pick(box, Loc.Tr("dev.select_genre"), plan.Genres.Select(value => value.Name()).ToArray());
        var theme = Pick(box, Loc.Tr("dev.select_theme"), plan.Themes.Select(value => value.Name()).ToArray());
        var months = Pick(box, Loc.Tr("proj.phase_planning"), Enumerable.Range(plan.MinMonths, plan.MaxMonths - plan.MinMonths + 1)
            .Select(value => Loc.TrF("development.publisher.in_development", value)).ToArray());
        var cost = WorkspaceUi.Text("");
        box.AddChild(cost);
        int Duration() => plan.MinMonths + months.Selected;
        long Total() => plan.MonthlyCost * Duration();
        var start = WorkspaceUi.ActionButton(Loc.Tr("dev.new_project"), () => room.SubmitOfficeProject(name.Text,
            plan.Genres[genre.Selected], plan.Themes[theme.Selected], Duration()), primary: true);
        start.Name = "OfficeStartProject";
        box.AddChild(start);
        void Refresh()
        {
            cost.Text = Loc.TrF("misc.total_cost", Total());
            start.Disabled = !room.CanSubmitOfficeProject || string.IsNullOrWhiteSpace(name.Text) || firm.Cash.GetValueOrDefault() < Total() ||
                projects.Any(project => string.Equals(project.Plan.Name, name.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        name.TextChanged += _ => Refresh();
        months.ItemSelected += _ => Refresh();
        Refresh();
    }

    internal static void Draw(VBoxContainer parent,StudioMultiplayer room)
    {
        if (room.SharedOffice is not {} view) {
            parent.AddChild(WorkspaceUi.Text(room.OfficeNotice == null ? Loc.Tr("multiplayer.shared.waiting") : Status(room.OfficeNotice)));
            return;
        }
        var d = view.Desk; string me = room.OfficeSelf;
        var facts = view.Sections;
        var companies = d.Companies.ToDictionary(f => f.Id, f => f.Name);
        foreach (var studio in facts["studios"].EnumerateArray())
            companies[studio.GetProperty("Id").GetString()] = StudioDisplayName(studio);
        string Company(string id) => id == GameManager.MemoryInstitute ? Loc.Tr("industry.topology.computing_lab") :
            companies.TryGetValue(id, out var name) ? name : Loc.Tr("ui.company_name") + " · " + id;
        string Work(string id) => d.Works.FirstOrDefault(w => w.Id == id)?.Name ?? Loc.Tr("development.project.kind_game") + " · " + id;
        void Button(string label,Action action) => parent.AddChild(WorkspaceUi.ActionButton(label,action));
        void Send(OfficeVerb v,string target,string item,int fee = 0) => room.SubmitOffice(v,target,item,fee);
        WorkspaceUi.Heading(parent, Loc.Tr("multiplayer.shared.title"), Loc.TrF("multiplayer.shared.clock", view.Clock.Month, view.Clock.Revision));
        if (room.OfficeNotice == "duplicate_name" && me == null) {
            parent.AddChild(WorkspaceUi.Text(DuplicateCompanyName));
            var companyInput = new LineEdit { Name = "OfficeCompanyName", PlaceholderText = Loc.Tr("ui.company_name"), MaxLength = 28 };
            parent.AddChild(companyInput);
            companyInput.TextSubmitted += room.RetryOfficeName;
            Button(Loc.Tr("multiplayer.shared.register"), () => room.RetryOfficeName(companyInput.Text));
        }
        parent.AddChild(WorkspaceUi.Text(Loc.TrF("multiplayer.shared.counts", facts["technology"].GetProperty("evidence").GetArrayLength(),
            facts["studios"].GetArrayLength(), d.Projects.Length)));
        var economy = facts["economy"];
        parent.AddChild(WorkspaceUi.Text(Loc.TrF("multiplayer.shared.economy", economy.GetProperty("MarketHeatMultiplier"), economy.GetProperty("CostIndex"))));
        if (facts.TryGetValue("regionalEconomy",out var region) && region.GetProperty("World").ValueKind == JsonValueKind.Object) {
            foreach (var r in region.GetProperty("World").GetProperty("Regions").EnumerateArray())
                parent.AddChild(WorkspaceUi.Text(Loc.Tr("opening.area." + r.GetProperty("Area").GetString()) + " · " + Loc.Tr("macro.final_spending") + " " + r.GetProperty("RealOutput")));
        }
        AddWorldDetails(parent,view,Company);
        foreach (var f in d.Companies) parent.AddChild(WorkspaceUi.Text(Company(f.Id) +
            (f.ParentId == null ? "" : " · " + Company(f.ParentId) + " " + Kind(OfficeVerb.Acquire) + " 100%") +
            (f.Id != me ? "" : f.Cash is long cash ? " ✓ · ¥" + cash.ToString("N0") : " ✓ · —")));
        if (room.IsHost) foreach (var peer in room.State.Players.Where(p => p.Connected && p.Id != room.HostId && !room.HasOfficeSeat(p.Id))) {
            var free = d.Companies.Where(f => f.Id != GameManager.PlayerTechCompany && room.OfficeSeatFree(peer.Id,f.Id)).ToArray();
            var choices = new[] { Loc.Tr("multiplayer.shared.register") }.Concat(free.Select(f => Company(f.Id) + " · " + f.Id[^8..])).ToArray();
            var selection = Pick(parent,room.Kind == "lan" ? peer.Name + " · " + Loc.Tr("multiplayer.lan") + " #" + peer.Id : peer.Name,choices);
            Button(Loc.Tr("multiplayer.shared.assign"),() => room.BindOfficeSeat(peer.Id,selection.Selected == 0 ? null : free[selection.Selected-1].Id));
        }
        if (room.OfficeNotice != null && room.OfficeNotice != "duplicate_name") parent.AddChild(WorkspaceUi.Text(Status(room.OfficeNotice)));
        if (me == null) { parent.AddChild(WorkspaceUi.Text(Status("unassigned") + (room.Kind == "lan" ? " · " + Loc.Tr("multiplayer.lan") + " #" + room.LocalId : ""))); return; }
        if (!room.IsHost && d.Companies.FirstOrDefault(firm => firm.Id == me) is { Cash: not null } ownOffice)
            DrawOwnOffice(parent, room, view, ownOffice);
        foreach (var pending in d.Pending.Where(o => o.Actor == me)) parent.AddChild(WorkspaceUi.Text(Kind(pending.Request.Verb) + " · " + Status("queued")));
        foreach (var result in d.Results.Where(r => r.Order.Actor == me).TakeLast(3)) parent.AddChild(WorkspaceUi.Text(Kind(result.Order.Request.Verb) + " · " + Status(result.Status)));
        if (room.IsHost) {
            var free = d.Works.Where(w => !d.Deals.Any(c => c.Kind == OfficeVerb.ListWork && c.Item == w.Id && c.Status == "open")).ToArray();
            if (free.Length != 0) {
                var select = Pick(parent,Loc.Tr("multiplayer.shared.original"),free.Select(w => w.Name + " · ≤ ¥" + w.Cost.ToString("N0")).ToArray());
                Button(Loc.Tr("multiplayer.shared.open_tender"),() => Send(OfficeVerb.ListWork,"",free[select.Selected].Id));
            }
        }
        var others = d.Companies.Where(c => c.Id != me).ToArray();
        var parents = d.Companies.Where(f => f.ParentId != null).ToDictionary(f => f.Id,f => f.ParentId);
        var targets = others.Where(f => OfficeBook.CanAcquire(parents,me,f.Id) &&
            !d.Deals.Any(x => x.Kind == OfficeVerb.Acquire && x.Status == "open" && x.Developer == me && x.Sponsor == f.Id)).ToArray();
        if (targets.Length > 0 && d.Companies.FirstOrDefault(f => f.Id == me)?.Cash is long budget && budget > 0) {
            var target = Pick(parent,Kind(OfficeVerb.Acquire) + " 100%",targets.Select(f => Company(f.Id)).ToArray());
            var price = new SpinBox { MinValue=1, MaxValue=Math.Min(int.MaxValue,budget), Value=Math.Min(100000,budget), Step=1, Prefix="¥" };
            parent.AddChild(price);
            Button(Loc.Tr("multiplayer.shared.propose") + " · " + Kind(OfficeVerb.Acquire),() => {
                string id = targets[target.Selected].Id;
                Send(OfficeVerb.Acquire,id,id,(int)price.Value);
            });
        }
        if (others.Length != 0) {
            var partner = Pick(parent,Loc.Tr("multiplayer.shared.counterparty"),others.Select(c => Company(c.Id)).ToArray());
            var techs = view.Technology.ToSave().Evidence.Where(e => e.CompanyId == me && WorldTechOpenSource.HasTitle(e) && d.Prices.ContainsKey(e.TechId)).Select(e => e.TechId).Distinct().Order().ToArray();
            if (techs.Length > 0) {
                var tech = Pick(parent,Kind(OfficeVerb.License),techs.Select(id => GameManager.OfficeTechnologyName(id) + " · ¥" + d.Prices[id].ToString("N0")).ToArray());
                Button(Loc.Tr("multiplayer.shared.offer"),() => { var id = techs[tech.Selected]; Send(OfficeVerb.License,others[partner.Selected].Id,id,d.Prices[id]); });
            }
            var listed = d.Works.Where(w => d.Deals.Any(c => c.Kind == OfficeVerb.ListWork && c.Status == "open" && c.Item == w.Id)).ToArray();
            if (listed.Length > 0) {
                var work = Pick(parent,Loc.Tr("multiplayer.shared.available_ports"),listed.Select(w => w.Name).ToArray());
                parent.AddChild(WorkspaceUi.Text(Loc.Tr("multiplayer.shared.fee")));
                var amount = new SpinBox {MinValue=1,MaxValue=listed[0].MaxFee,Value=listed[0].MaxFee,Step=1}; parent.AddChild(amount);
                work.ItemSelected += n => amount.MaxValue = listed[(int)n].MaxFee;
                Button(Loc.Tr("multiplayer.shared.propose"),() => Send(OfficeVerb.Joint,others[partner.Selected].Id,listed[work.Selected].Id,(int)amount.Value));
                if (!room.IsHost) Button(Loc.Tr("multiplayer.shared.submit_bid"),() => Send(OfficeVerb.Bid,GameManager.PlayerTechCompany,listed[work.Selected].Id,(int)amount.Value));
            }
        }
        var current = d.Deals.Where(c => c.Status is "open" or "working");
        var closed = d.Deals.Where(c => c.Closed != null && (c.Developer == me || c.Sponsor == me)).OrderByDescending(c => c.Closed).Take(20);
        foreach (var deal in current.OrderByDescending(c => c.Month).Concat(closed)) {
            string item = deal.Kind == OfficeVerb.Acquire ? "100%" : deal.Kind == OfficeVerb.License ? GameManager.OfficeTechnologyName(deal.Item) : deal.OriginalTitle ?? Work(deal.Item);
            parent.AddChild(WorkspaceUi.Text(Kind(deal.Kind) + " · " + item + " · " + Company(deal.Developer) + " → " +
                Company(deal.Sponsor) + " · ¥" + deal.Fee.ToString("N0") + " · " + Status(deal.Status)));
            if (deal.Status != "open") continue;
            if (deal.Developer == me) Button(Kind(OfficeVerb.Withdraw),() => Send(OfficeVerb.Withdraw,"",deal.Id));
            if (deal.Sponsor == me && deal.Kind is OfficeVerb.License or OfficeVerb.Joint or OfficeVerb.Acquire) {
                long total = deal.Kind == OfficeVerb.Joint ? deal.PriceLimit : deal.Fee;
                if (deal.Tech != null) parent.AddChild(WorkspaceUi.Text(Loc.Tr("multiplayer.shared.joint_rights") + " · " + GameManager.OfficeTechnologyName(deal.Tech)));
                string accept = deal.Kind == OfficeVerb.Acquire ? Loc.Tr("comp.detail_sell") + " 100% · +" : Kind(OfficeVerb.Accept) + " · ";
                Button(accept + "¥" + total.ToString("N0"),() => Send(OfficeVerb.Accept,"",deal.Id));
                Button(Kind(OfficeVerb.Decline),() => Send(OfficeVerb.Decline,"",deal.Id));
            }
        }
    }
}

public partial class GameManager
{
    internal static string OfficeTechnologyName(string id) => TechnologyMarketTitle(id);
}
