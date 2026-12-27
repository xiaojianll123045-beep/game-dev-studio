using System;
using System.Collections.Generic;

// Values are shared only during one synchronous, read-only preview operation.
// Never keep a scope across an await, the next UI event, or a world mutation.
internal sealed class GameWizardPreviewScope
{
    private readonly Dictionary<object, object> values = new();
    private readonly IndustryCampaignData world;
    private readonly int month, day, thread;

    internal GameWizardPreviewScope(IndustryCampaignData world, int month, int day)
    {
        this.world = world;
        this.month = month;
        this.day = day;
        thread = Environment.CurrentManagedThreadId;
    }

    internal bool Matches(IndustryCampaignData current, int currentMonth, int currentDay) =>
        ReferenceEquals(world, current) && month == currentMonth && day == currentDay &&
        thread == Environment.CurrentManagedThreadId;

    internal T Get<T>(object key, Func<T> create)
    {
        if (values.TryGetValue(key, out var cached)) return (T)cached;
        T result = create();
        values.Add(key, result);
        return result;
    }

    internal void Clear() => values.Clear();
}

public partial class GameManager
{
    private GameWizardPreviewScope _gameWizardPreview;

    internal GameWizardPreviewScope GameWizardPreview =>
        _gameWizardPreview?.Matches(Industry, GameMonth, SettledBusinessDays) == true ? _gameWizardPreview : null;

    internal IDisposable BeginGameWizardPreview()
    {
        if (GameWizardPreview != null) return PreviewLease.Nested;
        var previous = _gameWizardPreview;
        _gameWizardPreview = new(Industry, GameMonth, SettledBusinessDays);
        return new PreviewLease(this, previous);
    }

    // Signing and its last-minute checks must read the live state. Clear the
    // enclosing operation as signing may change it before control returns.
    internal IDisposable SuspendGameWizardPreview()
    {
        if (_gameWizardPreview == null) return PreviewLease.Nested;
        var previous = _gameWizardPreview;
        previous.Clear();
        _gameWizardPreview = null;
        return new PreviewLease(this, previous);
    }

    private sealed class PreviewLease(GameManager owner, GameWizardPreviewScope previous) : IDisposable
    {
        internal static readonly PreviewLease Nested = new(null, null);
        private GameManager game = owner;

        public void Dispose()
        {
            if (game == null) return;
            game._gameWizardPreview = previous;
            game = null;
        }
    }
}
