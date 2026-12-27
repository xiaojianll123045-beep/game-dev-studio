using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // Re-skin only the awning already reserved by the plan. The working aisle beneath stays clear.
    private void M04Canopy(int n,CampusSurveyView v,Func<CampusPoint,double,Vector3> at)
    {
        if(v.Level.Storey!=0)return;
        var saved=_frame;
        foreach(var awning in v.Awnings){
            var ring=awning.Outline;if(ring.Length!=4)continue;
            double left=ring.Min(p=>p.X),right=ring.Max(p=>p.X),near=ring.Min(p=>p.Z),far=ring.Max(p=>p.Z);
            float w=(float)(right-left),d=(float)(far-near);if(w<3 || d<1)continue;
            CampusPoint center=new((left+right)/2,(near+far)/2);Vector3 p=at(center,Math.Min(v.Level.Height,2.8));
            _frame=saved*At(p.X,p.Y,p.Z,0,at(center,1).DistanceTo(at(center,0)));
            int bays=Math.Clamp((int)(w/4.8f),2,12);float pitch=w/bays;
            for(int j=0;j<bays;j++){
                float x=(j+.5f)*pitch-w*.5f;
                switch(n){
                    case 31: // Cascading reclaimed zinc sheets lead rain into a visible front gutter.
                        Piece(Form.Block,x,.34f,0,pitch-.04f,.13f,d*.98f,j%2==0?"718b7f":"647e73",0,-9);
                        Box(x,.21f,-d*.48f,pitch,.25f,.23f,Iron);
                        Box(x-pitch*.43f,.36f,0,.12f,.14f,d*.97f,"96a99b");
                        if(j%2==0)Beam(new(x-pitch*.43f,-.95f,-d*.46f),new(x-pitch*.43f,-.12f,.02f),.18f,.17f,Cedar);
                        break;
                    case 33: // Three deep ribs around each curved, sound-lined hood.
                        M04Vault(x,.13f,0,pitch-.06f,.81f,d*.92f,"9b7869");
                        for(int rib=-1;rib<=1;rib++)M04Vault(x,.14f,rib*d*.40f,pitch+.02f,.85f,.13f,"c4a28b");break;
                    case 35:
                        M04Solar(x,.51f,0,pitch*.93f,d*.86f);Box(x,-.07f,-d*.47f,pitch,.28f,.32f,Cedar);break;
                    case 36:
                        for(int k=0;k<4;k++)Piece(Form.Block,x,.29f,(k-1.5f)*d*.24f,pitch-.13f,.16f,d*.31f,"b49b72",0,20);break;
                    case 38:
                        Box(x,.17f,0,pitch-.14f,.30f,d*.95f,j%3==0?"ad795c":"708f8d");
                        Box(x,.35f,0,pitch*.83f,.11f,d*.79f,"adb6a5");break;
                    case 40:
                        Box(x,.18f,0,pitch,.24f,d*.94f,"7c9190");Box(x,.40f,-d*.40f,pitch,.26f,.29f,Brass);
                        if(j%2==0){Box(x,.57f,0,.31f,.21f,d*.96f,M04Steel);M04Hoist(x,-.15f,-d*.40f);}break;
                }
            }
        }
        _frame=saved;
    }
}
