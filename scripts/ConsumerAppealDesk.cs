using Godot;
using System;
using System.Linq;

internal sealed partial class NewGameWorkflow
{
    internal ConsumerAppealDesk AddAppeal(Container host) => new(game, host, "ConceptAppeal");
}

// No scene ownership or game state in the projection. Update the same controls while typing.
internal sealed class ConsumerAppealDesk
{
    private readonly GameManager game;
    private readonly Label basis;
    private readonly Label[] labels = new Label[3];
    private readonly ProgressBar[] bars = new ProgressBar[3];
    private static readonly string[] Income = { "low", "middle", "high" };
    private string region;
    private Action render;
    private static string T(string key) => Loc.Tr("industry_model.appeal." + key);

    internal ConsumerAppealDesk(GameManager game, Container parent, string name)
    {
        this.game = game;
        var card = WorkspaceUi.Card(parent, rail: WorkspaceUi.Accent);
        card.Name = name;
        WorkspaceUi.Heading(card, T("title"), T("hint"));
        var regions = RegionalMarket.Regions;
        var picker = new OptionButton { Name = "AppealRegion", FitToLongestItem = false,
            AccessibilityName = Loc.Tr("economy_finance.region"), TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        GameManager.StyleBusinessPicker(picker);
        foreach (var id in regions) picker.AddItem(GameManager.U01RegionName(id));
        region = regions.Contains(game.HomeRegion) ? game.HomeRegion : regions[0];
        picker.Select(Array.IndexOf(regions.ToArray(), region));
        picker.ItemSelected += i => { region = regions[(int)i]; render?.Invoke(); };
        card.AddChild(picker);
        int month = game.GameMonth;
        var refresh = new Godot.Timer { WaitTime = .5, Autostart = true };
        refresh.Timeout += () =>
        {
            if (!card.IsVisibleInTree() || month == game.GameMonth) return;
            month = game.GameMonth;
            render?.Invoke();
        };
        card.AddChild(refresh);
        card.AddChild(basis = WorkspaceUi.Text("", 13, WorkspaceUi.Muted));
        for (int i = 0; i < Income.Length; i++)
        {
            labels[i] = WorkspaceUi.Text("", 13);
            labels[i].Name = "Appeal_" + Income[i];
            card.AddChild(labels[i]);
            bars[i] = WorkspaceUi.Progress(0);
            bars[i].Name = "AppealBar_" + Income[i];
            card.AddChild(bars[i]);
        }
        card.AddChild(WorkspaceUi.Text(T("basis"), 13, WorkspaceUi.Muted));
    }

    internal void Update(GameGenre genre, GameTheme theme, double? price, double? quality = null,
        bool free = false, string exclude = null, bool valid = true)
    {
        void Draw()
        {
            var estimate = valid ? game.PreviewConsumerAppeal(region, genre, theme, price, quality, free, exclude) : null;
            basis.Name = "AppealEvidence";
            basis.Text = estimate?.LocalPrice switch
            {
                0 => Loc.Tr("dev.free_play"),
                double local when local > 0 => $"{GameManager.U01RegionName(region)} · ¥{local:N2}",
                null when valid && !free && !price.HasValue => T("draft"),
                _ => T("unknown")
            };
            if (estimate is { DisclosedRivalTitles: > 0 })
            {
                string reference = estimate.ComparableLocalPrice is double median ? $"≈¥{median:N2}" : Loc.Tr("ui.price") + " · " + T("unknown");
                basis.Text += $"\n{T("competition")} × {estimate.DisclosedRivalTitles} · {reference}";
            }
            for (int i = 0; i < Income.Length; i++)
            {
                var row = estimate?.Bands.FirstOrDefault(b => b.IncomeBand == i);
                string reason = row?.Reason switch
                {
                    "price_unknown" => T("taste"),
                    "ownership" or "competition" or "taste" or "estimate" or "no_market" or "over_budget" or "quality_unknown" => T(row.Reason),
                    _ => T("unknown")
                };
                string score = "—";
                bars[i].Visible = false;
                if (row?.Attraction is double value && double.IsFinite(value))
                {
                    double points = Math.Round(100 * Math.Clamp(value, 0, 1));
                    score = $"≈{points:0}/100";
                    bars[i].Value = points;
                    bars[i].Visible = true;
                }
                labels[i].Text = $"{genre.Name()} × {theme.Name()} · {score} · {reason}";
                bars[i].AccessibilityName = labels[i].Text;
            }
        }
        render = Draw;
        Draw();
    }
}
