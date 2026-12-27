#if DEBUG
public partial class TechRealismProbe
{
    private static void CheckSignedRuntime()
    {
        const string isaA = "qa-runtime-a", isaB = "qa-runtime-b";
        const string source = "qa-runtime-source", host = "qa-runtime-host", bare = "qa-runtime-bare";
        var boardA = new OsHardwareTarget("board-a", OsHardwareKind.HomeComputer, 16, 64 * 1024, false, isaA);
        var boardB = new OsHardwareTarget("board-b", OsHardwareKind.HomeComputer, 32, 1024 * 1024, true, isaB);
        var noApi = new OsSystemDesign(OsKernel.Monitor, OsScheduler.SingleTask, OsUserModel.SingleUser,
            OsMemoryModel.Flat, OsInterface.None, OsSystemApi.None, OsSecurityModel.None);
        var state = new OsProjectState();
        var sourceVersion = new OsVersion { Major = 1, Hardware = [boardA, boardB] };
        var hostVersion = new OsVersion { Major = 1, Hardware = [boardB] };
        var bareVersion = new OsVersion
        {
            Major = 1, Hardware = [boardA], Design = noApi, IsaLanguages = new() { [isaA] = "ASM" }
        };
        state.Products.Add(new OsProduct { Id = source, Versions = [sourceVersion] });
        state.Products.Add(new OsProduct { Id = host, Versions = [hostVersion] });
        state.Products.Add(new OsProduct { Id = bare, Versions = [bareVersion] });

        Require(state.B06ApplicationRuntime(source, 1, source, 1, boardA.Id, signedIsa: isaA).Mode == OsRuntimeMode.Native,
            "signed ISA A runs natively on board A");
        Require(!state.B06ApplicationRuntime(source, 1, source, 1, boardB.Id, signedIsa: isaA).CanRun,
            "same OS major on board B does not run an ISA A build without a qualified runtime");
        Require(state.B06ApplicationRuntime(source, 1, source, 1, boardB.Id).Mode == OsRuntimeMode.Native,
            "legacy unsigned builds retain same-system reach");

        OsCompatibilityLayer TranslateFromA() => new(source, 3, 1)
        {
            Mode = OsRuntimeMode.InstructionTranslation, Qualifications = [new(boardB.Kind, isaB, boardA)]
        };
        hostVersion.CompatibilityLayers.Add(TranslateFromA());
        sourceVersion.CompatibilityLayers.Add(TranslateFromA());
        Require(!state.B06ApplicationRuntime(host, 1, source, 1, boardB.Id, month: 2, signedIsa: isaA).CanRun &&
            state.B06ApplicationRuntime(host, 1, source, 1, boardB.Id, month: 3, signedIsa: isaA).Mode == OsRuntimeMode.InstructionTranslation &&
            !state.B06ApplicationRuntime(host, 1, source, 1, boardB.Id, month: 3, signedIsa: isaB).CanRun,
            "translation uses the completed host B to guest A qualification and checks the guest ISA");
        Require(state.B06ApplicationRuntime(source, 1, source, 1, boardB.Id, signedIsa: isaA).Mode == OsRuntimeMode.InstructionTranslation,
            "a failed native check can fall through to qualified translation");

        Require(!state.B06ApplicationRuntime(bare, 1, bare, 1, boardA.Id).CanRun &&
            !state.B06ApplicationRuntime(bare, 1, bare, 1, boardA.Id, signedIsa: isaA).CanRun &&
            state.B06ApplicationRuntime(bare, 1, bare, 1, boardA.Id, signedIsa: isaA, directAsm: true).Mode == OsRuntimeMode.Native &&
            !state.B06ApplicationRuntime(bare, 1, bare, 1, boardA.Id, signedIsa: isaB, directAsm: true).CanRun,
            "an API-less target accepts only signed direct assembly for its actual ISA");

        const string archived = "qa-runtime-archived";
        Require(state.B06ApplicationRuntime(archived, 0, archived, 0, null, fallbackIsa: isaA, signedIsa: isaA).Mode == OsRuntimeMode.Native &&
            !state.B06ApplicationRuntime(archived, 0, archived, 0, null, signedIsa: isaA).CanRun &&
            !state.B06ApplicationRuntime(archived, 0, archived, 1, null, fallbackIsa: isaA, signedIsa: isaA).CanRun,
            "archived native reach requires exact ISA evidence and the same system major");
    }
}
#endif
