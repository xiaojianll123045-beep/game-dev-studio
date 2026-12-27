using Godot;

internal partial class CampusView
{
    // Roll-out drawers, open bins and rack-mounted trays have different front sections.
    private void M06Storage(string kind)
    {
        const string enamel="8c9d91", recess="374c4c";
        if(kind=="bookshelf") {
            Box(0,.78f,-.20f,.88f,1.52f,.06f,Cedar);
            foreach(int s in new[]{-1,1}) Box(s*.43f,.8f,0,.07f,1.57f,.48f,Cedar);
            string[] jackets=["81594c","a69c79","647f85","bb8553","849980"];
            for(int j=0;j<4;j++) {
                float y=.12f+j*.37f; Box(0,y,0,.84f,.065f,.47f,"b48b64");
                for(int i=0;i<(_lod==2?5:2);i++) {
                    float bookHeight=.20f+.04f*((i+j)%3); Piece(Form.Block,-.32f+i*.117f,y+bookHeight/2+.035f,.03f,.10f,bookHeight,.28f,jackets[(i+j)%5],0,0,i==4?-12:0);
                }
            }return;
        }
        bool rack=kind is "build_rack" or "network";
        float h=kind switch {"parts_cabinet"=>.88f,"cabinet"=>1.13f,"build_rack"=>1.36f,_=>1.72f};
        float w=kind=="locker"?.50f:.83f;
        Bevel(0,h/2,0,w,h,.49f,rack?recess:enamel);
        if(kind=="locker") {
            Box(0,h*.5f,.253f,w*.88f,h*.92f,.025f,"739095"); Box(-.14f,.83f,.28f,.037f,.15f,.045f,Iron);
            for(int i=0;i<3;i++) Box(0,1.42f+i*.055f,.274f,.26f,.023f,.015f,recess);return;
        }
        int rows=kind switch {"cabinet"=>3,"network"=>6,_=>4}; int cols=kind=="parts_cabinet"?4:1;
        for(int j=0;j<rows;j++) for(int i=0;i<cols;i++) {
            float cell=(w-.09f)/cols,x=(i+.5f-cols/2f)*cell,y=(j+.56f)*h/rows;
            float dh=h/rows*.77f;
            Box(x,y,.25f,cell-.013f,dh,.045f,kind switch {"parts_cabinet"=> (i+j)%3==0?"b88858":"819c92","network"=>"657c78","build_rack"=>"495857",_=>"a4b2a3"});
            if(kind=="build_rack") {for(int s=-1;s<=1;s+=2) Piece(Form.Column,s*.18f,y,.282f,.17f,.018f,.17f,"84928b",0,90);}
            else if(kind=="network" && _lod>0){for(int port=0;port<5;port++)Box(-.27f+port*.10f,y,.28f,.068f,.043f,.017f,recess);Box(.28f,y,.28f,.04f,.034f,.02f,"c8cb82");}
            else Box(x,y+dh*.19f,.282f,cell*.32f,.029f,.035f,kind=="parts_cabinet"?Cream:Iron);
        }
    }

    private void M06Machine(string kind)
    {
        const string blue="638381", dark="405353", sand="d0cbb6";
        switch(kind) {
        case "generator":
            Box(0,.09f,0,.82f,.13f,.56f,dark);
            Piece(Form.Column,-.18f,.32f,0,.35f,.32f,.35f,blue,0,0,90);
            Bevel(.15f,.32f,0,.39f,.34f,.38f,"8d735c");
            Bevel(.04f,.59f,0,.61f,.17f,.44f,"c09851");
            foreach(int s in new[]{-1,1}) {Box(s*.38f,.36f,0,.045f,.57f,.048f,dark);Box(0,.66f,s*.24f,.78f,.044f,.044f,dark);}break;
        case "ups":
            Bevel(0,.39f,0,.43f,.74f,.54f,dark);Box(0,.58f,.273f,.28f,.11f,.02f,"81a89b");
            for(int i=0;i<5;i++)Box(0,.13f+i*.053f,.273f,.32f,.022f,.019f,"81938d");break;
        case "exhaust":
            Box(0,.33f,-.04f,.64f,.64f,.24f,blue); Piece(Form.Column,0,.33f,.11f,.57f,.12f,.57f,dark,0,90);
            for(int i=0;i<5;i++){float deg=i*72,rad=Mathf.DegToRad(deg);Piece(Form.Bevel,.14f*Mathf.Sin(rad),.33f+.14f*Mathf.Cos(rad),.18f,.13f,.23f,.04f,"a6b3a7",0,0,-deg-24);}Piece(Form.Column,0,.33f,.21f,.12f,.05f,.12f,Brass,0,90);break;
        case "filter":
            Box(0,.34f,-.04f,.67f,.64f,.32f,blue);
            for(int i=0;i<8;i++) Piece(Form.Block,-.256f+i*.073f,.34f,.14f,.074f,.52f,.045f,i%2==0?sand:"adab94",i%2==0?25:-25);break;
        case "recovery":
            Bevel(0,.28f,0,.77f,.51f,.52f,blue);
            foreach(int s in new[]{-1,1}){Disc(s*.20f,.58f,0,.24f,.18f,.24f,sand); Disc(s*.20f,.675f,0,.17f,.013f,.17f,dark);} Box(0,.28f,.265f,.033f,.40f,.03f,Brass);break;
        case "printer":
            Bevel(0,.21f,0,.63f,.35f,.47f,sand);Box(0,.39f,-.055f,.48f,.034f,.32f,dark);Box(0,.414f,-.03f,.33f,.016f,.23f,"e0dcca");Box(0,.20f,.24f,.43f,.065f,.025f,dark);break;
        case "copier":
            Bevel(0,.35f,0,.65f,.65f,.51f,"a7b2a7");for(int i=0;i<2;i++) Box(0,.15f+i*.19f,.26f,.41f,.033f,.02f,dark);
            Box(-.21f,.72f,-.04f,.16f,.18f,.37f,dark);Bevel(0,.85f,0,.66f,.12f,.51f,sand);Bevel(-.06f,.953f,-.035f,.45f,.10f,.32f,sand);Piece(Form.DisplayGlass,.22f,.92f,.14f,.15f,.035f,.12f,blue,0,-14);break;
        case "fax":
            Bevel(0,.15f,0,.54f,.26f,.46f,sand);Piece(Form.Block,.05f,.34f,-.13f,.32f,.32f,.035f,"e1dbc4",0,-17);
            Bevel(-.19f,.29f,0,.10f,.08f,.35f,dark);foreach(int s in new[]{-1,1})Bevel(-.19f,.29f,s*.15f,.15f,.11f,.09f,dark);
            for(int i=0;i<3;i++)Box(.055f,.289f,.055f*i,.19f,.02f,.03f,blue);break;
        }
    }
}
