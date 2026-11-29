using System;
using System.Linq;

// Godot keeps arguments after its `--` separator in a separate array. Only enter this
// mode on an opt-in flag, and never interpret an invalid update request as a new upload.
internal sealed record WorkshopUploadCommand(string Folder, string PublishedId, string Error)
{
    internal static bool IsFlag(string s) => s == "--upload-mod" || s.StartsWith("--upload-mod=", StringComparison.Ordinal);

    internal static WorkshopUploadCommand Parse(string[] engine, string[] user)
    {
        string[] args = engine.Concat(user).ToArray();
        int first = Array.FindIndex(args, IsFlag);
        if (first < 0) return null;
        string folder = null, id = null;
        bool seen = false;
        WorkshopUploadCommand Invalid(string token) => new(null, null, Loc.TrF("upload.arguments", token));
        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            int equals = token.IndexOf('=');
            string key = equals < 0 ? token : token[..equals];
            string value = equals < 0 ? null : token[(equals + 1)..];
            switch (key)
            {
                case "--upload-mod":
                    if (seen) return Invalid(token);
                    seen = true;
                    if (value == null && (i + 1 == args.Length || args[i + 1].StartsWith('-'))) break;
                    goto case "--mod-dir";
                case "--mod-dir":
                    value ??= Next();
                    if (folder != null || string.IsNullOrWhiteSpace(value)) return Invalid(key);
                    folder = value;
                    break;
                case "--published-id":
                case "--published-file-id":
                case "--workshop-id":
                    value ??= Next();
                    if (id != null || !WorkshopUploadService.ParseId(value, out _)) return Invalid(key);
                    id = value;
                    break;
                default:
                    if (i > first || i >= engine.Length) return Invalid(token);
                    break; // Engine arguments preceding the command, e.g. --path.
            }
            string Next() => i + 1 < args.Length && !args[i + 1].StartsWith('-') ? args[++i] : null;
        }
        return new(folder, id, null);
    }
}
