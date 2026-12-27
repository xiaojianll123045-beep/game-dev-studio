using System;
using System.Collections.Generic;

public partial class GameManager
{
    internal static WorkplaceSeat? PreferredAutomaticDesk(IEnumerable<WorkplaceSeat> candidates, Func<WorkplaceSeat, bool> equipped)
    {
        WorkplaceSeat? first = null;
        foreach (var seat in candidates)
        {
            if (equipped(seat)) return seat;
            first ??= seat;
        }
        return first;
    }

    private bool DeskHasComputer(WorkplaceSeat seat)
    {
        // The garage cache is rebuilt after assignment. Its asset socket uses the stable desk ID.
        string socket = seat is { Floor: 1, Room: 0 } ? FormattableString.Invariant($"desk/{seat.Number}") : WorkplaceSocket(seat);
        return Running(InstalledComputer(socket));
    }
}
