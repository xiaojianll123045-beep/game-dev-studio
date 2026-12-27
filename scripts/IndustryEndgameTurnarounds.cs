using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private bool FrontierFlagshipFailed(GameProject g) => _devMgr.ReleasedGameSources().Contains(g) && GameDevManager.UsesFullProduction(g) && g.Scale >= .7f &&
        GameMonth - g.OriginalReleaseMonth >= 6 && g.DevelopmentCost > 0 && g.Revenue < g.DevelopmentCost * .4 && !Frontiers.Turnarounds.ContainsKey(g.DesktopId);
    private static bool FrontierHardwareFailed(IndustryHardwareProduct h) => !h.Retired && IndustryHardwareDesign.IsPlatform(h.Blueprint.Form) &&
        h.Inventory >= 20 && h.InventoryValue > 0 && h.LastSale != null && h.Inventory > 3 * Math.Max(1, h.LastSale.Units);

    private GameProject[] RecoveryAddons(GameProject source) => _devMgr.Projects.Where(p => !p.IsReleased && p.BaseProject == source &&
        p.PostRelease is PostReleaseType.Expansion or PostReleaseType.SkinDLC).ToArray();

    private static bool CanReuseAssets(GameProject source, GameProject next) => !next.IsReleased && GameDevManager.UsesFullProduction(next) &&
        next.Scale < source.Scale && next.Phase is (DevPhase.Planning or DevPhase.ConceptPlanning or DevPhase.Developing) &&
        next.DevProgress < 1 && next.EstimatedMonths * .8f >= (GameDevManager.IsSequelProject(next) ? GameDevManager.SequelMinimumMonths : .25f);

    private void BuildFrontierTurnarounds(VBoxContainer body)
    {
        foreach (var g in _devMgr.ReleasedGameSources().Where(FrontierFlagshipFailed))
        {
            var box = WorkspaceUi.Card(body, rail: WorkspaceUi.Warn);
            FrontierLine(box, FrontierText("loss.game", g.Name, g.Revenue, g.DevelopmentCost), 16);
            var dlc = RecoveryAddons(g);
            FrontierAction(box, FrontierText("loss.cancel", dlc.Length), () => {
                if (!FrontierFlagshipFailed(g) || dlc.Length == 0 || !RecoveryAddons(g).SequenceEqual(dlc)) return false;
                foreach (var project in dlc) {
                    foreach (var team in _teamMgr.Teams.Where(t => t.CurrentProject == project)) { team.CurrentProject = null; team.Task = TeamTask.None; }
                    F17CancelProjectCommissions(project);
                    _devMgr.Projects.Remove(project);
                }
                return RecordFrontierRecovery(g.DesktopId, "cancel", g.Name);
            }, dlc.Length > 0);
            long fee = GameDevManager.GetPostReleaseCost(PostReleaseType.BugFixPatch, g);
            FrontierAction(box, FrontierText("loss.patch", fee), () => {
                return FrontierFlagshipFailed(g) && _devMgr.CommissionRecovery(g, PostReleaseType.BugFixPatch, fee) &&
                    RecordFrontierRecovery(g.DesktopId, "patch", g.Name);
            }, GameDevManager.CanCreatePostRelease(PostReleaseType.BugFixPatch, g) && _res.Money >= fee);
            foreach (var next in _devMgr.Projects.Where(n => CanReuseAssets(g, n)))
                FrontierAction(box, FrontierText("loss.reuse", next.Name), () => {
                    if (!FrontierFlagshipFailed(g) || !CanReuseAssets(g, next) || !_devMgr.Projects.Contains(next)) return false;
                    next.EstimatedMonths *= .8f;
                    if (!string.IsNullOrEmpty(g.EngineName)) {
                        next.EngineName = g.EngineName;
                        next.UsedStarterEngine = g.UsedStarterEngine;
                    }
                    next.GraphicsScore = Math.Max(next.GraphicsScore, g.GraphicsScore * .7f);
                    return RecordFrontierRecovery(g.DesktopId, "reuse", g.Name, next.Name);
                });
        }
        foreach (var product in Hardware.Products.Where(h => FrontierHardwareFailed(h) && !Frontiers.Turnarounds.ContainsKey("hw/" + h.Id)))
        {
            var box = WorkspaceUi.Card(body, rail: WorkspaceUi.Warn);
            string id = "hw/" + product.Id;
            FrontierLine(box, FrontierText("loss.device", product.Name, product.Inventory, product.LastSale.Units), 16);
            FrontierAction(box, FrontierText("loss.rent"), () => {
                if (!FrontierHardwareFailed(product) || Frontiers.Turnarounds.ContainsKey(id) || Hardware.Lines.Count == 0) return false;
                product.StockTarget = 0; product.Overflow = false;
                foreach (var line in Hardware.Lines) line.RentIdle = true;
                return RecordFrontierRecovery(id, "rent", product.Name);
            }, Hardware.Lines.Count > 0);
            FrontierAction(box, FrontierText("loss.slim", product.Inventory * 5), () => {
                if (!FrontierHardwareFailed(product) || Frontiers.Turnarounds.ContainsKey(id) || !FrontierPay(product.Inventory * 5, "bill.refit")) return false;
                var b = product.Blueprint with { Slim = true, Price = Math.Max(1, product.Blueprint.Price * .7), LaunchBundle = false, Workstation = false };
                var slim = new IndustryHardwareProduct { Id = Hardware.NextProductId, Name = FrontierText("slim_name", product.Name), Blueprint = b, LaunchMonth = GameMonth + 1,
                    TechRestorationGrade = product.TechRestorationGrade, PredecessorId = product.Id, GenerationMonth = product.GenerationMonth, Inventory = product.Inventory, InventoryValue = product.InventoryValue + product.Inventory * 5, InventoryUnitBom = (product.InventoryUnitBom > 0 ? product.InventoryUnitBom : product.InventoryValue / product.Inventory) + 5, Overflow = false, Runout = true };
                slim.StockOrigins = product.StockOrigins;
                product.StockOrigins = null;
                Hardware.Products.Add(slim); product.Inventory = 0; product.InventoryValue = 0; product.InventoryUnitBom = 0;
                StopClearanceProduction(product);
                return RecordFrontierRecovery(id, "slim", product.Name);
            });
            AddRecoveryPorts(box, product, id);
        }
    }
    private void RestoreClearanceRunout()
    {
        foreach (var variant in Hardware.Products.Where(p => p.Blueprint.Slim && p.PredecessorId > 0)) {
            var original = Hardware.Products.Find(p => p.Id == variant.PredecessorId);
            if (!IsHardwareClearance(variant.Blueprint, original)) continue;
            StopClearanceProduction(original);
            StopClearanceProduction(variant);
        }
    }

    // A conventional Slim advances the process. The turnaround refits paid stock on the original node.
    private bool IsHardwareClearance(IndustryHardwareBlueprint board, IndustryHardwareProduct original) =>
        original != null && board.Slim && board.Form == original.Blueprint.Form && board.MaskIndex == original.Blueprint.MaskIndex &&
        Frontiers.Turnarounds.GetValueOrDefault("hw/" + original.Id) == "slim";

    private static void StopClearanceProduction(IndustryHardwareProduct product)
    {
        product.Runout = true;
        product.StockTarget = 0;
        product.Overflow = false;
    }

    private bool RecordFrontierRecovery(string id, string action, params string[] names)
    {
        if (!Frontiers.Turnarounds.TryAdd(id, action)) return false;
        FrontierRecord("turnaround:" + id, "event.turnaround." + action, names);
        return true;
    }
}
