using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

// Presentation evidence belongs to the career in which the account unlock committed.
// All references address existing business records. Opening a file never certifies an award.
internal sealed record CampusAwardEvidence(int Month, string[] Archives, CampusAwardFact[] Facts)
{
    internal const string SaveKey = "campus_award_evidence_cosmetic";
    public string Subject { get; init; }
    public EmpireKind? Division { get; init; }
    public EmpireNotice Decision { get; init; }
    public CampusAwardPatent Patent { get; init; }
    public int? RuntimeFeeMonth { get; init; }
}
internal sealed record CampusAwardFact(string Key, double Value, string Format = "N0", double? Second = null);
internal sealed record CampusAwardPatent(string Medium, int Quarter, string Buyer);

public partial class IndustryCampaignData
{
    [JsonInclude, JsonPropertyName(CampusAwardEvidence.SaveKey)]
    internal Dictionary<string, CampusAwardEvidence> AwardEvidence { get; private set; } = new(StringComparer.Ordinal);
}

public partial class GameProject
{
    // Reading DesktopId can allocate a replay ID for an old project. A display reference must only observe it.
    internal string ExistingAwardProjectId => desktopId;
}

public partial class GameManager
{
    private CampusAwardEvidence AwardFacts(params CampusAwardFact[] facts) => new(GameMonth, [], facts);
    private CampusAwardEvidence AwardArchives(params string[] ids) => new(GameMonth, ids, []);
    private static string AwardDeviceId(int id) => "device/" + id.ToString(CultureInfo.InvariantCulture);
    private CampusAwardEvidence AwardDevice(IndustryHardwareProduct product) => new(GameMonth, [AwardDeviceId(product.Id)],
        [new("ui.sales", product.ShippedUnits)]) { Subject = product.Name };
    private CampusAwardEvidence AwardGame(GameProject project, params CampusAwardFact[] facts) => new(GameMonth,
        project.ExistingAwardProjectId is { Length: > 0 } id ? ["game/" + id] : [], facts) { Subject = project.Name };
    private CampusAwardEvidence AwardMilestone(string id, params CampusAwardFact[] facts) => new(GameMonth, ["event/" + id], facts);
    private string[] ShippedWallIds() => Frontiers.Projects.Where(row => row.Value.Stage == IndustryFrontierStage.Shipped)
        .Select(row => "event/frontier:shipped:" + row.Key).ToArray();
    private CampusAwardEvidence AwardDecision(EmpireNotice notice) => new(GameMonth, [], []) { Decision = notice };

    internal void RememberCampusAward(string id, CampusAwardEvidence evidence)
    {
        if (evidence != null && HasIndustryCampaign) Industry.AwardEvidence?.TryAdd(id, evidence);
    }

    internal CampusAwardEvidence CampusSchoolCompletion() => AwardMilestone("frontier:title") with {
        Facts = [new("ui.progress", GameManager.FrontierSchoolIds.Length)]
    };
}

public partial class AchievementManager
{
    internal bool TryUnlockV231(string id, CampusAwardEvidence evidence) => AchievementV231Progress.TryUnlock(this, id, evidence);
}
