using System;
using System.Text.Json;

public partial class GameManager
{
#if DEBUG
    // After every observed module writes, before the shared kernel watermark commits.
    internal Action KernelAfterChronicleProbe;
#endif

    // Runs on the detached save aggregate. Missing fields get their DTO defaults; never
    // replay settled months or reconstruct economic evidence from an opening snapshot.
    internal static void ValidateIndustryLifecycle(IndustryCampaignData state, int clockMonth)
    {
        if (!ConsumerChoiceState.Valid(state.ConsumerChoice, clockMonth))
            throw new JsonException("Invalid consumer choice state");
        state.MigrateTechnologyDiffusion(state.WorldTechnology, clockMonth);
        state.ValidateTechnologyDiffusion(clockMonth);
        ValidateIndustryChronicle(state, clockMonth);
    }

    private void CloseIndustryLifecycleChronicle()
    {
        CloseIndustryChronicle();
#if DEBUG
        KernelAfterChronicleProbe?.Invoke();
#endif
    }
}
