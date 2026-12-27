#if DEBUG
using System;

public partial class GameManager
{
    internal static void RnClosedStoreTests()
    {
        static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Closed store: " + message);
        }

        const string holder = "host";
        const int month = 12;
        var closed = new IndustryCommerceState { Platform = "closed" };
        closed.Trials["store"] = new IndustryCommerceTrial { Joined = 1, LastOperated = month };
        closed.B01OpenStoreDelivery(month, 3);

        var missingApproval = ClosedGameStoreAllocation(closed, Platform.Console, holder, holder, month, false, 8, 3);
        var wrongMerchant = ClosedGameStoreAllocation(closed, Platform.Console, holder, "third-party", month, true, 8, 3);
        var wrongHardware = ClosedGameStoreAllocation(closed, Platform.PC, holder, holder, month, true, 8, 3);
        Require(missingApproval == 0 && wrongMerchant == 0 && wrongHardware == 0, "unapproved store, third party or incompatible platform accepted");
        Require(ClosedGameStoreAllocation(closed, Platform.Console, holder, holder, month, true, 8, 0) == 0, "zero funded capacity delivered");
        int shipped = ClosedGameStoreAllocation(closed, Platform.Console, holder, holder, month, true, 8, 3);
        int preorder = ClosedGameStoreAllocation(closed, Platform.Console, holder, holder, month, true, 4, 3 - shipped);
        Require(shipped == 3 && preorder == 0, "retail and preorder did not share the same funded slots");
        closed.Trials["store"].Paused = true;
        Require(ClosedGameStoreAllocation(closed, Platform.Console, holder, holder, month, true, 8, 3) == 0, "paused store fulfilled orders");
        closed.Trials["store"].Paused = false;
        Require(ClosedGameStoreAllocation(closed, Platform.Console, holder, holder, month + 2, true, 8, 3) == 0, "expired store fulfilled orders");
    }
}
#endif
