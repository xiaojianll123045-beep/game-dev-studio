using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record BackgroundRow(long Id, string Region, string Sector);

    private static string BackgroundServiceLabel() => Loc.CurrentLangCode switch
    {
        "zh" => "技术服务商",
        "en" => "Technical Services",
        "ru" => "Технические услуги",
        "zh_TW" => "技術服務商",
        "es_ES" => "Servicios técnicos",
        "es_419" => "Servicios técnicos",
        "pt_PT" => "Serviços técnicos",
        "pt_BR" => "Serviços técnicos",
        "ko" => "기술 서비스 업체",
        "tr" => "Teknik hizmetler",
        "ja" => "技術サービス業者",
        "de" => "Technikdienstleister",
        "fr" => "Services techniques",
        "pl" => "Usługi techniczne",
        "it" => "Servizi tecnici",
        "uk" => "Технічні послуги",
        "nl" => "Technische diensten",
        "cs" => "Technické služby",
        "el" => "Τεχνικές υπηρεσίες",
        "hu" => "Műszaki szolgáltatások",
        "ro" => "Servicii tehnice",
        "ar" => "مزوّد خدمات تقنية",
        "lzh" => "技術服務商",
        "meow" => "Meow-tek",
        "da" => "Tekniske tjenester",
        "bg" => "Технически услуги",
        "id" => "Jasa teknis",
        "nb" => "Tekniske tjenester",
        "th" => "ผู้ให้บริการด้านเทคนิค",
        "sv" => "Tekniska tjänster",
        "fi" => "Tekniset palvelut",
        "vi" => "Dịch vụ kỹ thuật",
        "ms" => "Perkhidmatan teknikal",
        "meow_zh" => "喵喵工坊",
        "meow_ja" => "にゃんテック",
        _ => "Technical Services"
    };

    private static string BackgroundSectorLabel(string sector) => sector switch
    {
        "services" => BackgroundServiceLabel(),
        "art" => DirectoryLabel("skill.Art"),
        "audio" => DirectoryLabel("skill.Audio"),
        "qa" => DirectoryLabel("cashbook.tx.qa"),
        _ => DirectoryLabel("l3." + sector)
    };

    private Action DirectoryBackground(VBoxContainer body)
    {
        const int pageSize = 12;
        long page = 0;
        var filters = new HFlowContainer();
        body.AddChild(filters);
        OptionButton Filter(string name, string title, IEnumerable<string> labels)
        {
            var picker = new OptionButton { Name = name, FitToLongestItem = false, CustomMinimumSize = new(175, 0) };
            StyleBusinessPicker(picker);
            picker.AddItem(DirectoryLabel(title) + " · " + Loc.Tr("social.filter.all"));
            foreach (string label in labels) picker.AddItem(label);
            filters.AddChild(picker);
            return picker;
        }
        var regions = Industry?.Background?.Regions ?? new List<L3Region>();
        var sectors = regions.SelectMany(r => r.Buckets).Select(b => b.Sector).Distinct().ToArray();
        var region = Filter("BackgroundRegion", "economy_finance.region", regions.Select(r => DirectoryRegion(r.Id)));
        var sector = Filter("BackgroundSector", "l3.sector", sectors.Select(BackgroundSectorLabel));
        var jump = new LineEdit { Name = "BackgroundPage", MaxLength = 19, Alignment = HorizontalAlignment.Right };
        StyleBusinessInput(jump);
        jump.CustomMinimumSize = new(95, jump.CustomMinimumSize.Y);
        var pages = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
        pages.AutowrapMode = TextServer.AutowrapMode.Off;
        Action draw = null;
        var previous = WorkspaceUi.ActionButton(Loc.Tr("ui.prev_page"), () => { page--; draw(); });
        var next = WorkspaceUi.ActionButton(Loc.Tr("ui.next_page"), () => { page++; draw(); });
        filters.AddChild(previous);
        filters.AddChild(jump);
        filters.AddChild(pages);
        filters.AddChild(next);

        IReadOnlyList<BackgroundRow> Rows(int key, bool ascending)
        {
            var ranges = (from r in regions
                          where region.Selected <= 0 || r == regions[region.Selected - 1]
                          from b in r.Buckets
                          where sector.Selected <= 0 || b.Sector == sectors[sector.Selected - 1]
                          from s in b.Segments
                          where s.Count > 0
                          select (s.First, s.Count, Region: r.Id, b.Sector)).ToList();
            long total = ranges.Sum(s => s.Count);
            long last = Math.Max(0, total - 1) / pageSize;
            page = Math.Clamp(page, 0, last);
            previous.Disabled = page == 0;
            next.Disabled = page == last;
            jump.Text = (page + 1).ToString();
            jump.Editable = total > 0;
            pages.Text = $"/ {last + 1:N0}   ·   {total:N0}";

            var ordered = key switch {
                1 => ranges.OrderBy(s => s.Region).ThenBy(s => s.First),
                2 => ranges.OrderBy(s => s.Sector).ThenBy(s => s.First),
                _ => ranges.OrderBy(s => s.First)
            };
            // Skip whole ranges even when jumping directly to the last page.
            long skip = page * pageSize;
            var result = new List<BackgroundRow>(pageSize);
            foreach (var range in ascending ? ordered.AsEnumerable() : ordered.Reverse()) {
                if (skip >= range.Count) { skip -= range.Count; continue; }
                int take = (int)Math.Min(pageSize - result.Count, range.Count - skip);
                for (int i = 0; i < take; i++) {
                    long offset = ascending ? skip + i : range.Count - 1 - skip - i;
                    result.Add(new(range.First + offset, range.Region, range.Sector));
                }
                if (result.Count == pageSize) break;
                skip = 0;
            }
            return result;
        }

        DirectoryColumn<BackgroundRow, int>[] columns = [
            new(0, "l3.id", 120, r => "#" + r.Id, Expand: true),
            new(1, "economy_finance.region", 130, r => DirectoryRegion(r.Region), Expand: true),
            new(2, "l3.sector", 140, r => BackgroundSectorLabel(r.Sector), Expand: true)
        ];
        draw = DirectoryTable(body, "WorldBackground", columns, Rows, r => r.Id.ToString(), _ => false,
            id => ShowBackgroundCompany(long.Parse(id)));
        region.ItemSelected += _ => { page = 0; draw(); };
        sector.ItemSelected += _ => { page = 0; draw(); };
        jump.TextSubmitted += text => {
            if (long.TryParse(text, out long value) && value > 0) page = value - 1;
            draw();
        };
        return draw;
    }

    private void ShowBackgroundCompany(long id)
    {
        var profile = Industry?.Background?.Preview(id, GameMonth);
        var window = MakeWorkspaceWindow(DirectoryLabel("world_dir.company_details"), new(620, 390), new(410, 280));
        var body = WorkspaceUi.Body(window);
        if (profile == null || !Industry.Background.TryLocate(id, out _, out var bucket, out var segment)) {
            WorkspaceUi.Heading(body, "#" + id, DirectoryLabel("l3.missing"));
            return;
        }
        string scope = bucket.IsIndividual
            ? DirectoryLabel("desk.finance")
            : $"{DirectoryLabel("world_map.estimate")} ({DirectoryLabel("ui.summary_total")} ÷ {DirectoryCount(bucket.Count)})";
        WorkspaceUi.Heading(body, profile.Name, $"{DirectoryLabel("l3.background")} · #{profile.Id} · {scope}");
        var grid = DirectoryGrid(body);
        DirectoryField(grid, "economy_finance.region", DirectoryRegion(profile.Region));
        DirectoryField(grid, "l3.sector", BackgroundSectorLabel(profile.Sector));
        int startYear = Industry.AnnualHistory?.StartYear ?? _calendar.StartYear;
        int year = startYear + (int)Math.Floor(segment.Month / 12d);
        int month = (segment.Month % 12 + 12) % 12 + 1;
        // Annual service cohorts store January as a placeholder for the first observed year.
        string founded = segment.Source == "annual:services"
            ? $"{year:0000} ({DirectoryLabel("world_map.estimate")})"
            : $"{year:0000}-{month:00}";
        DirectoryField(grid, "world_dir.founded", founded);
        DirectoryField(grid, "ui.employee_count", DirectoryCount(profile.Staff));
        DirectoryField(grid, "world_dir.cash", DirectoryAmount(profile.Cash));
        var employees = new Button { Text = DirectoryLabel("l3.employees"), Disabled = profile.Staff == 0 };
        body.AddChild(employees);
        employees.Pressed += () => {
            var detail = Industry?.Background?.View(id, GameMonth);
            employees.Disabled = true;
            DirectoryField(grid, "l3.employees", detail?.Employees is { Length: > 0 } ? string.Join(" · ", detail.Employees) : "—");
        };
    }
}
