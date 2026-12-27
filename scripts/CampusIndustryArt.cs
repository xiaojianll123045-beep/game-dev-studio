using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private void IndustrialLandmarks(CampusRenderSnapshot s)
    {
        if (s.Fab) WaferPlant(s);
        if (s.Plant.Packaging > 0) PackagingPlant(s.Plant.Packaging);
        if(s.Chip){
            _frame=At(12,0,-8);Bevel(0,1.45f,0,8.75f,3.3f,5.9f,"486e73");
            Bevel(0,3.19f,0,8.9f,.27f,6.15f,Cream);Bevel(-.6f,3.76f,-.2f,5.7f,1.16f,3.65f,"91ada5");
            for(int i=0;i<8;i++)Piece(Form.Block,-3.4f+i*.91f,1.52f,3.09f,.20f,2.62f,.62f,"bbac87",-14);
            Box(2.84f,3.27f,1.87f,1.43f,.25f,1.37f,Iron);Disc(2.84f,3.60f,1.87f,.55f,.47f,.55f,s.Alert ? (s.Plant.RedAlert ? "e45f4a" : "e99c42") : "789682");
            M08Lab(s);
            _frame=Transform3D.Identity;Hit(12,2,-8,9,4.5f,6.3f,"chip");
        }
        if (s.Cloud) CloudPlant(s);
        if(s.Heritage){_frame=At(-9,0,10);Bevel(0,.20f,0,5.7f,.75f,4.63f,Cream);Box(0,1.37f,0,3.48f,1.75f,2.6f,Cedar);
            for(int i=-1;i<=1;i+=2){Piece(Form.Block,i*.93f,2.64f,0,2.2f,.16f,3.14f,"46615e",0,0,-i*27);for(int j=-1;j<=1;j+=2)Box(i*2.47f,1.9f,j*1.9f,.14f,2.95f,.14f,Iron);}
            M08Archive();Box(0,.75f,1.98f,4.94f,.085f,.10f,Brass);
            _frame=Transform3D.Identity;Hit(-9,1.7f,10,5.7f,3.7f,4.7f,"archive");}
    }
    private int WaferBays(CampusRenderSnapshot s) => Math.Clamp(1 + s.Plant.Shells + (int)Math.Log2(1 + s.Plant.Capacity / 180.0), 1, 4);
    private void WaferPlant(CampusRenderSnapshot s)
    {
        int bays = WaferBays(s), tier = Math.Clamp(s.Plant.WaferTier, 0, 2);
        float depth = 3.4f + bays * .92f, roof = 2.55f + tier * .52f;
        _frame = At(-9, 0, -6);
        M08FabCampus(tier,depth,bays,s.Climate.Snow);
        Box(0, -.33f, depth / 2 + 1, 11.4f, .18f, 1.6f, "697673");
        _frame = Transform3D.Identity;
        Hit(-9, roof / 2, -6, 9, roof + .5f, depth + .2f, "fab");
    }

    private void PackagingPlant(int count)
    {
        _frame = At(-9, 0, 2);
        int bays = Math.Min(count, 3);
        float width = 4 + bays * 1.25f;
        M08DispatchHall(width,bays);
        _frame = Transform3D.Identity;
        Hit(-9, 1.35f, 2, width, 3.4f, 3.6f, "fab");
    }

    private void CloudPlant(CampusRenderSnapshot s)
    {
        int halls = Math.Min(s.Plant.CloudHalls, 4);
        const float z = 9;
        for (int i = 0; i < halls; i++) {
            float x = 30 + i * 4.5f;
            _frame = At(x, 0, z);
            M08UtilityHall(i,s.Year,s.Climate.Snow);
            Hit(x, 1.5f, z, 4.25f, 4.05f, 7.45f, "cloud");
        }
        if (s.Plant.GridBlocked) {
            float x = 30 + halls * 4.5f;
            _frame = At(x, 0, z);
            Box(0, -.10f, 0, 4.1f, .42f, 7.15f, "737a76");
            for (int side = -1; side <= 1; side += 2) {
                float dx = side * 1.85f;
                for (int k = -1; k <= 1; k++) Box(dx, 1.5f, k * 3.35f, .14f, 3.23f, .14f, Iron);
                Box(dx, 2.96f, 0, .15f, .16f, 6.9f, "859089");
                Beam(new(dx, .12f, -3.35f), new(dx, 2.91f, 0), .11f, .11f, Iron);
                Beam(new(dx, 2.91f, 0), new(dx, .12f, 3.35f), .11f, .11f, Iron);
                Box(0, 2.96f, side * 3.35f, 3.82f, .16f, .14f, Iron);
            }
            M08Grid();
            M08Switchyard();
            Hit(x, 1.4f, z, 4.2f, 3.7f, 7.3f, "cloud");
        }
        _frame = At(26, 0, 11);
        Bevel(0, .42f, 0, 2.68f, 1.21f, 3.32f, "7d9088");
        for (int i = -1; i <= 1; i++) {
            Disc(i * .76f, 1.47f, 0, .20f, .91f, .20f, Iron);
            for (int j = 0; j < 3; j++) Disc(i * .76f, 1.29f + j * .23f, 0, .39f, .12f, .39f, Cream);
        }
        M08Transformer();
        Box(0, 1.98f, 0, 2.27f, .09f, .08f, Brass);
        _frame = Transform3D.Identity;
        Hit(26, .95f, 11, 2.8f, 2.4f, 3.5f, "cloud");
    }
}
