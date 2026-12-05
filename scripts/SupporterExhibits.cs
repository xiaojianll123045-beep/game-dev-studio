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

    internal void SetUpExhibit(string id, Node3D model)
    {
        if (ExhibitHint(id, false) == null || OfficeFurniture.Find(id) == null) return;
        var area = new Area3D { CollisionLayer = 1, CollisionMask = 0 };
        area.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(.85f, .55f, .41f) }, Position = new(0, .275f, 0) });
        model.AddChild(area);
        area.InputEvent += (_, input, _, _, _) => {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } || OfficeBuilding || !CanUseDeskWindows || TutorialCapturesInput) return;
            switch (id)
            {
                case "launch_night_B09": StudioArcade.ShowPicker(UiLayer, this); break;
                case "launch_night_B11": OpenSupporterPortrait(); break;
                case "launch_night_B12":
                case "launch_night_B13": ShowProjectPanel(); break;
            }
        };
        if (id is not ("launch_night_B12" or "launch_night_B13")) return;
        bool countdown = id == "launch_night_B12";
        var caption = new Label3D { Position = new(0, .63f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Font = UiLayer?.GetThemeDefaultFont(), FontSize = 28, PixelSize = .0015f, OutlineSize = 6, OutlineModulate = WorkspaceUi.Ink };
        model.AddChild(caption);
        void Refresh()
        {
            bool en = Loc.CurrentLang != 0;
            if (!countdown)
            {
                var latest = _devMgr.CompletedProjects.LastOrDefault(p => p.IsReleased && GameDevManager.IsMarketEdition(p));
                caption.Text = latest == null ? (en ? Loc.Inline("Your first release goes here") : "等待首部作品") : ShortName(latest.Name);
                return;
            }
            var next = _devMgr.Projects.Where(p => !p.IsReleased && GameDevManager.IsMarketEdition(p))
                .OrderBy(Remaining).FirstOrDefault();
            if (next == null) { caption.Text = en ? Loc.Inline("No project in production") : "暂无在研作品"; return; }
            string time = next.Phase == DevPhase.ReadyToRelease ? (en ? Loc.Inline("Ready to launch") : "可以发售") :
                (en ? Loc.InlineFormat($"Est. {Remaining(next)} mo.") : $"预计还需 {Remaining(next)} 个月");
            caption.Text = ShortName(next.Name) + "\n" + time;
        }
        var timer = new Timer { WaitTime = 1.5, Autostart = true };
        timer.Timeout += Refresh;
        model.AddChild(timer);
        Refresh();
    }

    private static int Remaining(GameProject project) => project.Phase switch
    {
        DevPhase.ReadyToRelease => 0,
        DevPhase.Marketing => Math.Max(1, project.MarketingSprintMonths - project.MarketingSprintSpent),
        _ => Math.Max(1, Mathf.CeilToInt(project.EstimatedMonths - project.MonthsSpent))
    };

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
        var view = new SubViewport { Size = new(960, 540), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            Msaa3D = Viewport.Msaa.Msaa2X };
        window.AddChild(view);
        var world = new Node3D(); view.AddChild(world);
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("34495d"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = .9f };
        world.AddChild(new WorldEnvironment { Environment = environment });
        world.AddChild(new DirectionalLight3D { RotationDegrees = new(-48,-25,0), LightEnergy = 1.1f });
        var stage = SupporterCosmetics.Instantiate(SupporterCosmetics.Get("B11"));
        if (stage != null) world.AddChild(stage);
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 3, Position = new(0,1.9f,5.5f), Current = true };
        world.AddChild(camera); camera.LookAt(new(0,1.15f,0));
        // The stage fits eight employees per photo. Page through the actual roster.
        var roster = _empMgr.Employees.Select((emp,i) => (emp, skin: SupporterCosmetics.OutfitAt(i))).ToArray();
        int page = 0, pages = Math.Max(1,(roster.Length + 7) / 8);
        var group = new Node3D(); world.AddChild(group);
        var preview = new TextureRect { Texture = view.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddChild(preview);
        var banner = WorkspaceUi.Text(Founder.CompanyName ?? "", 22, Colors.White);
        banner.AutowrapMode = TextServer.AutowrapMode.Off;
        banner.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        banner.Position = new(28, 12);
        banner.Size = new(904, 32);
        banner.AddThemeColorOverride("font_outline_color", WorkspaceUi.Ink);
        banner.AddThemeConstantOverride("outline_size", 4);
        view.AddChild(banner);
        var names = WorkspaceUi.Text("", 14); body.AddChild(names);
        var buttons = WorkspaceUi.Actions(); body.AddChild(buttons);
        void Draw()
        {
            foreach (var n in group.GetChildren()) n.Free();
            var staff = roster.Skip(page*8).Take(8).ToArray();
            for (int i=0; i<staff.Length; i++)
            {
                var person = SupporterCosmetics.Instantiate(staff[i].skin);
                if (person == null) continue;
                int row = i/4, count = Math.Min(4, staff.Length-row*4);
                person.Scale = Vector3.One * .53f;
                person.Position = new((i%4-(count-1)*.5f)*.57f, row==0 ? .40f : .57f, row==0 ? .55f : -.16f);
                group.AddChild(person);
            }
            names.Text = $"{page+1}/{pages}   " + string.Join(" · ", staff.Select(r => TalentRosterName(r.emp)));
            view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        if (pages>1) buttons.AddChild(WorkspaceUi.ActionButton(en ? Loc.Inline("Next group") : "下一组合影", () => { page=(page+1)%pages; Draw(); }));
        var result = WorkspaceUi.Text("", 13, WorkspaceUi.Muted); body.AddChild(result);
        var save = WorkspaceUi.ActionButton(en ? Loc.Inline("Save photo") : "保存合影", async () => {
            view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInstanceValid(view) || !IsInstanceValid(result)) return;
            string dir = ProjectSettings.GlobalizePath("user://supporter_photos");
            string file = $"{dir}/LaunchNight-{DateTime.Now:yyyyMMdd-HHmmss-fff}-g{page+1}.png";
            using var image = view.GetTexture().GetImage();
            bool saved = DirAccess.MakeDirRecursiveAbsolute(dir) == Error.Ok && image?.SavePng(file) == Error.Ok;
            result.Text = saved ? file : en ? Loc.Inline("Could not save the photo.") : "合影保存失败。";
        });
        buttons.AddChild(save);
        Draw();
    }
}
