public partial class GameManager
{
    internal static void SetIndustryScenario(IndustryKernelRules kernel, IndustryOsRules os, IndustryCrisisBalance crisis)
    {
        KernelConfig = new(() => kernel);
        OsBalance = new(() => os);
        CrisisSettings = new(() => crisis);
    }
}
