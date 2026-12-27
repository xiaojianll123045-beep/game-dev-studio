#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class Office2dSmoke
{
    private static string Stage => File.ReadAllText(ProjectSettings.GlobalizePath("res://.godot/office2d-check/stage-path.txt")).Trim().Replace('\\','/');

    private static void LoadStagedCosmetics()
    {
        // Re-enter the loose-depot discovery path, keeping all other live DLC intact.
        var loaded = (List<DlcManifest>)DlcManager.Loaded;
        loaded.RemoveAll(d => SupporterCosmetics.IsPack(d.Id));
        var scan = typeof(DlcManager).GetMethod("ScanDlcFrom", BindingFlags.Static | BindingFlags.NonPublic);
        foreach (string pack in new[] {SupporterCosmetics.Wardrobe, SupporterCosmetics.LaunchNight})
            scan.Invoke(null, new object[] {Stage + "/" + pack + "/DLC/"});
        Require(loaded.Count(d => SupporterCosmetics.IsPack(d.Id) && d.Folder.StartsWith(Stage)) == 2, "staged loose DLC discovery");
        SupporterCosmetics.Refresh();
    }

    private void CheckAllDecor()
    {
        var cell = new Vector2I(2, 0);
        var tile = Find<Button>("Tile_2_0");
        var money = _game.ResMgr.Money;
        int capacity = Rooms.TotalCapacity;
        foreach (var item in SupporterCosmetics.Furniture)
        {
            var button = Find<Button>("Item_" + item.Id);
            var icon = SupporterCosmetics.Thumbnail(item.CatalogAsset);
            Require(icon != null && button.Icon == icon && button.Text.Contains(item.CatalogAsset.DisplayName), item.Id + " catalogue");
            Press(button);
            Press(tile);
            Require(Rooms.FurnitureAt(cell)?.Id == item.Id && tile.Icon == icon && tile.TooltipText.Contains(item.CatalogAsset.DisplayName), item.Id + " placement");
            Require(Rooms.SellFurniture(cell) && tile.Icon == null, item.Id + " removal");
        }
        Require(money == _game.ResMgr.Money && capacity == Rooms.TotalCapacity, "cosmetic cost/capacity");
        Pass("all 64 staged catalogue buttons, distinct placed tile icons, names and free removal");
    }

    private async Task CheckPortraitMod()
    {
        var roster = _game.GetNode<EmployeeManager>("EmployeeManager").Employees;
        var founder = roster.Single(e => e.IsFounder);
        var staff = roster.First(e => !e.IsFounder);
        var source = Stage + "/base/mod_docs/07-示例/employee_portraits";
        var install = new WorkshopInstall(70001, source, 1);
        ModManager.UpdateWorkshop(new() { install });
        var sample = ModManager.LoadedMods.Single(m => m.Id == install.ModId);
        ModManager.SetEnabled(sample, true);
        ModManager.ApplyAll(_game);
        Require(ModManager.ModStatus[sample.Id] == "OK", "normal mod apply");
        foreach (var person in new[]{founder, staff})
        {
            using var original = Image.LoadFromFile(source + "/" + sample.EmployeePortraits[person.IsFounder ? "founder" : "default"]);
            using var chosen = EmployeePortraitMods.ReadImage(person, roster.IndexOf(person));
            Require(original.GetData().SequenceEqual(chosen.GetData()), "sample PNG pixels " + person.Id);
        }
        var texture = EmployeePortraitMods.Texture(founder, roster.IndexOf(founder));
        var later = new ModManifest { Folder = source, Name = "Override" };
        later.EmployeePortraits["founder"] = "portraits/desk_robot.png";
        EmployeePortraitMods.Apply(later);
        Require(EmployeePortraitMods.Texture(founder, 0) != texture && EmployeePortraitMods.Caption(founder, 0) == later.Name, "later slot wins");
        var scratch = ProjectSettings.GlobalizePath("user://invalid-portraits");
        Directory.CreateDirectory(scratch);
        var bad = new ModManifest { Folder = scratch, Name = "Bad" };
        var bytes = File.ReadAllBytes(source + "/portraits/desk_robot.png");
        bytes[16] = 1;
        File.WriteAllBytes(Path.Combine(scratch, "huge-side.png"), bytes);
        File.WriteAllBytes(Path.Combine(scratch, "huge-file.png"), new byte[2097153]);
        File.WriteAllText(Path.Combine(scratch, "wrong.png"), "wrong file");
        foreach (var path in new[]{"../outside.png", source + "/portraits/desk_robot.png", "missing.png", "huge-side.png", "huge-file.png", "wrong.png", "portrait.glb"})
        {
            int before = ModManager.LoadErrors.Count;
            var previous = EmployeePortraitMods.Texture(founder, 0);
            bad.EmployeePortraits["founder"] = path;
            EmployeePortraitMods.Apply(bad);
            Require(ModManager.LoadErrors.Count == before + 1 && EmployeePortraitMods.Texture(founder, 0) == previous, "invalid slot " + path);
        }
        ModManager.ApplyAll(_game);
        Call(_game, "ShowAllEmployeesPanel");
        await Frames();
        foreach (var person in new[]{founder, staff})
        {
            var row = Find<Panel>("AllEmployees").FindChildren("*", "PanelContainer", true, false).OfType<PanelContainer>().Single(n => n.HasMeta("_empId") && n.GetMeta("_empId").AsInt32() == person.Id && !n.IsQueuedForDeletion());
            var thumb = (TextureRect)row.FindChild("EmployeePortrait", true, false);
            Require(thumb.IsVisibleInTree() && thumb.Texture == EmployeePortraitMods.Texture(person, roster.IndexOf(person)), "roster portrait");
        }
        _game.ShowEmployeeTalent(founder);
        var detail = Find<Panel>("EmployeeTalentWindow");
        Require(((TextureRect)detail.FindChild("EmployeePortrait", true, false)).Texture == EmployeePortraitMods.Texture(founder, 0), "detail portrait");
        _game.CloseAll();
        await Frames();
        Call(_game, "OpenOfficeBuilder");
        foreach (var seat in JsonNode.Parse(Rooms.SerializeFurniture()).AsArray().Where(n => n["EmployeeId"] != null))
        {
            var person = roster.Single(e => e.Id == (int)seat["EmployeeId"]);
            var tile = Find<Button>($"Tile_{seat["X"]}_{seat["Y"]}");
            Require(tile.Icon == EmployeePortraitMods.Texture(person, roster.IndexOf(person)) && tile.TooltipText.Contains(sample.Name), "occupied tile portrait");
        }
        Press(Find<Button>("ExitOfficeBuilder"));
        var oldPhoto = Directory.GetFiles(ProjectSettings.GlobalizePath("user://supporter_photos"), "*.png").Single();
        _game.UseOfficeExhibit("launch_night_B11");
        var save = _game.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.IsVisibleInTree() && (b.Text == "保存合影" || b.Text == Loc.Inline("Save photo")));
        Press(save);
        var newPhoto = Directory.GetFiles(Path.GetDirectoryName(oldPhoto), "*.png").Single(p => Path.GetFileName(p) != Path.GetFileName(oldPhoto));
        using var beforePhoto = Image.LoadFromFile(oldPhoto);
        using var afterPhoto = Image.LoadFromFile(newPhoto);
        Require(beforePhoto.GetSize() == afterPhoto.GetSize() && !beforePhoto.GetData().SequenceEqual(afterPhoto.GetData()), "photo uses mod portraits");
        _game.CloseAll();
        ModManager.SetEnabled(sample, false);
        ModManager.ApplyAll(_game);
        Require(EmployeePortraitMods.Texture(founder, 0) == SupporterCosmetics.Thumbnail(SupporterCosmetics.OutfitAt(0)), "disabled mod restores outfit");
        Pass("loose PNG Mod / both slots / override order / invalid inputs / roster, details and occupied tiles / disable");
    }
}
#endif
