using Godot;
using System;
using System.Threading.Tasks;

/// <summary>全局音效管理</summary>
public partial class SoundManager : Node
{
    private AudioStreamPlayer _clickPlayer;
    private AudioStreamPlayer _hoverPlayer;
    private AudioStreamPlayer _bgmPlayer;
    private AudioStreamPlayer _menuPlayer;
    private AudioStreamPlayer _activeMusic;
    private AudioStream[] _bgmTracks = new AudioStream[2];
    private int _bgmIndex = 0;
    private AudioStream[] _extensionTracks;
    private Callable _extensionFinished;
    private int _extensionIndex;
    private static bool _quitting;

    internal static void HandleWindowClose(Node scene, Action closeCareer = null)
    {
        var tree = scene.GetTree();
        var window = tree.Root;
        bool previous = tree.AutoAcceptQuit;
        tree.AutoAcceptQuit = false;
        void Close()
        {
            if (closeCareer != null) closeCareer();
            else QuitWithAudio(scene);
        }
        window.CloseRequested += Close;
        scene.TreeExiting += () =>
        {
            window.CloseRequested -= Close;
            tree.AutoAcceptQuit = previous;
        };
    }

    internal static async void QuitWithAudio(Node scene)
    {
        if (_quitting) return;
        if (StudioMultiplayer.Instance?.TryLeaveHostCareer(() => QuitWithAudio(scene)) == true) return;
        _quitting = true;
        var tree = scene.GetTree();
        foreach (var child in scene.FindChildren("*", "AudioStreamPlayer", owned: false))
        {
            var player = (AudioStreamPlayer)child;
            player.Stop();
            player.Stream = null;
        }
        // Godot retires stopped voices on the mixer thread. Let that finish before stopping the audio driver.
        await Task.Delay(TimeSpan.FromSeconds(Math.Max(.25, AudioServer.GetOutputLatency() * 2)));
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        tree.Quit();
    }

    internal void SetExtensionPlaylist(AudioStream[] tracks, Callable finished)
    {
        _extensionTracks = tracks is { Length: > 0 } ? tracks : null;
        _extensionFinished = finished;
        _extensionIndex = 0;
        _bgmPlayer.Stream = _extensionTracks?[0] ?? _bgmTracks[_bgmIndex];
        PlayGameBgm();
    }

