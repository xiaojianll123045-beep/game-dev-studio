using System;
using System.Collections.Generic;

public sealed partial class IndustryCommerceState
{
    public int B01DeliveryWindow { get; set; } = -1;
    public int B01DeliveryRemaining { get; set; }

    internal bool B01ServesGameStore(Platform form, string holder, string owner, int month) =>
        IndustryCommerceModel.Compatible(Platform, form) && (Platform != "closed" || holder == owner) &&
        Trials.GetValueOrDefault("store") is { Joined: >= 0, Paused: false, Failed: < 0 } trial &&
        trial.LastOperated >= Math.Max(month - 1, LastMonth) && trial.LastOperated >= trial.Joined;

    internal bool B01ValidDelivery(int month) => B01DeliveryRemaining >= 0 &&
        B01DeliveryWindow >= -1 && B01DeliveryWindow <= month && (B01DeliveryWindow >= 0 || B01DeliveryRemaining == 0);

    internal int B01ReserveStoreDelivery(FixF18CapacityBudget capacity, double cloudReserve, int month)
    {
        if (Trials.GetValueOrDefault("store") is not { Joined: >= 0, Failed: < 0, Paused: false } store || store.Joined >= month)
            return 0;
        int reserve = B01DeliveryUnits(capacity.Available("store", cloudReserve) * GameTradeRules.Settings.B01StoreDeliveryReserve);
        capacity.Use(reserve);
        return reserve;
    }

    internal void B01OpenStoreDelivery(int month, double capacity)
    {
        B01DeliveryWindow = month;
        B01DeliveryRemaining = B01DeliveryUnits(capacity);
        F18CapacityUsed.Remove("store_orders");
    }

    // Orders arriving before the next server close still draw on the previous funded window.
    internal int B01AvailableStoreDelivery(int month) => B01DeliveryWindow >= 0 &&
        month >= B01DeliveryWindow && month - B01DeliveryWindow <= 1 ? Math.Max(0, B01DeliveryRemaining) : 0;

    internal void B01CommitStoreDelivery(int month, int delivered)
    {
        if (delivered <= 0) return;
        if (delivered > B01AvailableStoreDelivery(month)) throw new InvalidOperationException("Store delivery exceeded funded capacity.");
        B01DeliveryRemaining -= delivered;
        F18CapacityUsed["store_orders"] = F18CapacityUsed.GetValueOrDefault("store_orders") + delivered;
    }

    private static int B01DeliveryUnits(double capacity) => (int)Math.Clamp(Math.Floor(capacity), 0, int.MaxValue);
}

public partial class GameManager
{
    internal IndustryCommerceState B01ManagedGameStore(string owner) => owner == PlayerGamePayee ? Distribution :
        owner == null ? null : FindRivalFirm(owner)?.EntrantCommerce?.Channels;
}
