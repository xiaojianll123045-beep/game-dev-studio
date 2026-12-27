using Godot;

// Small isometric material samples share the survey palette with the viewport.
internal partial class CampusCatalogIcon : Control
{
    internal string Kind, Model;
    internal int Variant;
    public override void _Draw(){
        Vector2 P(float x,float y,float z)=>new(Size.X/2+(x-z)*.86f,Size.Y*.78f+(x+z)*.33f-y);
        void Box(float x,float z,float w,float d,float h,Color c,float bottom=0){
            Vector2 a=P(x,h+bottom,z),b=P(x+w,h+bottom,z),e=P(x+w,h+bottom,z+d),f=P(x,h+bottom,z+d);
            DrawColoredPolygon([a,b,e,f],c.Lightened(.18f));
            DrawColoredPolygon([b,P(x+w,bottom,z),P(x+w,bottom,z+d),e],c.Darkened(.28f));
            DrawColoredPolygon([f,e,P(x+w,bottom,z+d),P(x,bottom,z+d)],c);
        }
        Color wood=new("bb9067"), green=new("739585"), glass=new("8bc5c2");
        if(Kind=="room"||Kind=="select"){Box(-12,-9,24,18,2,wood);Box(-12,-9,24,2,10,green);Box(-12,-9,2,18,10,green);if(Kind=="room")Box(0,-3,6+Variant%4,6,5,wood);}
        else if(Kind=="wall"){Color[] materials=[wood,new("ac7256"),new("a9a291"),new("8c948f"),glass,new("bcbbae")];Box(-14,-2,28,4,17,materials[Variant%6]);if(Variant==1||Variant==2)for(int i=1;i<3;i++)Box(-14,2,28,.3f,.7f,new("ded3b9"),5*i);}
        else if(Kind=="window"||Kind=="door"){bool pane=Kind=="window";int w=pane?24:16+Variant%2*5;int h=pane?15+2*Variant:23;Box(-w/2,-1,w,3,h,wood);Box(1-w/2,2,w-2,1,h-3,pane||Model=="glass_door"?glass:green,1);if(pane||Variant%2==1)Box(0,3,1,1,h-1,wood);else Box(w/2-4,3,2,1,2,new("e7cc8a"),9);}
        else if(Model=="extinguisher"){Box(-4,-3,8,6,16,new("bd6750"));Box(-2,-2,4,4,4,green,16);Box(-3,-1,8,2,2,wood,20);}
        else {int w=Model=="fluorescent"?24:12;Box(-w/2,-4,w,8,4,green,12);Box(1-w/2,-3,w-2,6,Variant%3+5,new("e6cc91"),6);}
    }
}
