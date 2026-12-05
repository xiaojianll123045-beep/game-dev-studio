using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>Runtime office models from enabled data and script mods. Packed resources are shared, nodes are per employee.</summary>
internal static class EmployeeModelMods
{
    private static readonly string[] Parts = { "Head", "HandL", "HandR", "FootL", "FootR" };
    private static readonly Dictionary<string, PackedScene> Models = new(StringComparer.Ordinal);
    private static readonly HashSet<string> MissingSockets = new(StringComparer.Ordinal);

    internal static void Clear() { Models.Clear(); MissingSockets.Clear(); }

    internal static void Apply(ModManifest mod)
    {
        if (mod.EmployeeModels.Count == 0) return;
        var imported = new Dictionary<string, PackedScene>(StringComparer.Ordinal);
        foreach (string slot in Parts.Prepend("Full"))
        {
            if (!mod.EmployeeModels.TryGetValue(slot, out string relative)) continue;
            if (!imported.TryGetValue(relative, out var scene))
                imported[relative] = scene = ReadModel(mod.Folder, relative);
            if (scene == null)
            {
                string message = $"[{mod.Name}] employee_models.{slot}: could not load {relative}";
                ModManager.LoadErrors.Add(message);
                GD.PushWarning(message);
                continue;
            }
            if (slot == "Full") Clear();
            Models[slot] = scene;
        }
    }

    private static PackedScene ReadModel(string folder, string relative)
    {
        var segments = relative.Replace('\\', '/').Split('/');
        if (relative.Contains(':') || segments.Any(s => s is "" or "." or "..")) return null;
        string path = folder;
        foreach (string segment in segments)
        {
            using var directory = DirAccess.Open(path);
            if (directory == null || directory.IsLink(segment)) return null;
            path += "/" + segment;
        }
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".fbx" or ".glb" or ".gltf") || !Godot.FileAccess.FileExists(path)) return null;
        bool fbx = extension == ".fbx";
        using GltfDocument document = fbx ? new FbxDocument() : new GltfDocument();
        using GltfState state = fbx ? new FbxState() : new GltfState();
        state.HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed;
        if (document.AppendFromFile(path, state) != Error.Ok) return null;
        var root = document.GenerateScene(state);
        if (root == null) return null;
        try
        {
            if (root is not Node3D || (root is not MeshInstance3D { Mesh: not null } &&
                !root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Any(n => n.Mesh != null))) return null;
            var scene = new PackedScene();
            return scene.Pack(root) == Error.Ok ? scene : null;
        }
        finally { root.Free(); }
    }

    internal static Node3D InstantiateBody() => Models.GetValueOrDefault("Full")?.Instantiate<Node3D>();

    internal static bool ApplyParts(EmployeeCharacter employee)
    {
        bool replacedHead = false;
        if (Models.Count == 0) return false;
        var sockets = Parts.Where(Models.ContainsKey).Select(slot => (slot, employee.FindChild(slot, true, false) as Node3D)).ToArray();
        foreach (var (slot, socket) in sockets)
        {
            if (socket == null)
            {
                if (MissingSockets.Add(slot)) GD.PushWarning($"[Mod] Employee model has no {slot} socket");
                continue;
            }
            var basis = socket.Basis;
            for (var parent = socket.GetParent<Node3D>(); parent != employee; parent = parent.GetParent<Node3D>())
                basis = parent.Basis * basis;
            if (!basis.IsFinite() || basis.Determinant() == 0) continue;
            // Keep the joint itself alive: authored animation tracks and the office typing solver target it.
            if (socket is MeshInstance3D mesh) mesh.Mesh = null;
            foreach (var child in socket.GetChildren().OfType<Node3D>()) child.Hide();
            // Supporter models, for example, have a 0.5 root scale. A loose part uses office model units.
            var mount = new Node3D { Name = "ModPart", Basis = basis.Inverse() * basis.Orthonormalized() };
            socket.AddChild(mount);
            mount.AddChild(Models[slot].Instantiate<Node3D>());
            replacedHead |= slot == "Head";
        }
        return replacedHead;
    }
}
