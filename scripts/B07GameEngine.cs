using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameProject
{
    internal bool B07UsesSourceRuntime => PostRelease is PostReleaseType.Port or PostReleaseType.Remaster or
        PostReleaseType.GameOfTheYear or PostReleaseType.Expansion or PostReleaseType.SkinDLC or
        PostReleaseType.ContentUpdate or PostReleaseType.BugFixPatch or PostReleaseType.ModKit;

    internal GameProject B07RuntimeEngineOwner()
    {
        var visited = new HashSet<GameProject>();
        GameProject owner = null;
        for (var project = this; project != null && visited.Add(project); project = project.BaseProject)
        {
            if (project.ExternalEngine is { } deal)
            {
                if (owner != null && (owner.ExternalEngine.OfferId != deal.OfferId || owner.ExternalEngine.Terms != deal.Terms)) break;
                owner = project;
                if (deal.Terms?.Model != EngineBizModel.Subscription) break;
            }
            if (!project.B07UsesSourceRuntime) break;
        }
        return owner;
    }

    internal F07EngineDeal B07RuntimeEngineDeal() => B07RuntimeEngineOwner()?.ExternalEngine;
}

public partial class GameManager
{
    internal string B07SignedGameEngineVersion(GameProject source)
    {
        var planId = source.WizardPlan?.EngineId;
        if (source.ExternalEngine == null && source.EngineGeneration > 0 &&
            planId?.StartsWith("engine/", StringComparison.Ordinal) == true)
        {
            // Old migrations updated the generation and plan but could leave the F06 snapshot on the old version.
            var parts = planId.Split('/', 4);
            if (int.TryParse(parts[1], out int slot) && slot >= 0 && Engines.ElementAtOrDefault(slot) is { } engine &&
                engine.Name == source.EngineName && engine.PublishedVersion(source.EngineGeneration)?.VersionId is { } version)
                return version;
        }
        return source.F06SignedEngineVersion ?? new WizardTechnology(this).SoftwareEngineVersion(planId);
    }
}
