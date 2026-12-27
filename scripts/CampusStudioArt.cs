using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private void ModernFloor(CampusRenderSnapshot s)
    {
        var original = _frame;
        bool timber = s.Facade == "wood";
        _frame = original * At(12, 0, -.15f);
        GlazedWall(12, timber);
        _frame = original * At(-.10f, 0, 7, 90);
        GlazedWall(7, timber);
        _frame = original;
        if (!s.Gallery) M07StudioInterior(s,timber);
    }

    private void GlazedWall(int bays, bool timber)
    {
        const float bay = 2;
        float length = bays * bay;
        string frame = timber ? "895e42" : Iron;
        Box(0, 1.49f, 0, length, 2.68f, .22f, frame);
        for (int i = 0; i < bays; i++) {
            float x = (i + .5f) * bay - length / 2;
            string glass = i % 3 == 0 ? "83aaa4" : "668e90";
            Piece(Form.Pane, x, 1.57f, .14f, 1.84f, 1.85f, .08f, glass);
            Box(x, .41f, .15f, 1.88f, .42f, .14f, timber ? "bc9568" : "c6c6af");
            Box(x, 2.13f, .20f, 1.87f, .055f, .09f, frame);
            // Three-bay rhythm: a pin-up wall and two daylit work bays.
            if(i%3==1 && !_snapshot.Gallery){
                Bevel(x,1.48f,.24f,1.64f,1.04f,.095f,timber?"77563f":"526b69");
                Box(x,1.48f,.30f,1.53f,.93f,.035f,timber?"bd9267":"8baba2");
                if(_lod>0){
                    Piece(Form.Block,x-.33f,1.55f,.337f,.63f,.45f,.025f,"ecdbac",0,0,4);
                    Box(x+.35f,1.57f,.34f,.49f,.36f,.028f,"657e81");
                    Box(x+.30f,1.28f,.34f,.56f,.09f,.028f,"bb7959");
                }
            }
            if(i%3==0 && !_snapshot.Gallery){
                if(timber){for(int fin=0;fin<4;fin++)Piece(Form.Block,x-.72f+fin*.31f,1.63f,.22f,.084f,2.09f,.22f,"ac7e50",18);}
                else {for(int slat=0;slat<3;slat++)Piece(Form.Block,x,2.16f+slat*.15f,.24f,1.87f,.073f,.23f,"a9b9ac",0,-15);}
            }
            if (i % 2 == 0) Box(x - .96f, 1.55f, .16f, .10f, 2.56f, .23f, timber ? Cedar : "697f79");
        }
        Box(0, .64f, .16f, length, .09f, .24f, timber ? Cedar : "98a99e");
        Box(0, 2.72f, .09f, length + .12f, .22f, .41f, frame);
        Box(0, 2.90f, .02f, length + .30f, .15f, .61f, timber ? "d2b68b" : Cream);
    }
}
