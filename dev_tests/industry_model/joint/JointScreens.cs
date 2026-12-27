#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

public partial class JointCareer
{
    private void Languages()
    {
        var dictionaries = (Dictionary<string,string>[])typeof(Loc).GetField("_dicts", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        Check(Loc.LangNames.Distinct().Count() == 35, "expected 35 languages");
        HashSet<string> keys = null;
        for (int i = 0; i < Loc.LangNames.Length; i++)
        {
            Loc.SetLang(i);
            string code = Loc.LangNames[i];
            using var source = JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://locales/industry_model/{code}.json"));
            var actual = new HashSet<string>();
            foreach (var entry in source.RootElement.EnumerateObject())
            {
                var value = entry.Value.GetString();
                Check(actual.Add(entry.Name) && !string.IsNullOrWhiteSpace(value) && dictionaries[i].ContainsKey(entry.Name) && Loc.Tr(entry.Name) == value, code + " missing, overwritten or duplicate " + entry.Name);
                object[] numbers = Enumerable.Range(1, 32).Select(n => (object)(n * 101)).ToArray();
                var rendered = Loc.TrF(entry.Name, numbers);
                Check(rendered == string.Format(value, numbers) && !Regex.IsMatch(rendered, @"\{\d+"), code + " bad format " + entry.Name);
            }
            keys ??= actual;
            Check(actual.Count > 0 && keys.SetEquals(actual), code + " key drift");
            var title = Loc.Tr("industry_model.history.title");
            var date = Loc.TrF("industry_model.history.available", "1990-02");
            Check(date.Split("1990-02").Length == 2 && (code != "zh" || title == "产业年鉴") && (code != "en" || title == "Industry Yearbook"), code + " title/date");
            using var main = JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://locales/{code}.json"));
            var credit = Loc.Tr("about.ai_credit");
            var fee = Loc.Tr("industry_model.tech.additional");
            Check(credit == main.RootElement.GetProperty("about.ai_credit").GetString() &&
                new[] { "DeepSeek", "GPT", "Gemini", "Claude" }.All(name => credit.Contains("]" + name + "[/url]")) &&
                credit.Split("[url=https://").Length == 5 && !fee.Contains("undefined"), code + " credits or fee");
            Log("language", new { code, keys = actual.Count, title, date, credit, fee });
        }
    }

    private IEnumerable<Control> VisibleControls() => game.FindChildren("*", "Control", true, false).OfType<Control>()
        .Where(c => c.IsVisibleInTree() && !c.IsQueuedForDeletion());
    private Control Target(string id)
    {
        var matches = VisibleControls().Where(c => id.StartsWith("app:")
            ? c.Name.ToString().StartsWith("DeskIcon_") && c.HasMeta("desk_target") && c.GetMeta("desk_target").AsString() == id
            : c.Name.ToString() == id).ToArray();
        Check(matches.Length == 1, $"{id}: expected one visible control, got {matches.Length}");
        return matches[0];
    }
    private async Task Click(string id)
    {
        if (id.StartsWith("IndustrySection_") && VisibleControls().OfType<OptionButton>().FirstOrDefault(c => c.Name == "IndustrySectionPicker") is { } picker)
        {
            int index = Enumerable.Range(0, picker.ItemCount).Single(i => picker.GetItemMetadata(i).AsString() == id[16..]);
            await Pick(picker, index);
            return;
        }
        if (id.StartsWith("app:") && !VisibleControls().Any(c => c.HasMeta("desk_target") && c.GetMeta("desk_target").AsString() == id))
            await Click("CompanyGroup1");
        await ClickControl(Target(id), id);
    }

    private async Task ClickControl(Control target, string id)
    {
        Check(target is not BaseButton { Disabled: true }, "disabled " + id);
        for (Node parent = target.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is ScrollContainer scroll) { scroll.EnsureControlVisible(target); await Frame(); }
        var viewport = target.GetViewport();
        Vector2 p = target.GetGlobalTransformWithCanvas() * (target.Size / 2);
        Check(viewport.GetVisibleRect().HasPoint(p), "outside viewport " + id);
        var boundsBefore = target.GetGlobalRect().ToString();
        viewport.PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p }, true);
        // PushInput doesn't warp the OS cursor. Sample the injected position before another frame can replace it.
        var hovered = viewport.GuiGetHoveredControl();
        var immediate = hovered?.GetPath().ToString();
        if (hovered == null || hovered != target && !target.IsAncestorOf(hovered))
        {
            Log("miss", new { id, boundsBefore, immediate, mouse = viewport.GetMousePosition().ToString(), point = p.ToString(), target = target.GetPath().ToString(), hit = hovered?.GetPath().ToString(), bounds = target.GetGlobalRect().ToString() });
            using var frame = viewport.GetTexture().GetImage();
            frame.SavePng("user://miss.png");
            throw new InvalidOperationException($"{id} occluded by {hovered?.Name}");
        }
        var money = game.ResMgr.Money;
        long tick = Stopwatch.GetTimestamp();
        foreach (bool down in new[] { true, false })
        {
            viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = p, GlobalPosition = p,
                ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
            await Frame();
        }
        await Frame(); await Frame();
        double elapsedMs = Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
        var texts = VisibleControls().Select(c => c switch { Label l => l.Text, Button b => b.Text, RichTextLabel r => r.Text, _ => "" })
            .Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
        Check(!texts.Any(t => t.Contains("industry_model.") || Regex.IsMatch(t, @"\{\d+[:},]")), "unresolved translation on " + id);
        Log("click", new { id, x = p.X, y = p.Y, elapsedMs, money, after = game.ResMgr.Money, text = texts.TakeLast(16).ToArray() });
    }

    private async Task Pick(OptionButton picker, int index)
    {
        string id = picker.Name.ToString();
        if (picker.Selected == index) return;
        var menu = picker.GetPopup();
        await Click(id);
        Check(menu.Visible, "popup missing " + id);
        async Task KeyPress(Key code)
        {
            foreach (bool down in new[] { true, false })
                menu.PushInput(new InputEventKey { Keycode = code, Pressed = down }, true);
            await Frame();
        }
        await KeyPress(Key.Home);
        for (int n = 0; n < index; n++) await KeyPress(Key.Down);
        await KeyPress(Key.Enter); await Frame(); await Frame();
        Check(((OptionButton)Target(id)).Selected == index, "selection failed " + id);
        Log("select", new { id, index });
    }

    private async Task MonthCloseFrames(string route)
    {
        int before = game.GameMonth;
        Clock(before);
        Check(game.Paused, "expected paused clock at entry");
        Control Overlay() => game.GetNodeOrNull<Control>("MonthCloseBusyLayer/MonthCloseBusyOverlay");
        var hint = Overlay().GetNode<Label>("MonthCloseBusyCard/MonthCloseFirstMonthHint");
        var card = Overlay().GetNode<Control>("MonthCloseBusyCard");
        var initialCardSize = card.Size;
        string pendingKey = null;
        void DetailRequested(string key) => pendingKey = key;
        bool expectHint = before == 0;
        string hintText = Loc.LangNames[Loc.CurrentLang] == "zh" ? "首月会较慢" : "The first month may take longer.";
        bool IsIdle() => Overlay() is { } overlay && overlay.IsVisibleInTree() &&
            Mathf.IsZeroApprox(hint.Modulate.A) && Mathf.IsZeroApprox(overlay.Modulate.A) && overlay.MouseFilter == Control.MouseFilterEnum.Ignore;
        Check(IsIdle(), "overlay not idle before " + route);
        var viewport = game.GetViewport();
        var frames = new List<(float X, string Pixels, Godot.Image Image)>();
        var rivals = game.GetNode<CompetitorAI>("CompetitorAI");
        var sourceField = typeof(CompetitorAI).GetField("_industryStudioSources", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException("_industryStudioSources");
        var sources = (List<(int Id, AIStudio Studio)>)sourceField.GetValue(rivals);
        int[] companyIds = null;
        var companyFrames = new List<Godot.Image>();
        var companyCards = new List<Godot.Image>();
        int hintedFrames = 0;
        Exception failure = null;
        int visible = 0, delays = 0;
        int firstPhase = -1;
        // Only stretch the first few real phases. Never call a second month step or force a draw.
        void SlowPhase(MonthClosePhase phase)
        {
            if (delays++ < 3) System.Threading.Thread.Sleep(110);
        }
        void Sample()
        {
            if (failure != null) return;
            try
            {
                var overlay = Overlay();
                if (overlay?.IsVisibleInTree() != true || !Mathf.IsEqualApprox(overlay.Modulate.A, 1f) || overlay.MouseFilter != Control.MouseFilterEnum.Stop) return;
                visible++;
                Check(card.Size.IsEqualApprox(initialCardSize) && overlay.GetGlobalRect().Encloses(card.GetGlobalRect()), "unstable or clipped month close card");
                Check(hint.IsVisibleInTree() && Mathf.IsEqualApprox(hint.Modulate.A, expectHint ? 1f : 0f),
                    "unexpected first-month hint on " + route);
                if (expectHint) hintedFrames++;
                var track = overlay.GetNode<Control>("MonthCloseBusyCard/MonthCloseBusyTrack");
                var marker = track.GetNode<Control>("MonthCloseBusyMarker");
                Check(marker.IsVisibleInTree(), "hidden marker");
                Check(marker.Position.X >= 0 && marker.Position.X <= track.Size.X - marker.Size.X, "marker outside track");
                var label = overlay.GetNode<Label>("MonthCloseBusyCard/MonthCloseBusyLabel");
                Check(label.IsVisibleInTree() && (label.Text.Contains("Closing month") || label.Text.Contains("月结")), "missing close label");
                var progress = card.GetNode<Control>("MonthCloseBusyCompanyProgress");
                Check(card.GetGlobalRect().Encloses(progress.GetGlobalRect()) && progress.GetRect().End.Y < track.Position.Y &&
                    card.GetGlobalRect().Encloses(track.GetGlobalRect()), "month detail and track layout");
                string drawnKey = pendingKey;
                pendingKey = null;
                if (drawnKey != null) Check(Mathf.IsZeroApprox(label.Modulate.A), "detail not drawn immediately: " + drawnKey);
                if (drawnKey is "ui.company_progress" or "month.progress.economy")
                {
                    Check(progress.IsVisibleInTree() && sources.Count > 0, "company frame without candidates");
                    var ids = sources.Select(s => s.Id).ToArray();
                    companyIds ??= ids;
                    Check(ids.SequenceEqual(companyIds) && ids.All(id => id > 0) && ids.SequenceEqual(ids.Distinct().OrderBy(id => id)),
                        "unstable company decision order");
                    using var raw = viewport.GetTexture().GetImage();
                    var scale = (Vector2)raw.GetSize() / viewport.GetVisibleRect().Size;
                    var origin = progress.GetGlobalTransformWithCanvas();
                    var start = (Vector2I)((origin * Vector2.Zero) * scale);
                    var end = (Vector2I)((origin * progress.Size) * scale);
                    companyFrames.Add(raw.GetRegion(new Rect2I(start, end - start)));
                    var hintOrigin = hint.GetGlobalTransformWithCanvas();
                    var cardTop = card.GetGlobalTransformWithCanvas() * Vector2.Zero;
                    var hintTop = hintOrigin * Vector2.Zero;
                    var hintBottom = hintOrigin * hint.Size;
                    Check(Mathf.Abs(hintTop.Y - (cardTop.Y + card.Size.Y) - 6f) <= 0.5f, "first-month hint gap is not six pixels");
                    var topLeft = (Vector2I)(new Vector2(hintTop.X, cardTop.Y) * scale);
                    var bottomRight = (Vector2I)(hintBottom * scale);
                    var bounds = new Rect2I(topLeft, bottomRight - topLeft);
                    Check(bounds.HasArea() && new Rect2I(Vector2I.Zero, raw.GetSize()).Encloses(bounds), "hint outside viewport");
                    companyCards.Add(raw.GetRegion(bounds));
                    return;
                }
                if (frames.Count >= 4) return;
                float x = marker.Position.X;
                if (frames.Count == 0) firstPhase = delays;
                if (frames.Any(f => Mathf.IsEqualApprox(f.X, x))) return;
                var transform = track.GetGlobalTransformWithCanvas();
                var image = viewport.GetTexture().GetImage();
                try
                {
                    var scale = (Vector2)image.GetSize() / viewport.GetVisibleRect().Size;
                    var start = (Vector2I)((transform * Vector2.Zero) * scale);
                    var end = (Vector2I)((transform * track.Size) * scale);
                    var rect = new Rect2I(start, end - start);
                    Check(rect.HasArea() && new Rect2I(Vector2I.Zero, image.GetSize()).Encloses(rect), "track outside viewport");
                    using var crop = image.GetRegion(rect);
                    string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(crop.GetData()));
                    frames.Add((x, hash, image));
                }
                catch { image.Dispose(); throw; }
            }
            catch (Exception error) { failure = error; }
        }
        game.MonthDetailProbe += DetailRequested;
        game.StudioMonthPhaseCompleted += SlowPhase;
        RenderingServer.FramePostDraw += Sample;
        try
        {
            if (route == "button") await Click("NextMonth");
            else if (route == "shortcut")
            {
                viewport.GuiReleaseFocus();
                var key = DeskShortcuts.Bindings[DeskShortcuts.Month];
                Check(key != Key.None, "month key unbound");
                foreach (bool pressed in new[] { true, false })
                    viewport.PushInput(new InputEventKey { Keycode = key, Pressed = pressed }, true);
            }
            else
            {
                await Click("ToggleTime");
                var wait = Stopwatch.StartNew();
                while (game.GameMonth == before && wait.Elapsed.TotalSeconds < 45) await Frame();
            }
        }
        finally
        {
            game.MonthDetailProbe -= DetailRequested;
            game.StudioMonthPhaseCompleted -= SlowPhase;
            RenderingServer.FramePostDraw -= Sample;
            game.Paused = true;
            try
            {
                for (int i = 0; i < companyCards.Count; i++)
                    Check(companyCards[i].SavePng($"user://card-{route}-{i:D3}.png") == Error.Ok, "hint frame save failed");
                for (int i = 0; i < companyFrames.Count; i++)
                    Check(companyFrames[i].SavePng($"user://company-{route}-{i:D3}.png") == Error.Ok, "company frame save failed");
                for (int i = 0; i < frames.Count; i++)
                    Check(frames[i].Image.SavePng($"user://month-{route}-{i}.png") == Error.Ok, "frame save failed");
            }
            finally { foreach (var f in frames) f.Image.Dispose(); foreach (var image in companyFrames) image.Dispose(); foreach (var area in companyCards) area.Dispose(); }
        }
        bool hidden = IsIdle() && Mathf.IsEqualApprox(Overlay().GetNode<Label>("MonthCloseBusyCard/MonthCloseBusyLabel").Modulate.A, 1f);
        Log("company-progress", new { route, companyIds, total = companyIds?.Length, draws = companyFrames.Count });
        await Frame(); await Frame();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var done = viewport.GetTexture().GetImage();
        Check(done.SavePng($"user://month-{route}-done.png") == Error.Ok, "final frame save failed");
        Log("month-animation", new { route, before, after = game.GameMonth, hidden, visible, delays, firstPhase, expectHint, hintedFrames, hintText, cardSize = card.Size.ToString(),
            samples = frames.Select(f => new { f.X, f.Pixels }).ToArray() });
        if (failure != null) throw new InvalidOperationException("month capture failed", failure);
        Clock(before + 1);
        Check(companyIds != null && companyFrames.Count >= Math.Min(2, companyIds.Length), "missing company endpoint frames");
        Check(hidden && IsIdle(), "overlay not idle after " + route);
        Check(firstPhase == 0 && frames.Count > 0 && Mathf.IsZeroApprox(frames[0].X), "missing pre-phase zero frame: " + route);
        Check(frames.Select(f => f.Pixels).Distinct().Count() >= 2, "no rendered motion: " + route);
    }

    private async Task NotificationRegression()
    {
        // Graphics already opened the career and dismissed the tutorial.
        var viewport = game.GetViewport();
        var window = GetWindow();
        var originalSize = window.Size;
        var originalMode = window.Mode;
        bool HasNotice() => VisibleControls().Any(c => c.Name == "Notice");
        async Task Settle()
        {
            for (int i = 0; i < 8; i++) await Frame();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        async Task Capture(string stage)
        {
            await Settle();
            using var image = viewport.GetTexture().GetImage();
            Check(!image.IsEmpty() && image.SavePng($"user://notice-{stage}.png") == Error.Ok, "notice screenshot failed " + stage);
        }
        string Verify(string title, string expected)
        {
            var notice = Target("Notice");
            var inbox = Target("DesktopInboxButton");
            var bar = Target("DesktopTaskbar");
            var shelf = Target("CompanyShelf");
            var rect = notice.GetGlobalRect();
            var queue = ((Label)Target("NoticeQueueIndex")).Text.Replace(" ", "");
            Check(queue == expected && ((Label)Target("NoticeHeading")).Text == title, "wrong notification " + queue);
            Check(inbox is BaseButton { Disabled: false } && viewport.GetVisibleRect().Encloses(inbox.GetGlobalRect()), "inbox unavailable");
            var buttons = VisibleControls().OfType<BaseButton>().Where(b => bar.IsAncestorOf(b) || shelf.IsAncestorOf(b)).ToArray();
            Log("notice-layout", new { title, queue, size = window.Size.ToString(), viewportSize = viewport.GetVisibleRect().Size.ToString(),
                noticeRect = rect.ToString(), inboxRect = inbox.GetGlobalRect().ToString(), shelfRect = shelf.GetGlobalRect().ToString(), count = buttons.Length });
            Check(rect.HasArea() && viewport.GetVisibleRect().Encloses(rect) && notice.MouseFilter == Control.MouseFilterEnum.Stop &&
                !rect.Intersects(inbox.GetGlobalRect()) && !rect.Intersects(bar.GetGlobalRect()) && !rect.Intersects(shelf.GetGlobalRect()) &&
                buttons.Length > 0 && buttons.All(b => !rect.Intersects(b.GetGlobalRect())), "notice overlaps desktop buttons");
            return queue;
        }
        try
        {
            window.Mode = Window.ModeEnum.Windowed;
            await Settle();
            window.Size = new Vector2I(1280, 720);
            await Settle();
            var wide = window.Size;
            for (int i = 0; i < 16 && HasNotice(); i++) await Click("Notice");
            Check(!HasNotice(), "startup notices remain");
            string first = Loc.UiText("通知一", "First notice"), second = Loc.UiText("通知二", "Second notice");
            game.ShowToast(first, Loc.UiText("右下角按钮测试", "Desktop button check"), Colors.Gold, 60f);
            game.ShowToast(second, Loc.UiText("队列切换测试", "Queue transition check"), Colors.Cyan, 60f);
            await Capture("wide");
            string queueBefore = Verify(first, "#1/2");
            window.Size = new Vector2I(960, 720);
            await Capture("resized");
            Check(window.Size.X < wide.X, "window did not shrink");
            Verify(first, "#1/2");
            window.Size = wide;
            await Settle();
            Check(window.Size == wide, "window did not return to wide size");
            async Task Dismiss()
            {
                bool collapsed = !VisibleControls().Any(c => c.Name == "NoticeBody");
                await Click("Notice");
                if (collapsed) await Click("Notice");
            }
            await Dismiss();
            await Capture("second");
            string queueAfter = Verify(second, "#2/2");
            await Dismiss();
            await Capture("dismissed");
            Check(!HasNotice(), "notification queue not empty");
            game.ShowToast(first, Loc.UiText("打开通知中心", "Open notifications"), Colors.Gold, 60f);
            await Capture("before-click");
            Verify(first, "#1/1");
            Check(!VisibleControls().Any(c => c.Name == "DesktopInbox"), "inbox already open");
            await Click("DesktopInboxButton");
            await Capture("inbox");
            Target("DesktopInbox");
            Log("notification-regression", new { queueBefore, queueAfter, inboxOpened = true });
        }
        finally
        {
            window.Size = originalSize;
            window.Mode = originalMode;
        }
    }

    private string CheckAdvisorReport(string report, IndustryKernelStatement a, IndustryKernelStatement b)
    {
        string DateOf(int m) => $"{game.CalendarYearAt(m - 1)} 年 {(m - 1) % 12 + 1} 月";
        string range = $"{DateOf(a.Month)} → {DateOf(b.Month)}";
        double delta = b.Profit - a.Profit;
        string movement = delta == 0 ? "持平" : (delta < 0 ? "下降 " : "增长 ") + delta.ToString("+#,0.00;-#,0.00;0.00");
        string profit = delta == 0 ? $"税后利润 {b.Profit:N2}（持平）" : $"税后利润 {a.Profit:N2} → {b.Profit:N2}（{movement}）";
        var lines = report.Split('\n');
        Check(!report.Contains('\r') && lines[0] == range && lines.Single(line => line.StartsWith("税后利润 ")) == profit,
            "advisor date or profit line disagrees with statements");
        int advice = Array.FindIndex(lines, line => line.StartsWith("建议　"));
        int details = Array.FindIndex(lines, line => line.StartsWith("对利润变化的贡献"));
        Check(advice > 0 && details > advice && lines[details].Contains("成本及税") && lines[details].Contains("处置与保险"),
            "advisor advice or contribution order mismatch");
        var first = game.Kernel.World.LastOrDefault(w => w.Month == a.Month);
        var last = game.Kernel.World.LastOrDefault(w => w.Month == b.Month);
        bool own = first?.PlayerShipments > 0 || last?.PlayerShipments > 0;
        bool volume = own && first != null && last != null;
        bool share = volume && first.PlayerShipments >= 0 && last.PlayerShipments >= 0 && first.RivalShipments >= 0 && last.RivalShipments >= 0 &&
            (decimal)first.PlayerShipments + first.RivalShipments > 0 && (decimal)last.PlayerShipments + last.RivalShipments > 0;
        Check(lines.Count(line => line.StartsWith("已记录硬件销量 ")) == (volume ? 1 : 0) &&
            lines.Count(line => line.StartsWith("本公司占已记录硬件销量份额 ")) == (share ? 1 : 0), "unexpected hardware comparison rows");
        if (!own) Check(report.Contains("两期没有本公司的已记录硬件销量") && report.Contains("按作品及地区") &&
            report.Contains("售价和退货") && !report.Contains("市场信号较明显"), "unsupported hardware conclusion");
        Log("advisor-checked", new { range, profit, volume, share, own, advice, details });
        return $"税后利润变化　{range}　{movement}";
    }

    private async Task AdvisorRegression()
    {
        Check(Loc.LangNames[Loc.CurrentLang] == "zh", "advisor expects zh");
        MarketAdvisor.CheckCalculation();
        Log("advisor-calculation", new { passed = true });
        async Task Capture(string stage)
        {
            await Frame(); await Frame();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = game.GetViewport().GetTexture().GetImage();
            Check(!image.IsEmpty() && image.SavePng($"user://advisor-{stage}.png") == Error.Ok, "advisor capture " + stage);
        }
        async Task Inspect(int month)
        {
            Clock(month);
            var hash = State();
            var cash = game.ResMgr.Money;
            var statements = game.Kernel.Finance.Statements.Where(s => s.Month > 0 && s.Month <= month).ToArray();
            Check(statements.Length == month, "unexpected closed statement count");
            await Click("DesktopStart");
            var startAdvisor = Target("StartMarketAdvisor");
            await ClickControl(startAdvisor, "StartMarketAdvisor");
            await Capture($"{month}-independent");
            var report = ((Label)Target("MarketAdvisorReport")).Text;
            Check(!VisibleControls().Any(c => c.Name == "MarketAdvisorBack" || (c is Label l && l.Text.Contains("打开账本")) || (c is Button b2 && b2.Text.Contains("打开账本"))), "independent advisor leaked center navigation");
            Log("advisor-report", new { month, report, cash, hash, independent = true });
            if (month == 0)
                Check(report.Contains("至少需要两期完整关账"), "missing advisor empty state");
            else
            {
                var a = statements.Single(s => s.Month == 1);
                var b = statements.Single(s => s.Month == 2);
                CheckAdvisorReport(report, a, b);
            }
            Check(Target("MarketAdvisorReport") != null, "missing independent report");
            if (month == 0) await Click("MarketAdvisorClose"); else await Click("WindowClose");
            await Capture($"{month}-independent-closed");
            Check(!VisibleControls().Any(c => c.Name == "MarketAdvisorReport"), "independent advisor still open");
            Clock(month); State(hash);
            Check(game.ResMgr.Money == cash, "independent advisor changed cash");
            Log("advisor-read-only", new { month, cash, hash, independent = true });
        }
        await Inspect(0);
        await Step(1); await Step(2);
        await Inspect(2);
    }

    private async Task AdvisorHubRegression()
    {
        Check(Loc.LangNames[Loc.CurrentLang] == "zh", "advisor-hub expects zh");
        Clock(0);
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        Check(!tutorial.FirstContractDelivered && !game.EraShowsApp("business"), "business already unlocked");
        int month = 0;
        if (!game.OutsourceTaskPool.Any(t => t.OpeningService != null)) await Step(++month);
        var offer = game.OutsourceTaskPool.SingleOrDefault(t => t.OpeningService != null && !t.Accepted);
        Check(offer != null, "missing opening service");
        var team = game.GetNode<TeamManager>("TeamManager").Teams.FirstOrDefault(t =>
            game.PreviewOutsourceDelivery(t, offer).DisabledReason == null);
        Check(team != null, "no eligible team for opening delivery");
        var quote = game.PreviewOutsourceDelivery(team, offer);
        Check(game.SignOutsourceDelivery(team, offer, quote), "opening service signing failed");
        int deadline = month + offer.Duration + 3;
        while (!tutorial.FirstContractDelivered && month < deadline) await Step(++month);
        var receipts = game.ResMgr.Cashbook.Where(row => row.Category == "outsource" &&
            row.Detail == GameManager.ContractOfferTitle(offer) && row.Amount == offer.Reward).ToArray();
        Check(tutorial.FirstContractDelivered && game.EraShowsApp("business") && receipts.Length == 1 &&
            !game.OutsourceTaskPool.Contains(offer), "paid delivery did not unlock business");
        Log("advisor-hub-unlocked", new { month, offer.OpeningService, offer.Reward, receipt = receipts[0] });
        while (month < 2) await Step(++month);
        var closed = game.Kernel.Finance.Statements.Where(s => s.Month > 0 && s.Month <= month).TakeLast(2).ToArray();
        Check(closed.Length == 2 && closed[0].Month == month - 1 && closed[1].Month == month, "missing consecutive reports");
        var hash = State();
        var cash = game.ResMgr.Money;
        async Task Capture(string stage)
        {
            await Frame(); await Frame();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = game.GetViewport().GetTexture().GetImage();
            Check(!image.IsEmpty() && image.SavePng($"user://advisor-hub-{stage}.png") == Error.Ok, "hub capture " + stage);
        }
        void ReadOnly()
        {
            Clock(month); State(hash);
            Check(game.ResMgr.Money == cash, "advisor hub changed cash");
        }
        await Click("DesktopStart");
        await Click("StartMarketAdvisor");
        await Capture("independent");
        var independent = ((Label)Target("MarketAdvisorReport")).Text;
        Check(independent.Contains("税后利润") && independent.Contains("成本及税"), "missing independent financial report");
        await Click("MarketAdvisorClose");
        Check(!VisibleControls().Any(c => c.Name == "MarketAdvisorReport"), "standalone window still open");
        ReadOnly();
        await Click("DesktopStart");
        await Capture("menu");
        var entries = VisibleControls().OfType<Button>().Where(b => b.AccessibilityName == "经营中心" &&
            b.Alignment == HorizontalAlignment.Left).ToArray();
        Check(entries.Length == 1, $"expected one unlocked business menu entry, got {entries.Length}");
        await ClickControl(entries[0], "business-center");
        await Capture("summary");
        var summary = ((Label)Target("MarketAdvisorSummary")).Text;
        double delta = closed[1].Profit - closed[0].Profit;
        Check(summary == CheckAdvisorReport(independent, closed[0], closed[1]), "advisor summary disagrees with ledger");
        await Click("MarketAdvisor");
        await Capture("report");
        var report = ((Label)Target("MarketAdvisorReport")).Text;
        Check(report == independent && !VisibleControls().Any(c => c.Name == "MarketAdvisorClose"), "hub report or navigation mismatch");
        Check(summary == CheckAdvisorReport(report, closed[0], closed[1]), "advisor hub summary mismatch");
        ReadOnly();
        await Click("MarketAdvisorBack");
        await Capture("returned");
        Check(((Label)Target("MarketAdvisorSummary")).Text == summary && !VisibleControls().Any(c => c.Name == "MarketAdvisorReport"),
            "advisor did not return to business center");
        Target("MarketAdvisor");
        ReadOnly();
        Log("advisor-hub-read-only", new { month, cash, hash, delta, summary, report, sameReport = true, returned = true });
    }

    private async Task Graphics(string[] plan)
    {
        Check(DisplayServer.GetName() != "headless", "real renderer required");
        await Open("gui");
        for (int i = 0; i < 16; i++) await Frame();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Log("viewport", new { renderer = DisplayServer.GetName(), size = GetViewport().GetVisibleRect().Size.ToString(), language = Loc.LangNames[Loc.CurrentLang] });
        if (VisibleControls().Any(c => c.Name == "DeclineTutorial"))
        {
            await Click("DeclineTutorial");
            Check(!VisibleControls().Any(c => c.Name == "TutorialOffer"), "tutorial offer still open after decline");
        }
        if (plan is ["venture-demand"] || plan is ["advisor-hub"])
        {
            CheckVentureDemand();
            Log("venture-demand", new { passed = true });
            if (plan is ["advisor-hub"]) await AdvisorHubRegression();
            return;
        }
        if (plan is ["advisor"]) { await AdvisorRegression(); return; }
        if (plan is ["notification-regression"]) { await NotificationRegression(); return; }
        if (plan is ["month-animation"])
        {
            foreach (var route in new[] { "button", "shortcut", "automatic" }) await MonthCloseFrames(route);
            return;
        }
        string initial = State();
        bool standard = plan.Length == 0;
        if (standard) plan = new[] { "app:industry", "?IndustryChronicle", "Chronicle_trend", "?ChronicleRows", "Chronicle_events", "Chronicle_lineage", "Chronicle_capital", "Chronicle_talent", "Chronicle_macro", "Chronicle_timeline", "?ChronicleRows", "IndustrySection_market", "MarketTab_ecosystem", "MarketTab_signals", "?MarketMaker", "MarketTab_buyers", "IndustrySection_technology" };
        int shots = 0;
        foreach (var action in plan)
        {
            if (action.StartsWith('?')) { Target(action[1..]); continue; }
            if (action == "next") { Check(game.AdvanceIndustryOneMonth(), "next month blocked"); await Frame(); continue; }
            if (action == "reload")
            {
                var hash = State();
                await Open("gui-reload", Checkpoint("gui-" + shots), game.GameMonth); State(hash); continue;
            }
            await Click(action);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(!image.IsEmpty() && image.SavePng($"user://joint-{++shots:D2}.png") == Error.Ok, "frame capture failed");
        }
        Check(shots > 0, "empty mouse run");
        if (standard) { Clock(0); State(initial); }
    }
}
#endif
