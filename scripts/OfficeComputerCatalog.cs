using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record OfficeComputerBuild(string Model, string[] Parts)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HardwareParts { get; init; }
}
internal class ComputerEntry
{
    public string Id { get; set; }
    public string Zh { get; set; }
    public string En { get; set; }
    public string[] Source { get; set; }
    public int Year { get; set; }
    public int? Month { get; set; }
    public string[] Requires { get; set; }
    public string Role { get; set; }
    internal string Tech => "computer." + Id;
    internal string Name => Loc.UiText(Zh, En);
}
internal sealed class ComputerModel : ComputerEntry
{
    public string Benchmark { get; set; }
    public int? HistoricalPrice { get; set; }
    public int? TimeshareRent { get; set; }
    public int Rank { get; set; }
    public bool Portable { get; set; }
    public bool Upgradeable { get; set; }
}
internal sealed class ComputerPart : ComputerEntry
{
    public string Group { get; set; }
    public double Watts { get; set; }
    public double Cost { get; set; }
    public double Boost { get; set; }
}
internal sealed record OfficeComputerRating(double Index, string Source);
internal sealed record OfficeComputerPerformance(double BusinessReference, double DemandMultiple, Dictionary<string, double> RoleDemand,
    Dictionary<string, OfficeComputerRating> Models);

internal sealed class OfficeComputerCatalog
{
    private static readonly Lazy<OfficeComputerCatalog> Loaded = new(() => JsonSerializer.Deserialize<OfficeComputerCatalog>(
        Godot.FileAccess.GetFileAsString("res://scripts/world_tech/office_computers.json")));
    internal static OfficeComputerCatalog Data => Loaded.Value;
    private static readonly Lazy<OfficeComputerPerformance> PerformanceRules = new(() =>
        JsonSerializer.Deserialize<OfficeComputerPerformance>(Godot.Json.Stringify(
            Godot.GD.Load<Godot.Json>("res://assets/office_computer_performance.json").Data)));
    internal double? ModelIndex(string id) => PerformanceRules.Value.Models.GetValueOrDefault(id)?.Index;
    internal double RelativePerformance(OfficeComputerBuild build, double performance) =>
        (ModelIndex(build.Model) ?? PerformanceRules.Value.BusinessReference) * performance / ReferencePerformance;
    internal double LegacyRelativePerformance(double performance) =>
        performance / ReferencePerformance * PerformanceRules.Value.BusinessReference;
    public ComputerModel[] Models { get; set; }
    public ComputerPart[] Parts { get; set; }
    public string[] Roles { get; set; }
    public string[] OpeningOrder { get; set; }
    public int HostCapacity { get; set; }
    public int LegacyDeskPrice { get; set; }
    public int DesktopSeatCost { get; set; }
    public int ResearchWork { get; set; }
    public int Warranty { get; set; }
    public int UsedWarranty { get; set; }
    public int RefurbWarranty { get; set; }
    public int LeaseTerm { get; set; }
    public int PolicyInterval { get; set; }
    public double BasePrice { get; set; }
    public double RankPrice { get; set; }
    public double RankPerformance { get; set; }
    public double ReferencePerformance { get; set; }
    public double RoleBonus { get; set; }
    public double MinFactor { get; set; }
    public double MaxFactor { get; set; }
    public double AbsenceFactor { get; set; }
    public double HostPriceShare { get; set; }
    public double HostPowerShare { get; set; }
    public double DefaultBudget { get; set; }
    public double Failure { get; set; }
    public double UsedRisk { get; set; }
    public double RefurbRisk { get; set; }
    public double UsedPrice { get; set; }
    public double RefurbPrice { get; set; }
    public double LeaseRate { get; set; }
    public double RepairRate { get; set; }
    public double Residual { get; set; }
    public double MonthlyRetention { get; set; }
    public double NoiseBase { get; set; }
    public double NoiseScale { get; set; }
    internal IEnumerable<ComputerEntry> Entries => Models.Cast<ComputerEntry>().Concat(Parts);
    internal ComputerModel Model(string id) => Models.FirstOrDefault(x => x.Id == id);
    internal ComputerPart Part(string id) => Parts.FirstOrDefault(x => x.Id == id);
    internal bool Eligible(ComputerPart p, string model) => p.Id switch {
        "hdd" => model is "terminal" or "rack", "pcdisk" or "ssd" => model != "terminal",
        _ when model == "terminal" => p.Id is "cpu" or "ram" or "board" or "psu" or "case" or "keys" or "tape" or "backup" or "mono",
        _ => true };
    internal string[] Standard(string model, Func<string,bool> available) => Parts.Where(p => Eligible(p,model) && available(p.Tech) &&
        (p.Id is "cpu" or "ram" or "board" or "psu" or "case" or "keys" || p.Id == (model == "terminal" ? "tape" : "floppy") ||
        p.Id == (model == "home" ? "color" : "mono"))).Select(p => p.Id).Order(StringComparer.Ordinal).ToArray();
    internal string[] AssemblyStandard(string model, Func<ComputerPart, bool> available)
    {
        var parts = Parts.Where(part => Eligible(part, model) && available(part)).ToDictionary(part => part.Id);
        var core = parts.Values.Where(part => part.Id is "cpu" or "ram" or "board" or "psu" or "case" or "keys").Select(part => part.Id);
        string[] storage = model == "terminal" ? ["tape"] : ["ssd", "pcdisk", "hdd", "floppy"];
        string[] displays = ["lcd154", "lcd15", "color", "mono"];
        return core.Concat(storage.Where(parts.ContainsKey).Take(1)).Concat(displays.Where(parts.ContainsKey).Take(1))
            .Order(StringComparer.Ordinal).ToArray();
    }

