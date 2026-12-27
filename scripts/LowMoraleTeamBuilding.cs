using Godot;

public partial class GameManager
{
    private void QueueLowMoraleTeamBuilding()
    {
        long cost = _res.QuoteTeamBuilding(null);
        if (cost <= 0) return;
        int month = GameMonth;
        bool Pending() => GameMonth == month && _res.QuoteTeamBuilding(null) == cost;
        QueueStudioEvent("morale:team-building", Pending, Loc.Tr("evt.teambuild_title"), Loc.Tr("evt.teambuild_desc"), Colors.Teal,
            new(Loc.Tr("dlg.confirm") + " · " + Loc.TrF("misc.total_cost", cost), () =>
            {
                return Pending() && _res.TeamBuilding(null);
            }, () => Pending() && _res.Money >= cost), new(Loc.Tr("evt.teambuild_no"), () => true));
    }
}
