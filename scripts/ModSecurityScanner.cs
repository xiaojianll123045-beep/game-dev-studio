using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

public enum ModRiskLevel
{
    Low,
    Medium,
    High,
    Critical,
    Dangerous
}

public struct DangerPattern
{
    public string File;
    public int Line;
    public string Code;
    public string Reason;
    internal ModRiskLevel OperationRisk;
}

public class ScanResult
{
    public string ModId;
    public ModRiskLevel RiskLevel;
    public List<DangerPattern> Patterns = new();
    public List<string> DllFiles = new();
    public List<string> ScriptFiles = new();
    public bool HasGDScript;
    internal bool HasLinkedEntry;
    public int GDScriptCount;
}

public static class ModSecurityScanner
{
    private static readonly Dictionary<string, (string ReasonKey, ModRiskLevel Risk)> DangerPatterns = new()
    {
        { @"OS\.execute\s*\(", ("modui.scan.execute", ModRiskLevel.High) },
        { @"OS\.shell_open\s*\(", ("modui.scan.shell_open", ModRiskLevel.Low) },
        { @"FileAccess\.open\s*\(", ("modui.scan.file_access", ModRiskLevel.Medium) },
        { @"FileAccess\.remove\s*\(", ("modui.scan.delete", ModRiskLevel.High) },
        { @"DirAccess\.remove\s*\(", ("modui.scan.delete", ModRiskLevel.High) },
        { @"DirAccess\.rename\s*\(", ("modui.scan.rename", ModRiskLevel.Medium) },
        { @"DirAccess\.copy\s*\(", ("modui.scan.copy", ModRiskLevel.Medium) },
        { @"\.dll\b", ("modui.scan.dll", ModRiskLevel.Low) },
        { @"CSharpScript", ("modui.scan.csharp", ModRiskLevel.Low) },
        { @"GD\.Load\s*\(", ("modui.scan.load_code", ModRiskLevel.Low) },
        { @"load\s*\(\s*""res", ("modui.scan.load_resource", ModRiskLevel.Low) },
        { @"preload\s*\(\s*""res", ("modui.scan.preload", ModRiskLevel.Low) },
        { @"HTTPRequest", ("modui.scan.network", ModRiskLevel.Low) },
        { @"System\.Diagnostics\.Process", ("modui.scan.process", ModRiskLevel.High) },
        { @"System\.IO\.File", ("modui.scan.dotnet_file", ModRiskLevel.Medium) },
        { @"System\.Net\.WebClient", ("modui.scan.dotnet_network", ModRiskLevel.Low) },
        { @"System\.Reflection\.Assembly", ("modui.scan.reflection", ModRiskLevel.High) },
    };

    private static readonly string[] DangerousExtensions = { ".dll", ".exe", ".ps1", ".bat", ".cmd", ".vbs", ".js", ".py" };

    public static ScanResult ScanMod(string folderPath, string modId)
    {
        var result = new ScanResult { ModId = modId, RiskLevel = ModRiskLevel.Low };

        if (!Godot.DirAccess.DirExistsAbsolute(folderPath))
            return result;

        using var dir = Godot.DirAccess.Open(folderPath);
        if (dir == null) return result;

        ScanDirectory(dir, folderPath, result, "");

        ClassifyRisk(result);
        return result;
    }

    private static void ScanDirectory(Godot.DirAccess dir, string basePath, ScanResult result, string subPath)
    {
        if (dir.ListDirBegin() != Godot.Error.Ok) return;

        while (true)
        {
            var f = dir.GetNext();
            if (string.IsNullOrEmpty(f)) break;
            if (f.StartsWith(".")) continue;

            string fullPath = subPath.Length > 0 ? $"{subPath}/{f}" : f;

            if (dir.IsLink(f))
            {
                result.HasLinkedEntry = true;
                continue;
            }
            if (dir.CurrentIsDir())
            {
                using var subDir = Godot.DirAccess.Open($"{basePath}/{fullPath}");
                if (subDir != null)
                    ScanDirectory(subDir, basePath, result, fullPath);
                continue;
            }

            string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();

            if (ext == ".gd")
            {
                result.HasGDScript = true;
                result.GDScriptCount++;
                ScanGDScript($"{basePath}/{fullPath}", result);
            }
            else if (ext == ".dll")
            {
                result.DllFiles.Add(fullPath);
            }
            else if (DangerousExtensions.Contains(ext))
            {
                result.ScriptFiles.Add(fullPath);
            }
        }

        dir.ListDirEnd();
    }

    private static void ScanGDScript(string filePath, ScanResult result)
    {
        if (!Godot.FileAccess.FileExists(filePath)) return;

        using var file = Godot.FileAccess.Open(filePath, Godot.FileAccess.ModeFlags.Read);
        if (file == null) return;

        string content = file.GetAsText();
        var lines = content.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;

            foreach (var kv in DangerPatterns)
            {
                if (Regex.IsMatch(line, kv.Key, RegexOptions.IgnoreCase))
                {
                    result.Patterns.Add(new DangerPattern
                    {
                        File = System.IO.Path.GetFileName(filePath),
                        Line = i + 1,
                        Code = line.Truncate(80),
                        Reason = Loc.Tr(kv.Value.ReasonKey),
                        OperationRisk = kv.Value.Risk
                    });
                }
            }
        }
    }

    private static void ClassifyRisk(ScanResult result)
    {
        bool hasDll = result.DllFiles.Count > 0;
        bool hasScriptFile = result.ScriptFiles.Count > 0;
        bool hasCriticalPattern = result.Patterns.Any(p => p.OperationRisk == ModRiskLevel.High);
        bool hasFileOp = result.Patterns.Any(p => p.OperationRisk == ModRiskLevel.Medium);
        bool hasAnyPattern = result.Patterns.Count > 0;

        if (hasScriptFile)
            result.RiskLevel = ModRiskLevel.Dangerous;
        else if (hasDll)
            result.RiskLevel = ModRiskLevel.Critical;
        else if (hasCriticalPattern)
            result.RiskLevel = ModRiskLevel.High;
        else if (hasFileOp || result.HasLinkedEntry)
            result.RiskLevel = ModRiskLevel.Medium;
        else if (hasAnyPattern || result.HasGDScript)
            result.RiskLevel = ModRiskLevel.Low;
        else
            result.RiskLevel = ModRiskLevel.Low;
    }

    public static string GetRiskLevelLabel(ModRiskLevel level)
    {
        return level switch
        {
            ModRiskLevel.Low => Loc.Tr("mod_risk.low"),
            ModRiskLevel.Medium => Loc.Tr("mod_risk.medium"),
            ModRiskLevel.High => Loc.Tr("mod_risk.high"),
            ModRiskLevel.Critical => Loc.Tr("mod_risk.critical"),
            ModRiskLevel.Dangerous => Loc.Tr("mod_risk.dangerous"),
            _ => Loc.Tr("mod_risk.unknown"),
        };
    }
}

public static class StringExt
{
    public static string Truncate(this string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..(maxLength - 3)] + "...";
    }
}
