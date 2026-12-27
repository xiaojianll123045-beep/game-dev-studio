using System;
using System.IO;
using Godot;
using Steamworks;

public partial class WorkshopUploadWindow : Window
{
    private bool _standalone, _batch;
    private WorkshopUploadCommand _command;
    private WorkshopUploadService _attempt;
    private LineEdit _folder, _id;
    private Button _browse, _send, _close, _item, _cancel, _confirm;
    private OptionButton _visibility;
    private ProgressBar _progress;
    private FileDialog _picker;
    private Label _status;

    internal static bool TryLaunch(MenuManager menu)
    {
        var engine = OS.GetCmdlineArgs();
        var user = OS.GetCmdlineUserArgs();
        if (!Array.Exists(engine, WorkshopUploadCommand.IsFlag) && !Array.Exists(user, WorkshopUploadCommand.IsFlag)) return false;

        menu.SetProcessInput(false);
        menu.SetProcessUnhandledInput(false);
        GlobalSettings.EnsureLoaded();
        Loc.Init();
        var command = WorkshopUploadCommand.Parse(engine, user);
        if (command.Error != null || (command.Folder == null && DisplayServer.GetName() == "headless"))
        {
            GD.PrintErr(command.Error ?? Loc.Tr("upload.headless_folder"));
            menu.GetTree().Quit(2);
            return true;
        }
        var window = new WorkshopUploadWindow { _command = command, _batch = command.Folder != null, _standalone = true, Visible = false };
        menu.AddChild(window);
        if (!window._batch) window.ShowDialog();
        return true;
    }

    internal static void Open(Node parent)
    {
        var window = new WorkshopUploadWindow { Visible = false };
        parent.AddChild(window);
        window.ShowDialog();
    }

