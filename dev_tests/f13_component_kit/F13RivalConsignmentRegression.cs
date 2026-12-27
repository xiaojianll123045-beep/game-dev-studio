#if DEBUG
using System;

public partial class GameManager
{
    internal void VerifyF13RivalConsignmentRegression()
    {
        static void Check(bool condition, string scenario)
        {
            if (!condition) throw new InvalidOperationException(scenario);
        }

        var rival = new FixF13Components();
        rival.Open(2, 230649, 0, 1, 1, planRivalConsignment: true);
        rival.Contracts.Add(new(true, 7, 3, 3, 42));
        rival.Contracts.Add(new(false, 7, 3, 3, 50.4));
        rival.CloseRivalConsignment(2, 240, 0);
        Check(rival.RequiredBuffer == 240 && rival.MemoryOrdered == 233 && rival.MediaOrdered == 233 && rival.Due == 3,
            "Rival ordinary orders respect capacity and subtract one month of contracted receipts");
        rival.Open(3, 230649, 0, 1, .802, planRivalConsignment: true);
        Check(rival.MemoryArrived == 233 && rival.MediaArrived == 187 && rival.Available == 194,
            "Actual delivery rounds up ordinary arrivals and leaves a genuine media shortage");

        var remaining = new FixF13Components { Memory = 25, Media = 25 };
        remaining.Open(2, 100, 0, 1, 1, planRivalConsignment: true);
        remaining.Use(5);
        remaining.Contracts.Add(new(true, 40, 3, 1, 0));
        remaining.Contracts.Add(new(false, 40, 3, 1, 0));
        remaining.Contracts.Add(new(true, 100, 4, 1, 0));
        remaining.CloseRivalConsignment(2, 100, 0);
        remaining.Open(2, 999, 0, 1, 1, planRivalConsignment: true);
        remaining.CloseRivalConsignment(2, 100, 0);
        Check(remaining.Memory == 20 && remaining.Media == 20 && remaining.Due == 3 &&
            remaining.MemoryOrdered == 40 && remaining.MediaOrdered == 40,
            "Same-month reentry preserves the due date and recomputes the same absolute net gap after use");

        var digitalModel = new IndustryHardwareProduct { Blueprint = new() { Medium = IndustryMedium.Digital } };
        var digital = digitalModel.F13Components;
        digital.TargetMonths = 2;
        int mediaDebits = 0;
        bool mediaSigned = SignComponentContract(digitalModel, false, 7, "NA", 1000, _ => {
            mediaDebits++;
            return true;
        });
        Check(!mediaSigned && mediaDebits == 0 && digital.Contracts.Count == 0,
            "Digital component contracts reject physical media before a cash debit");
        digital.Open(2, 200, 5, 1, 1, planRivalConsignment: true);
        digital.Contracts.Add(new(true, 7, 3, 1, 0));
        digital.CloseRivalConsignment(2, 10, 5);
        Check(digital.MemoryOrdered == 18 && digital.MediaOrdered == 25,
            "Digital assembly retains fully filled virtual media and uses the existing buffer multiplier");
        digital.Open(3, 200, 5, 1, 1, planRivalConsignment: true);
        Check(digital.Available == 25, "Virtual media does not block digital assembly");

        var historical = new FixF13Components { LastMonth = 2, Due = 3, MemoryOrdered = 230649, MediaOrdered = 230649 };
        historical.Open(3, 1000, 0, 1, .802, planRivalConsignment: true);
        historical.CloseRivalConsignment(3, 240, 0);
        Check(historical.MemoryArrived == 230649 && historical.MediaArrived == 184981 &&
            historical.Due == 4 && historical.MemoryOrdered == 0 && historical.MediaOrdered == 0,
            "The real oversized order arrives at its old due date and is not repeated");

        var future = new FixF13Components { LastMonth = 1, Due = 3, Memory = 60, Media = 30,
            RequiredBuffer = 100, MemoryOrdered = 40, MediaOrdered = 70 };
        future.ChangeStock(true, -20, preserveOrder: true);
        future.Open(2, 5, 0, 1, 1, planRivalConsignment: true);
        future.Use(1);
        future.CloseRivalConsignment(2, 5, 0);
        Check(future.Memory == 39 && future.Due == 3 && future.MemoryOrdered == 40 && future.MediaOrdered == 70,
            "AI donor transfer and production do not overwrite an order still in transit");

        var baseline = new FixF13Components { Memory = 20, Media = 20 };
        baseline.Open(2, 100, 0, 1, 1);
        baseline.Contracts.Add(new(true, 40, 3, 1, 0));
        baseline.ChangeStock(true, 10);
        baseline.Use(5);
        baseline.CloseRivalConsignment(2, 10, 0);
        Check(baseline.RequiredBuffer == 100 && baseline.MemoryOrdered == 75 && baseline.MediaOrdered == 85 && baseline.Due == 3,
            "Player production keeps the existing order recalculation and is unaffected by rival finalization");

        var zeroCapacity = new FixF13Components { Memory = 2, Media = 2 };
        zeroCapacity.Open(2, 100, 5, 1, 1, planRivalConsignment: true);
        zeroCapacity.CloseRivalConsignment(2, 0, 5);
        Check(zeroCapacity.RequiredBuffer == 5 && zeroCapacity.MemoryOrdered == 3 && zeroCapacity.MediaOrdered == 3,
            "No new contract and zero feasible production still preserve the fixed stock target");
    }
}
#endif
