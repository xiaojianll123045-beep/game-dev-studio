using Godot;
using System;

internal partial class CampusView
{
    // Independent bits choose the building's massing, its bays and its service side.
    private static int M05Profile(CampusBlock b) => (b.Variant ^ (b.Variant >> 11)) % 6;
    private static string M05Metal(CampusBlock b) => M05Profile(b) switch {
        0 => "657f80", 1 => "916e52", 2 => "6a7963", 3 => "916658", 4 => "60737e", _ => "998864" };

    private void M05StreetBay(CampusBlock b,int floor,float w,float wh,int bays,bool dark)
    {
        float y=floor*1.87f, pitch=(w-.44f)/bays;
        bool arc=M05Wall(b) is "stone" or "brick" && b.Window is null or "casement";
        for(int j=0;j<bays;j++) {
            float x=(j-(bays-1)*.5f)*pitch;
            if(_snapshot.Night && !dark && (j+floor+b.Variant)%4!=0) {
                float width=pitch*(arc?.59f:.77f), height=arc?.74f:wh*.78f;
                Piece(Form.Pane,x,y+.90f,arc?.138f:.09f,width,height,.025f,(j+floor)%3==0?"b6ae85":"e3c391");
            }
            if(_lod!=2)continue;
            if(!arc){
                Box(x,y+.96f-wh*.51f,.13f,pitch*.88f,.085f,.23f,"c2baa2");
                Box(x,y+1.16f,.13f,pitch*.88f,.05f,.055f,Iron);
            }else{
                Box(x,y+1.61f,.13f,.14f,.20f,.17f,"d9c9aa");
                if(floor==0)Box(x,y+.32f,.09f,pitch*.68f,.075f,.15f,"a28a75");
            }
        }
    }

    private void M05StreetFront(CampusBlock b,float w,float d,float h,float door)
    {
        float z=d/2, eave=1.81f;
        string metal=M05Metal(b), accent=M05Accent(b);
        bool closed=b.QuietFloors.Length>0?b.QuietFloors[0]:_snapshot.Layoffs;
        // A framed transom and a projecting double-sided blade sign. No lettering.
        Box(door,1.49f,z+.61f,1.25f,.07f,.11f,metal);
        Box(door,.8f,z+.61f,.07f,1.48f,.08f,metal);
        float sign=door>0?-1:1;
        Box(door+sign*.95f,1.39f,z+.28f,.13f,.76f,.52f,metal);
        Box(door+sign*.95f,1.36f,z+.40f,.16f,.43f,.45f,accent);
        if(_lod==2){
            for(int s=-1;s<=1;s+=2) Box(door+s*.14f,.88f,z+.63f,.042f,.32f,.085f,"ccab76");
            Box(door,.12f,z+.29f,1.48f,.09f,.53f,"bdbaa7");
            if(!closed)Piece(Form.Pane,door,1.59f,z+.61f,1.15f,.13f,.044f,"a8afa0");
        }
        // Keep rainwater leaders against the wall, with an offset shoe at the plinth.
        if(_lod>0)for(int s=-1;s<=1;s+=2){
            float x=s*(w/2-.18f);
            Disc(x,h/2,z+.12f,.11f,h,.11f,metal);
            Box(x,.22f,z+.17f,.14f,.16f,.29f,metal);
            if(_lod==2)for(float y=eave;y<h;y+=3.74f)Box(x,y,z+.12f,.16f,.09f,.17f,Iron);
        }
    }

    private void M05RegionalFront(CampusBlock b,int floors,float w,float d,float upperW,float upperX,int step)
    {
        float h=floors*1.87f,z=d/2; string metal=M05Metal(b);
        switch(b.Region){
            case "EU":
                // Projecting masonry stair bay with keyed corners and a street-facing gable.
                float bx=upperX+upperW*.23f;
                Box(bx,h*.5f,z-.12f,1.79f,h,.61f,M05Skin(b));
                Piece(Form.Wedge,bx,h+.48f,z-.12f,.78f,1.02f,2.09f,"b58e73",90);
                for(int i=0;i<floors;i++) {
                    bool dark=M05Closed(b,i);
                    Piece(dark?Form.Block:Form.Pane,bx,i*1.87f+.94f,z+.20f,.94f,1.04f,.07f,M05Light(b,dark));
                    Box(bx,i*1.87f+.40f,z+.24f,1.18f,.13f,.27f,Cream);
                    if(_lod>0)Box(bx,i*1.87f+.97f,z+.25f,.07f,1.09f,.065f,metal);
                }
                break;
            case "EA":
                // Full-height service core and projecting sun balconies, stepping with the upper mass.
                float core=upperX-upperW*.33f;
                Bevel(core,h*.51f,z-.09f,.96f,h*1.02f,.79f,metal);
                for(int i=0;i<floors;i++){
                    float fx=i>=step?upperX:0,ww=i>=step?upperW:w;
                    Bevel(fx+ww*.16f,i*1.87f+.36f,z+.13f,ww*.51f,.18f,.78f,Cream);
                    Box(fx+ww*.16f,i*1.87f+.59f,z+.49f,ww*.50f,.36f,.10f,"809b91");
                    if(_lod>0)Box(core,i*1.87f+.95f,z+.33f,.45f,.64f,.08f,Iron);
                }
                break;
            case "EM":
                // Exterior concrete shear frame with a stacked diagonal stair visible through the bays.
                float stair=upperX+upperW*.23f, sw=upperW*.37f;
                for(int s=-1;s<=1;s+=2)Box(stair+s*sw/2,h*.5f,z+.23f,.26f,h,.49f,"c7b79d");
                for(int i=0;i<floors;i++){
                    int s=i%2==0?1:-1; float baseY=i*1.87f;
                    Beam(new(stair-s*sw/2,baseY+.29f,z+.27f),new(stair+s*sw/2,baseY+1.64f,z+.27f),.22f,.38f,"a07151");
                    Box(stair,baseY+1.78f,z+.26f,sw+.26f,.23f,.51f,"c7b79d");
                    if(_lod>0)Beam(new(stair-s*sw/2,baseY+.63f,z+.44f),new(stair+s*sw/2,baseY+1.98f,z+.44f),.055f,.06f,Iron);
                }
                break;
            case "AU":
                // Deep shaded verandah with slender timber posts and a screened western gable.
                for(int i=0;i<floors;i++){
                    float fx=i>=step?upperX:0,ww=i>=step?upperW:w;
                    Piece(Form.Block,fx,i*1.87f+1.58f,z+.18f,ww+.21f,.12f,.92f,"b8ab88",0,11);
                    for(int j=-1;j<=1;j++)Box(fx+j*ww*.43f,i*1.87f+.85f,z+.52f,.12f,1.57f,.13f,Cedar);
                }
                break;
            default:
                // Low campus podium, with a covered walk extending the entrance horizontally.
                float length=w*(.43f+.055f*M05Profile(b));
                float off=(b.Variant%2==0?1:-1)*(w-length)*.36f;
                Bevel(off,1.88f,z+.22f,length,.25f,.95f,metal);
                for(int s=-1;s<=1;s+=2)Box(off+s*(length*.48f),.89f,z+.58f,.15f,1.77f,.17f,"bcb59d");
                break;
        }
    }
    private bool M05Closed(CampusBlock b,int floor) => floor<b.QuietFloors.Length?b.QuietFloors[floor]:_snapshot.Layoffs;
    private string M05Light(CampusBlock b,bool dark) => dark?"344748":_snapshot.Night?"cbb994":M05Glass(b);
}
