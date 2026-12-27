using System;
using System.Linq;

public partial class GameManager
{
    internal void AssertLegalAchievementContract()
    {
        const string mad = "ach_patent_mad_draw", bond = "ach_injunction_bond_lost", npe = "ach_npe_nightmare";
        static void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException("Legal settlement: " + detail);
        }
        static bool Earned(string id) => AchievementV231Progress.IsUnlocked(id);

        Check(LoadGame("user://qa-frontier-school-start.json"), "start from an unsettled career");
        Empire.Divisions.Add(new() { Kind = EmpireKind.Legal, Staff = 5, Target = 5 });
        string[] rivals = _competitor.OperatingStudios.Take(3).Select(studio => studio.Name).ToArray();
        var crossLicense = new EmpireCase(rivals[0], GameMonth + 1, 2000, false, true, false, 0);
        var win = new EmpireCase(rivals[1], GameMonth + 1, 2000, true, false, false, 0);
        var lostEscrow = new EmpireCase(rivals[2], GameMonth + 2, 2000, false, false, false, 0);
        foreach (var pending in new[] { crossLicense, win, lostEscrow }) Empire.Cases.Add(pending);
        Check(!Earned(mad) && !Earned(bond), "pending suits are ineligible");
        Check(StepIndustryMonth() && Empire.Cases.SequenceEqual(new[] { lostEscrow }) && Empire.Licenses.ContainsKey(rivals[0]) &&
            Earned(mad) && !Earned(bond), "settled MAD signs a cross-license, while MAD and winning escrow are returned");
        Check(StepIndustryMonth() && Empire.Cases.Count == 0 && Earned(bond), "final judgment forfeits the bond and awards after case removal");

        var frame = EmpireContext();
        var patentTrust = frame.Opponents.First(target => target.Id == "IP Trust");
        Check(Empire.ChallengeNpe(frame, patentTrust) && !Earned(npe), "preventive patent review has no extortion to defeat");
        Empire.Licenses.Remove(patentTrust.Id);
        Empire.NpeDemandUntil = GameMonth + 2;
        Empire.NpeRoyalty = 1000;
        Check(Empire.SettleNpe(frame) && !Earned(npe), "paying for a license does not qualify");
        Empire.Licenses.Remove(patentTrust.Id);
        Empire.NpeRoyaltyUntil = -1;
        Empire.NpeDemandUntil = GameMonth + 2;
        Check(Empire.ChallengeNpe(frame, patentTrust) && Empire.NpeDemandUntil == -1 && Earned(npe),
            "a successful patent review ends a live demand and awards");
        Godot.GD.Print("LEGAL_ACHIEVEMENT_CONTRACT_PASS");
    }
}
