using Godot;
using System;
using System.Collections.Generic;

internal partial class CampusView
{
    internal static readonly Dictionary<string, Action<OfficeFurnitureModels>> M10Recipes = new(StringComparer.Ordinal) {
        ["staff_workstation"] = m => m.Workstation(),
        ["team_mailbox"] = m => m.Mailbox(),
        ["snack_cart"] = m => m.SnackCart(),
        ["jukebox"] = m => m.Jukebox(),
        ["claw_machine"] = m => m.ClawMachine(),
        ["water_cooler"] = m => m.WaterCooler(),
        ["tea_stand"] = m => m.TeaStand(),
        ["lounge_chair"] = m => m.Armchair(),
        ["espresso_bar"] = m => m.EspressoBar(),
        ["parts_drawers"] = m => m.PartsDrawers(),
        ["debug_terminal"] = m => m.DebugTerminal(),
        ["build_rack"] = m => m.BuildRack(),
        ["test_bench"] = m => m.TestBench(),
        ["pigment_cart"] = m => m.PigmentCart(),
        ["studio_easel"] = m => m.Easel(),
        ["light_table"] = m => m.LightTable(),
        ["pen_display"] = m => m.PenDisplay(),
        ["mic_stand"] = m => m.Microphone(),
        ["monitor_speaker"] = m => m.MonitorSpeaker(),
        ["synth_keys"] = m => m.Synthesizer(),
        ["tape_deck"] = m => m.TapeDeck(),
        ["token_table"] = m => m.TokenTable(),
        ["pin_board"] = m => m.PinBoard(),
        ["map_table"] = m => m.MapTable(),
        ["prototype_press"] = m => m.ProofingPress(),
        ["archive_shelf"] = m => m.ArchiveShelf(),
        ["microscope"] = m => m.Microscope(),
        ["sample_carousel"] = m => m.SampleCarousel(),
        ["compute_cluster"] = m => m.ComputeCluster(),
        ["reading_stand"] = m => m.Lectern(),
        ["orrery"] = m => m.Orrery(),
        ["arcade_cabinet"] = m => m.Arcade(),
        ["film_projector"] = m => m.FilmProjector(),
        ["cactus"] = m => m.Cactus(),
        ["bamboo"] = m => m.Bamboo(),
        ["bonsai"] = m => m.Bonsai(),
        ["aloe"] = m => m.Aloe(),
        ["sunflower"] = m => m.Sunflower(),
        ["mushroom_log"] = m => m.MushroomLog(),
        ["topiary"] = m => m.Topiary(),
        ["reed_bowl"] = m => m.ReedBowl(),
        ["cone_lamp"] = m => m.ConeLamp(),
        ["paper_lantern"] = m => m.PaperLantern(),
        ["tripod_lamp"] = m => m.TripodLamp(),
        ["beacon_lamp"] = m => m.Beacon(),
        ["striped_mat"] = m => m.StripedMat(),
        ["checker_mat"] = m => m.CheckerMat(),
        ["round_rug"] = m => m.RoundRug(),
        ["fringe_runner"] = m => m.FringeRunner(),
        ["studio_cup"] = m => m.Trophy(),
        ["pixel_heart"] = m => m.PixelHeart(),
        ["model_rocket"] = m => m.Rocket(),
        ["desk_globe"] = m => m.Globe(),
        ["paper_boat"] = m => m.PaperBoat(),
        ["cat_figure"] = m => m.CatFigure(),
        ["mountain_diorama"] = m => m.MountainDiorama(),
        ["film_slate"] = m => m.FilmSlate(),
        ["milk_crate"] = m => m.Crate(),
        ["suitcase_stack"] = m => m.Suitcases(),
        ["umbrella_rack"] = m => m.UmbrellaStand(),
        ["coat_tree"] = m => m.CoatTree(),
        ["record_bin"] = m => m.RecordBin(),
        ["parcel_stack"] = m => m.Parcels(),
        ["step_stool"] = m => m.StepStool(),
        ["folding_screen"] = m => m.FoldingScreen(),
    };

    // One mesh per solid pigment lets the campus palette shade and dim every surface.
    // Cache only the list of pigments here. Custom owns the actual reusable meshes.
    private readonly Dictionary<string, string[]> M10Pigments = new();

    private bool M10CatalogPiece(string id)
    {
        if (!M10Recipes.TryGetValue(id, out var draw)) return false;
        string meshId = _lod==0 ? id+".far" : id;
        if (!M10Pigments.TryGetValue(meshId, out var colors)) {
            var surfaces = new Dictionary<string, SurfaceTool>();
            draw(new OfficeFurnitureModels((a,b,c,normal,color) => {
                var pigment = color.ToHtml(false);
                if (!surfaces.TryGetValue(pigment, out var surface)) {
                    surfaces[pigment] = surface = new SurfaceTool();
                    surface.Begin(Mesh.PrimitiveType.Triangles);
                }
                surface.SetNormal(normal);
                surface.AddVertex(a * .01f); surface.AddVertex(c * .01f); surface.AddVertex(b * .01f);
            }, _lod==0));
            colors = new string[surfaces.Count]; surfaces.Keys.CopyTo(colors, 0);
            foreach (var (pigment, surface) in surfaces) {
                using (surface) {
                    surface.Index();
                    M10PlacePigment(meshId, pigment, () => surface.Commit());
                }
            }
            M10Pigments.Add(meshId, colors);
        } else foreach (var pigment in colors) M10PlacePigment(meshId, pigment, null);
        return true;
    }

    private void M10PlacePigment(string id, string pigment, Func<Mesh> bake)
    {
        // Display pieces have their own bases. Bring their silhouettes up to shelf height.
        Custom("m10." + id + "." + pigment, bake, 0,.17f,0, 1.18f,1.26f,1.18f,pigment);
    }
}
