public partial class GameManager
{
    // Called after the month journal commits and before the desktop processes its next frame.
    private void PublishCampusMonth()
    {
        if (SelectedFloor == null)
            _campusFloor = Estate.Floors.Find(f => f.Region == _campusRegion)?.Id ?? 0;
        _campusView.PublishMonth(GameMonth, _campusRevision, CampusSnapshot());
    }
}

internal partial class CampusView
{
    private (int Month, int Revision, CampusRenderSnapshot Frame) _pendingMonth;

    internal void PublishMonth(int month, int revision, CampusRenderSnapshot frame) =>
        _pendingMonth = (month, revision, frame);

    internal CampusRenderSnapshot TakePublishedMonth(int month, int revision)
    {
        var pending = _pendingMonth;
        _pendingMonth = default;
        return pending.Month == month && pending.Revision == revision ? pending.Frame : null;
    }
}