    private void ShowDialog()
    {
        Transient = true;
        Exclusive = true;
        PopupCenteredClamped(new Vector2I(680, 530), 0.95f);
        _browse.GrabFocus();
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        if (_batch)
        {
            GD.Print(Loc.Tr("upload.terms"), " ", WorkshopUploadService.AgreementUrl);
            Start(_command.Folder, _command.PublishedId);
            return;
        }
        Theme = UiTheme.Current;
        Title = Loc.Tr("upload.title");
        MinSize = new(380, 280);
        CloseRequested += Close;
        var background = new ColorRect { Color = UiTheme.Color("canvas"), MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var margins = new MarginContainer();
        AddChild(margins);
        margins.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (string edge in new[] { "left", "right", "top", "bottom" }) margins.AddThemeConstantOverride("margin_" + edge, 16);
        var scroll = new ScrollContainer { FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        margins.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(body);
        body.AddThemeConstantOverride("separation", 8);
        Label Text(string key)
        {
            var label = new Label { Text = Loc.Tr(key), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            body.AddChild(label);
            return label;
        }
        Text("upload.folder");
        var row = new HBoxContainer();
        body.AddChild(row);
        _folder = new LineEdit { Name = "ModDirectory", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(_folder);
        _browse = ButtonFor(row, "upload.browse", () => _picker.PopupCenteredClamped(new Vector2I(780, 520), .95f));
        _picker = new FileDialog { Title = Loc.Tr("upload.folder"), Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenDir, Unresizable = false, Transient = true, Exclusive = true };
        AddChild(_picker);
        string mods = Path.Combine(LooseData.InstallRoot, "mods");
        if (OS.HasFeature("editor")) mods = ProjectSettings.GlobalizePath("res://mods");
        if (Directory.Exists(mods)) _picker.CurrentDir = mods.Replace('\\', '/');
        _picker.DirSelected += path => _folder.Text = path;
        Text("upload.target");
        _id = new LineEdit { Name = "PublishedId", Text = _command?.PublishedId ?? "" };
        body.AddChild(_id);
        var visibilityLabel = Text("upload.visibility");
        _visibility = new OptionButton { Name = "UploadVisibility", AccessibilityName = visibilityLabel.Text, FitToLongestItem = false };
        body.AddChild(_visibility);
        _visibility.AddItem(Loc.Tr("upload.visibility_default"), 0);
        void AddVisibility(WorkshopVisibility visibility, string key) =>
            _visibility.AddItem(Loc.Tr(key), 1 + (int)visibility);
        AddVisibility(WorkshopVisibility.Private, "upload.visibility_private");
        AddVisibility(WorkshopVisibility.FriendsOnly, "upload.visibility_friends");
        AddVisibility(WorkshopVisibility.Public, "upload.visibility_public");
        _visibility.Select(0);
        Text("upload.terms");
        var links = new HFlowContainer();
        body.AddChild(links);
        ButtonFor(links, "upload.agreement", () => OS.ShellOpen(WorkshopUploadService.AgreementUrl));
        _item = ButtonFor(links, "upload.item", () => OS.ShellOpen(WorkshopUploadService.ItemUrl(_attempt.Id)));
        _item.Visible = false;
        _status = Text("upload.ready");
        _status.Name = "UploadStatus";
        _progress = new ProgressBar { Name = "UploadProgress", Visible = false };
        body.AddChild(_progress);
        var actions = new HFlowContainer();
        body.AddChild(actions);
        _send = ButtonFor(actions, "upload.send", () => Start(_folder.Text, _id.Text.Trim()));
        _confirm = ButtonFor(actions, "upload.confirm_submit", () => { _attempt.Confirm(); Refresh(); });
        _confirm.Visible = false;
        _cancel = ButtonFor(actions, "upload.cancel", CancelUpload);
        _cancel.Visible = false;
        _close = ButtonFor(actions, "ui.back", Close);
    }

    private static Button ButtonFor(Container parent, string key, Action action)
    {
        var button = new Button { Text = Loc.Tr(key) };
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    private void Close()
    {
        if (_attempt?.Busy == true) return;
        if (_standalone) GetTree().Quit();
        else QueueFree();
    }

    private void Start(string folder, string id)
    {
        if (_attempt?.Busy == true) return;
        _attempt = new WorkshopUploadService();
        int selected = _visibility?.GetSelectedId() ?? 0;
        WorkshopVisibility? visibility = selected == 0 ? null : (WorkshopVisibility)(selected - 1);
        _attempt.Start(folder, id, ProjectSettings.GlobalizePath("user://workshop_uploads"), visibility, waitForConfirmation: !_batch);
        Refresh();
        SetProcess(_attempt.Busy);
    }

    private void CancelUpload()
    {
        if (_attempt == null) return;
        _attempt.Cancel();
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (_attempt?.Busy != true) // CallResult may have completed in SteamManager's process this frame.
        {
            if (_attempt != null) Refresh();
            SetProcess(false);
            return;
        }
        _attempt.Tick(delta);
        Refresh();
        SetProcess(_attempt.Busy);
    }

    private void Refresh()
    {
        bool busy = _attempt.Busy;
        string text = _attempt.Message;
        if (!_batch && _attempt.Phase == UploadPhase.Submitting)
        {
            var stage = _attempt.ProgressStage;
            text = Loc.Tr(stage switch
            {
                EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig => "upload.stage_config",
                EItemUpdateStatus.k_EItemUpdateStatusPreparingContent => "upload.stage_content",
                EItemUpdateStatus.k_EItemUpdateStatusUploadingContent => "upload.submitting",
                EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile => "upload.stage_preview",
                EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges => "upload.stage_commit",
                _ => "upload.stage_waiting"
            });
            bool transferring = stage is EItemUpdateStatus.k_EItemUpdateStatusUploadingContent
                or EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile;
            _progress.Visible = transferring && _attempt.Percent.HasValue;
            if (_progress.Visible) _progress.Value = _attempt.Percent.Value;
            text += "\n" + (transferring && _attempt.EstimatedStageSeconds is int remaining
                ? Loc.Tr("upload.cancel_submitted") + " " + Loc.TrF("upload.estimated_wait", remaining)
                : Loc.Tr("upload.wait_unknown"));
        }
        else if (!_batch) _progress.Visible = false;
        if (_attempt.Id != 0) text += "\n" + Loc.TrF("upload.item_id", _attempt.Id);
        if (_batch)
        {
            if (busy) return;
            if (_attempt.Id != 0) text += "\n" + WorkshopUploadService.ItemUrl(_attempt.Id);
            if (_attempt.Phase == UploadPhase.Agreement) text += "\n" + WorkshopUploadService.AgreementUrl;
            GD.Print("[Workshop] ", text);
            GetTree().Quit(_attempt.Phase switch { UploadPhase.Success => 0, UploadPhase.Agreement => 3, _ => 1 });
            return;
        }
        _status.Text = text;
        _folder.Editable = _id.Editable = !busy;
        _visibility.Disabled = _send.Disabled = _browse.Disabled = _close.Disabled = busy;
        _confirm.Visible = _attempt.Phase == UploadPhase.ReadyToSubmit;
        _cancel.Visible = _attempt.Phase is UploadPhase.ReadyToSubmit or UploadPhase.Creating;
        _cancel.Disabled = _attempt.IsCancellationRequested;
        _item.Visible = _attempt.Id != 0 && !busy;
    }

    public override void _ExitTree() => _attempt?.Dispose();
}
