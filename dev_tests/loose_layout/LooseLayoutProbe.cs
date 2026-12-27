using Godot;
using System;
using System.IO;

public partial class LooseLayoutProbe : Node
{
    public override void _Ready()
    {
        try
        {
            CheckLayouts();
            GD.Print("LOOSE_LAYOUT PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void CheckLayouts()
    {
        string root = Path.Combine(Path.GetPathRoot(System.Environment.CurrentDirectory), "发行 测试", "游戏开发商");
        string data = Path.Combine(root, "data");
        string inner = Path.Combine(data, "GameTycoon.exe");
        string launcher = Path.Combine(root, "GameTycoon.exe");
        string marker = Path.Combine(root, "game-tycoon-layout.txt");
        string project = Path.Combine(data, "project.binary");
        const string version = "game-tycoon/windows-embedded/1";

        Check("embedded without project.binary", root, inner, launcher, marker, version);
        Check("Windows path casing and CRLF", root, Path.Combine(root, "DATA", "gametycoon.EXE"), launcher, marker, version + "\r\n");
        Check("legacy loose package", root, inner, project, null, null);
        Check("flat executable", root, launcher, launcher, marker, version);
        Check("flat executable in a data directory with same-name parent", data, inner, launcher, null, null);
        Check("missing parent launcher", data, inner, null, marker, version);
        Check("wrong inner executable name", data, Path.Combine(data, "Godot.exe"), launcher, marker, version);
        Check("marker alongside inner executable", data, inner, launcher, Path.Combine(data, "game-tycoon-layout.txt"), version);
        Check("unknown layout version", data, inner, launcher, marker, "game-tycoon/windows-embedded/2");
        Check("invalid marker contents", data, inner, launcher, marker, version + " extra");
        Check("unreadable marker", data, inner, launcher, marker, null);
        Check("editor embedded lookalike", data, inner, launcher, marker, version, editor: true);
        Check("editor legacy lookalike", data, inner, project, null, null, editor: true);
    }

    private static void Check(string scenario, string expected, string executable, string existingFile,
        string markerPath, string markerContents, bool editor = false)
    {
        string actual = LooseData.ResolveInstallRoot(executable, editor, path => path == existingFile || path == markerPath,
            path => path == markerPath ? markerContents : throw new InvalidOperationException($"Unexpected marker read: {path}"));
        if (actual != expected) throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}");
    }
}
