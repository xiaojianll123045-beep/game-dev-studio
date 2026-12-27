using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    internal static string ExhibitHint(string id, bool en) => id switch
    {
        "launch_night_B09" => en ? Loc.Inline("Click the placed kiosk to play an arcade game.") : "摆好后，点击试玩亭可以玩街机。",
        "launch_night_B11" => en ? Loc.Inline("Click the placed stage to take a studio portrait.") : "摆好后，点击合影台可以拍工作室合影。",
        "launch_night_B12" => en ? Loc.Inline("Shows your next project’s estimated time remaining.") : "展示在研作品的预计剩余工期。",
        "launch_night_B13" => en ? Loc.Inline("Shows your latest release. Click to browse your catalogue.") : "展示最新发售作品，点击可浏览作品目录。",
        _ => null
    };

    internal void UseOfficeExhibit(string id)
    {
        if (OfficeFurniture.Find(id) == null || !CanUseDeskWindows || TutorialCapturesInput) return;
        switch (id)
        {
            case "launch_night_B09": StudioArcade.ShowPicker(UiLayer, this); break;
            case "launch_night_B11": OpenSupporterPortrait(); break;
            case "launch_night_B12":
            case "launch_night_B13": ShowProjectPanel(); break;
        }
    }

    internal string ExhibitAction(string id)
    {
        bool en = Loc.CurrentLang != 0;
        if (id is "launch_night_B09" or "launch_night_B11") return ExhibitHint(id, en);
        if (id == "launch_night_B13")
        {
            var latest = _devMgr.CompletedProjects.LastOrDefault(p => p.IsReleased && GameDevManager.IsMarketEdition(p));
            return latest == null ? (en ? Loc.Inline("Your first release goes here") : "等待首部作品") : ShortName(latest.Name);
        }
        if (id != "launch_night_B12") return null;
        var next = _devMgr.Projects.Where(p => !p.IsReleased && GameDevManager.IsMarketEdition(p))
            .Select(p => (Project: p, Months: _devMgr.ForecastRemainingMonths(p)))
            .OrderBy(row => row.Months ?? float.PositiveInfinity).FirstOrDefault();
        if (next.Project == null) return en ? Loc.Inline("No project in production") : "暂无在研作品";
        string time = next.Months == 0 && next.Project.Phase == DevPhase.ReadyToRelease
            ? (en ? Loc.Inline("Ready to launch") : "可以发售") : GameProductionForecast.Duration(next.Months);
        return ShortName(next.Project.Name) + " · " + time;
    }

    private static string ShortName(string text)
    {
        var name = new System.Globalization.StringInfo(text ?? "");
        return name.LengthInTextElements <= 24 ? name.String : name.SubstringByTextElements(0, 23) + "…";
    }

    private void OpenSupporterPortrait()
    {
        bool en = Loc.CurrentLang != 0;
        var window = MakeWorkspaceWindow(en ? Loc.Inline("Launch Night portrait") : "首发之夜合影", new(630, 480), new(340, 300));
        var body = WorkspaceUi.Body(window);
        body.AddChild(WorkspaceUi.Text(Founder.CompanyName ?? "", 22));
        var preview = new TextureRect { Name = "PortraitPreview", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddChild(preview);
        var roster = _empMgr.Employees.Select((emp, i) => (emp, index: i)).ToArray();
        int page = 0, pages = Math.Max(1, (roster.Length + 7) / 8);
        Image photo = null;
        window.TreeExiting += () => photo?.Dispose();
        var names = WorkspaceUi.Text("", 14); body.AddChild(names);
        var buttons = WorkspaceUi.Actions(); body.AddChild(buttons);
        void Draw()
        {
            photo?.Dispose();
            photo = Image.CreateEmpty(960, 540, false, Image.Format.Rgba8);
            photo.Fill(new Color("34495d"));
            var staff = roster.Skip(page * 8).Take(8).ToArray();
            for (int i = 0; i < staff.Length; i++)
            {
                using var icon = EmployeePortraitMods.ReadImage(staff[i].emp, staff[i].index);
                if (icon == null || icon.IsEmpty()) continue;
                icon.Convert(Image.Format.Rgba8);
                float scale = 220f / Math.Max(icon.GetWidth(), icon.GetHeight());
                icon.Resize(Math.Max(1, Mathf.RoundToInt(icon.GetWidth() * scale)), Math.Max(1, Mathf.RoundToInt(icon.GetHeight() * scale)), Image.Interpolation.Lanczos);
                int columns = Math.Min(4, staff.Length - i / 4 * 4);
                var position = new Vector2I((960 - columns * 230) / 2 + i % 4 * 230, (staff.Length > 4 ? 40 : 160) + i / 4 * 230);
                photo.BlendRect(icon, new Rect2I(Vector2I.Zero, icon.GetSize()), position + (new Vector2I(220, 220) - icon.GetSize()) / 2);
            }
            preview.Texture = ImageTexture.CreateFromImage(photo);
            names.Text = $"{page+1}/{pages}   " + string.Join(" · ", staff.Select(r => TalentRosterName(r.emp)));
        }
        if (pages>1) buttons.AddChild(WorkspaceUi.ActionButton(en ? Loc.Inline("Next group") : "下一组合影", () => { page=(page+1)%pages; Draw(); }));
        var result = WorkspaceUi.Text("", 13, WorkspaceUi.Muted); body.AddChild(result);
        var save = WorkspaceUi.ActionButton(en ? Loc.Inline("Save photo") : "保存合影", () => {
            string dir = ProjectSettings.GlobalizePath("user://supporter_photos");
            string file = $"{dir}/LaunchNight-{DateTime.Now:yyyyMMdd-HHmmss-fff}-g{page+1}.png";
            bool saved = DirAccess.MakeDirRecursiveAbsolute(dir) == Error.Ok && photo?.SavePng(file) == Error.Ok;
            result.Text = saved ? file : en ? Loc.Inline("Could not save the photo.") : "合影保存失败。";
        });
        buttons.AddChild(save);
        Draw();
    }
}