    internal bool Valid(OfficeComputerBuild build, Func<string,bool> available) => build != null && Model(build.Model) is {} model && available(model.Tech) &&
        build.Parts != null && build.Parts.All(id => Part(id) is {} p && Eligible(p,model.Id) && available(p.Tech)) &&
        build.Parts.Select(id => Part(id).Group).Distinct(StringComparer.Ordinal).Count() == build.Parts.Length &&
        new[]{"cpu","ram","board","power","case","input"}.All(g => build.Parts.Any(id => Part(id).Group == g));
    internal static bool IsModeledComponent(string id) => id is "cpu" or "cpu_plus" or "ram" or "ram_plus" or "board" or "psu" or "case" or "hdd" or "pcdisk" or "ssd" or "gpu";

    internal static IndustryHardwareQuote Configure(IndustryHardwareBlueprint board, IndustryHardwareQuote q, double costFactor, double memoryPrice)
    {
        if (board.OfficeBuild is not {} cfg) return q;
        var data = Data;
        var model = data.Model(cfg.Model) ?? throw new JsonException("Unknown office computer model");
        var parts = cfg.Parts.Select(id => data.Part(id) ?? throw new JsonException("Unknown computer part")).ToArray();
        var peripheralParts = cfg.HardwareParts ? parts.Where(p => !IsModeledComponent(p.Id)) : parts;
        var componentQuotes = peripheralParts.Select(p => cfg.HardwareParts
            ? HardwarePeripherals.Quote(p.Id, board, costFactor, memoryPrice) : (p.Cost, p.Watts)).ToArray();
        double extras = componentQuotes.Sum(part => part.Item1), watts = componentQuotes.Sum(part => part.Item2);
        double factor = cfg.HardwareParts ? 1 : 1 + data.RankPerformance * (model.Rank - 1) + parts.Where(p=>p.Group is "cpu" or "ram").Sum(p=>p.Boost);
        return q with { Performance=q.Performance * factor, Watts=q.Watts + watts,
            Retail=q.Retail + extras + (cfg.HardwareParts ? q.UnitBom : 0),
            Extras=q.Extras + extras, IdealBom=q.IdealBom + extras, UnitBom=q.UnitBom + extras, OutsourcedBom=q.OutsourcedBom + extras,
            FabInvoice=q.FabInvoice + extras, FoundryInvoice=q.FoundryInvoice + extras };
    }
    internal double[] Work(OfficeComputerBuild cfg, double performance) => Roles.Select(role => Math.Clamp(
        RelativePerformance(cfg, performance) / PerformanceRules.Value.BusinessReference *
        (1 + (Model(cfg.Model)?.Role == role ? RoleBonus : 0) + cfg.Parts.Sum(id => Part(id)?.Role != role ? 0 : !cfg.HardwareParts ? Part(id).Boost : IsModeledComponent(id) ? 0 : HardwarePeripherals.WorkflowGain(id))),
        MinFactor, PerformanceRules.Value.DemandMultiple * PerformanceRules.Value.RoleDemand[role])).ToArray();
}
