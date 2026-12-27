internal static class NewGameWizardText
{
    internal static string Get(string key, params object[] args) => Loc.TrF("newgame.ui." + key, args);
}
