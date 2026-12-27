#if DEBUG
using System.Collections.Generic;

public partial class GameManager
{
    private int _ecoTechMonth = -1;
    private readonly List<object> _ecoTechRows = new();
    private void EcoTechObserve(int month, object row)
    {
        if (_ecoTechMonth != month)
        {
            _ecoTechRows.Clear();
            _ecoTechMonth = month;
        }
        _ecoTechRows.Add(row);
    }

    internal object[] EcoTechTrace(int month) => month == _ecoTechMonth ? _ecoTechRows.ToArray() : [];
}
#endif