    public override void _Ready()
    {
        _clickPlayer = AddPlayer("Click", "switch6.wav", false);
        _hoverPlayer = AddPlayer("Hover", "rollover1.wav", false);
        _menuPlayer = AddPlayer("Menu", "bgm_加载.wav", true);
        _bgmPlayer = new AudioStreamPlayer { Name = "BgmPlayer", VolumeDb = 0f };
        AddChild(_bgmPlayer);
        string[] bgmFiles = { "Casa Bossa Nova.mp3", "Thinking Music.mp3" };
        for (int i = 0; i < bgmFiles.Length; i++)
        {
            string path = $"res://assets/sounds/{bgmFiles[i]}";
            var stream = ModAssetOverride.Load<AudioStream>(path);
            if (stream != null)
                _bgmTracks[i] = stream;
        }
        GD.Print($"Loaded BGM0={_bgmTracks[0] != null} BGM1={_bgmTracks[1] != null}");
        if (_bgmTracks[0] != null) _bgmPlayer.Stream = _bgmTracks[0];
        _bgmPlayer.Finished += _SwapBgm;
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_bgmPlayer)) _bgmPlayer.Finished -= _SwapBgm;
        foreach (var player in new[] { _clickPlayer, _hoverPlayer, _bgmPlayer, _menuPlayer })
        {
            if (!IsInstanceValid(player)) continue;
            player.Stop();
            player.Stream = null;
        }
        System.Array.Clear(_bgmTracks);
    }

    private AudioStream AddPlayerLoad(string path)
    {
        if (!FileAccess.FileExists(path)) { GD.Print($"WAV not found: {path}"); return null; }
        var res = ModAssetOverride.Load<AudioStream>(path);
        if (res != null) { GD.Print($"Loaded WAV: {path}"); return res; }
        // fallback: manual parse
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f == null) return null;
        var len = (int)f.GetLength();
        var buf = f.GetBuffer(len);
        if (len < 44) return null;
        int sr = buf[24] | (buf[25] << 8) | (buf[26] << 16) | (buf[27] << 24);
        int ch = buf[22] | (buf[23] << 8);
        int bits = buf[34] | (buf[35] << 8);
        int pos = 12, dSize = 0;
        while (pos < len - 8) { int csz = buf[pos+4] | (buf[pos+5] << 8) | (buf[pos+6] << 16) | (buf[pos+7] << 24); if (buf[pos]=='d' && buf[pos+1]=='a' && buf[pos+2]=='t' && buf[pos+3]=='a') { dSize = csz; break; } pos += 8 + csz; }
        pos += 8; if (dSize <= 0 || pos >= len) return null;
        int pcmLen = Mathf.Min(dSize, len - pos);
        var pcm = new byte[pcmLen]; System.Buffer.BlockCopy(buf, pos, pcm, 0, pcmLen);
        return new AudioStreamWav { Data = pcm, LoopMode = AudioStreamWav.LoopModeEnum.Disabled, Format = bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits, MixRate = sr, Stereo = ch >= 2 };
    }

    private void _SwapBgm()
    {
        if (_extensionTracks is { Length: > 0 })
        {
            if (ModBridge.ExtensionCallbackAlive(_extensionFinished)) _extensionFinished.Call();
            _extensionIndex = (_extensionIndex + 1) % _extensionTracks.Length;
            _bgmPlayer.Stream = _extensionTracks[_extensionIndex];
            RefreshVolume();
            return;
        }
        _bgmIndex = 1 - _bgmIndex;
        if (_bgmTracks[_bgmIndex] != null)
        {
            _bgmPlayer.Stream = _bgmTracks[_bgmIndex];
            RefreshVolume();
        }
    }

    private AudioStreamPlayer AddPlayer(string name, string file, bool loop)
    {
        var p = new AudioStreamPlayer { Name = $"{name}Player", VolumeDb = 0f };
        AddChild(p);
        if (loop) p.Finished += RefreshVolume;

        var path = $"res://assets/sounds/{file}";
        GD.Print($"SFX: loading {file}...");

        // 方案A: ResourceLoader
        var res = ModAssetOverride.Load<AudioStream>(path);
        if (res != null)
        {
            GD.Print($"SFX: {file} ResourceLoader type={res.GetType().Name}");
            p.Stream = res;
            return p;
        }

        // 方案B: 手动解析 WAV（兜底 + 确保 LoopMode 可控）
        if (!FileAccess.FileExists(path)) { GD.Print($"SFX: {file} not found"); return p; }
        var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f == null) return p;
        var len = (int)f.GetLength();
        var buf = f.GetBuffer(len);
        f.Close();
        if (len < 44) return p;

        int sr = buf[24] | (buf[25] << 8) | (buf[26] << 16) | (buf[27] << 24);
        int ch = buf[22] | (buf[23] << 8);
        int bits = buf[34] | (buf[35] << 8);
        int pos = 12, dSize = 0;
        while (pos < len - 8)
        {
            int csz = buf[pos+4] | (buf[pos+5] << 8) | (buf[pos+6] << 16) | (buf[pos+7] << 24);
            if (buf[pos]=='d' && buf[pos+1]=='a' && buf[pos+2]=='t' && buf[pos+3]=='a') { dSize = csz; break; }
            pos += 8 + csz;
        }
        pos += 8;
        if (dSize <= 0 || pos >= len) return p;
        int pcmLen = Mathf.Min(dSize, len - pos);
        var pcm = new byte[pcmLen];
        System.Buffer.BlockCopy(buf, pos, pcm, 0, pcmLen);

        var wav = new AudioStreamWav
        {
            Data = pcm, LoopMode = AudioStreamWav.LoopModeEnum.Disabled,
            Format = bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = sr, Stereo = ch >= 2
        };
        p.Stream = wav;
        GD.Print($"SFX: {file} direct OK ({pcmLen} bytes)");
        return p;
    }

    public void RefreshVolume()
    {
        float sv = GlobalSettings.SoundVolume / 100f * 80f - 80f; // 0→-80dB, 100→0dB
        _clickPlayer.VolumeDb = GlobalSettings.SoundEnabled ? sv : -80f;
        _hoverPlayer.VolumeDb = GlobalSettings.SoundEnabled ? sv : -80f;
        float mv = GlobalSettings.MusicVolume / 100f * 80f - 80f;
        bool audible = GlobalSettings.MusicEnabled && GlobalSettings.SoundEnabled && GlobalSettings.MusicVolume > 0;
        _bgmPlayer.VolumeDb = audible ? mv : -80f;
        _menuPlayer.VolumeDb = audible ? mv : -80f;
        if (_activeMusic == null) return;
        if (!audible) _activeMusic.Stop();
        else if (_activeMusic.Stream != null && !_activeMusic.Playing && _activeMusic.CanProcess()) _activeMusic.Play();
    }

    public void PlayGameBgm()
    {
        _menuPlayer?.Stop();
        _activeMusic = _bgmPlayer;
        RefreshVolume();
    }

    public void PlayMenuBgm()
    {
        _bgmPlayer?.Stop();
        _activeMusic = _menuPlayer;
        RefreshVolume();
    }

    public void StopBgm()
    {
        _activeMusic = null;
        _bgmPlayer?.Stop();
        _menuPlayer?.Stop();
    }
    public void PlayClick() { RefreshVolume(); if (GlobalSettings.SoundEnabled) _clickPlayer?.Play(); }
    public void PlayHover() { RefreshVolume(); if (GlobalSettings.SoundEnabled) _hoverPlayer?.Play(); }
}
