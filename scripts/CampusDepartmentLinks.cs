public partial class GameManager
{
    private string CampusPeer(string owner) => CampusDivision(owner)?.Kind switch
    {
        EmpireKind.Games => Peer(EmpireKind.Engine),
        EmpireKind.Engine => Peer(EmpireKind.Games),
        EmpireKind.Hardware => Peer(EmpireKind.OS),
        EmpireKind.OS => Peer(EmpireKind.Hardware),
        _ => null
    };
    private string Peer(EmpireKind kind) => Empire.Find(kind) is {} d ? CampusOwner(d) : null;
}
