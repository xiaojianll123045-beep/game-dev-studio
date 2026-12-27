using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // Local +Z always points out of the facade. Construction and survey use different plan transforms.
    private void M04SurveyEnvelope(int n, CampusSurveyView view, Func<CampusPoint,double,Vector3> at)
    {
        var floor=view.Level;
        double west=floor.Outline.Min(p=>p.X), east=floor.Outline.Max(p=>p.X);
        double north=floor.Outline.Min(p=>p.Z), south=floor.Outline.Max(p=>p.Z);
        float width=(float)(east-west), depth=(float)(south-north);
        double cx=(east+west)*.5, cz=(south+north)*.5;
        var saved=_frame;
        float scale=at(new(cx,cz),0).DistanceTo(at(new(cx,cz),1));
        int top=n switch {31 or 37=>0,32=>2,33 or 36=>1,34=>11,35=>width>36?2:width>30?1:0,38=>width>27?3:1,39=>33,40=>width>38?3:depth>25?2:0,_=>0};
        var stages=view.Stages.Length==3?view.Stages:GameManager.BuildRules.StageMonths;
        bool foundation=view.Work>stages[1]+stages[2],framing=view.Work>stages[2];
        for(int edge=0;edge<4;edge++){
            bool end=edge%2==1;
            var point=edge switch{0=>new CampusPoint(cx,south),1=>new(east,cz),2=>new(cx,north),_=>new(west,cz)};
            var origin=at(point,0);var frame=saved*At(origin.X,origin.Y,origin.Z,90*edge,scale);
            float span=end?depth:width;
            float bayTarget=n switch{31=>6.6f,32=>5.3f,33=>4.3f,34=>7.6f,35=>6.7f,36=>5.8f,37=>3.9f,38=>5.8f,39=>6.9f,_=>7.4f};
            int bays=Math.Max(2,(int)Math.Round(span/bayTarget));float pitch=span/bays;
            bool OnSide(CampusPoint p)=>end?Math.Abs(p.X-point.X)<.05:Math.Abs(p.Z-point.Z)<.05;
            float Along(CampusPoint p)=>(float)((end?p.Z-cz:p.X-cx)*(edge is 1 or 2?-1:1));
            var gaps=view.Doors.Where(o=>o.To==0 || o.Kind=="skybridge")
                .SelectMany(o=>(o.Far is {} far?new[]{o.At,far}:new[]{o.At}).Where(OnSide)
                    .Select(p=>(Center:Along(p),Clearance:Math.Max(1.2f,(float)o.Width/2+.12f)))).ToArray();
            var openings=gaps.Concat((floor.FittedWindows??[]).Where(w=>OnSide(w.At)).Select(w=>(Center:Along(w.At),Clearance:.72f))).ToArray();
            for(int j=0;j<bays;j++){
                float x=(j+.5f)*pitch-span/2;
                if(openings.Any(g=>Math.Abs(g.Center-x)<pitch*.5f+g.Clearance))continue;
                _frame=frame*At(x,0,0);
                if(framing)M04UnfinishedBay(n,pitch,foundation);
                else M04FacadeBay(n,pitch,j,edge,floor.Storey,floor.Storey==top);
            }
            _frame=frame;
            if(framing)continue;
            foreach(var opening in gaps){_frame=frame*At(opening.Center,0,0); M04Portal(n,floor.Storey,top);}
        }
        if(framing){_frame=saved;return;}
        var center=at(new(cx,cz),0);_frame=saved*At(center.X,center.Y,center.Z,0,scale);
        if(floor.Storey==top)M04RoofEdge(n,width,depth);
        M04FloorInlays(n,width,depth,floor.Storey);
        _frame=saved;
        M04RoomFinishes(n,view,at);
        M04Canopy(n,view,at);
        _frame=saved;
    }

    private void M04UnfinishedBay(int n,float bay,bool foundation)
    {
        bool timber=n is 31 or 32 or 35 or 36 or 38;
        float width=n is 33 or 40?.81f:.57f;
        float x=-bay*.5f+width*.5f;
        Bevel(x,.16f,.22f,width+.27f,.32f,.88f,"908777");
        if(foundation){for(int s=-1;s<=1;s+=2)Disc(x+s*width*.25f,.49f,.22f,.08f,.43f,.08f,Iron);return;}
        Box(x,1.28f,.22f,width*.66f,2.36f,.39f,timber?M04Pine:M04Steel);
        Beam(new(x,.52f,.22f),new(x+bay*.60f,2.33f,.22f),.16f,.18f,timber?Cedar:Iron);
        Box(0,2.45f,.22f,bay,.25f,.41f,n==40?Brass:timber?M04Pine:M04Steel);
    }

    private void M04FacadeBay(int n,float w,int bay,int edge,int storey,bool top)
    {
        bool end=edge%2!=0;
        float half=w*.5f;
        // The camera-facing walls retain a cutaway. Clerestories and services rise along the back edge.
        float h=edge==2?3.15f:edge==3?2.65f:1.95f;
        switch(n){
            case 31: // Reclaimed wooden loading gallery and a deep valley eave.
                Box(0,.30f,.08f,w-.15f,.56f,.38f,"877663");
                Box(-half+.18f,h*.5f,.48f,.32f,h,.32f,Cedar);
                Beam(new(-half+.18f,h-.95f,.48f),new(-half+.18f,h+.05f,1.5f),.23f,.23f,M04Pine);
                Piece(Form.Block,0,h+.28f,.44f,w-.06f,.20f,2.48f,"678579",0,-13);
                Box(0,h+.62f,1.62f,w,.23f,.20f,"465e57");
                if(edge==2 && bay%2==0){Box(0,h+.44f,-.42f,w*.58f,.49f,.59f,M04Steel);Piece(Form.Pane,0,h+.46f,-.08f,w*.52f,.34f,.06f,"a3c3b7");}
                if(_lod>0)Box(0,h-.18f,.56f,w,.18f,.29f,M04Pine);
                break;
            case 32: // Timber street arcade. Paired raking posts carry occupied-looking galleries.
                Box(0,.23f,.29f,w,.4f,.67f,"a38c70");
                for(int s=-1;s<=1;s+=2)Beam(new(s*(half-.28f),.32f,.38f),new(s*.36f,h,.38f),.31f,.38f,M04Pine);
                Box(0,h+.08f,.23f,w,.26f,.83f,Cedar);
                if(top){Piece(Form.Wedge,0,h+.83f,.12f,1.95f,1.38f,w, "98684f",90);}
                else{Box(0,h+.23f,.34f,w,.13f,1.25f,"c5a276");if(bay%2==0)M04Planter(0,.26f,.68f,w*.53f);}
                break;
            case 33: // Folded mineral baffles in alternating lengths around a massive acoustic plinth.
                Box(0,.36f,.18f,w,.66f,.54f,"826f68");
                Box(0,h*.54f,-.04f,w-.23f,h*.83f,.29f,"bba797");
                for(int k=-1;k<=1;k++){
                    float fin=h*(k==0?1.22f:.92f);Box(k*w*.295f,fin*.5f,.32f,.43f,fin,.8f,k==0?"9c614f":"bc8468",k==0?-25:25);
                }
                if(top){Box(0,h+.52f,.06f,w,.21f,1.15f,"807e72");if(bay%3==0)M04Vent(0,h+.68f,0,1.35f);}
                break;
            case 34: // Deep terracotta ribbon corners, lanterns and glass tower bays above podium.
                if(storey<4){Box(0,h*.53f,.04f,w,.91f*h,.17f,"5b7278");for(int k=0;k<3;k++)Box(0,.44f+k*h*.35f,.37f,w,.22f,k==2?1.22f:.71f,k==1?"ac6546":Cream);
                    if(_lod>0)Box(-half+.38f,h*.53f,.27f,.21f,h,.28f,M04Clay);}
                else {Piece(Form.Pane,0,h*.55f,0,w-.22f,h,.15f,"719ba5");for(int s=-1;s<=1;s+=2)Box(s*(half-.23f),h*.59f,.13f,.21f,h*1.17f,.39f,M04Steel);}
                if(top && bay%2==0)M04Vent(0,h+.16f,0,1.6f);
                break;
            case 35: // Glulam inverted forks support tilted PV collectors on the rim.
                Box(0,.37f,.13f,w,.62f,.58f,"938a74");
                Box(0,.73f,.55f,.31f,1.45f,.36f,Cedar);
                for(int s=-1;s<=1;s+=2)Beam(new(0,1.23f,.55f),new(s*w*.41f,h+.25f,.55f),.26f,.36f,M04Pine);
                Box(0,h+.28f,.45f,w,.22f,.62f,Cedar);
                if(top || (edge==2 && storey==0))M04Solar(0,h+.7f,.20f,w*.92f,2.34f);
                else if(edge%2==0)M04Planter(0,.27f,.58f,w*.67f);
                break;
            case 36: // Adjustable wooden screens, with a pause between independent shutter banks.
                Box(-half+.23f,h*.5f,.25f,.29f,h,.4f,Iron);
                for(int k=0;k<4;k++)Piece(Form.Block,0,.53f+k*(h-.35f)/3,.40f,w-.5f,.16f,.97f,k%2==0?"b68d5d":"c7a16e",0,bay%2==0?28:13);
                if(top){Piece(Form.Block,0,h+.51f,.18f,w,.19f,1.67f,"758b78",0,9);if(edge==2 && bay%2==0)M04Chimney(0,h+.52f,0);}
                break;
            case 37: // Sectional concrete panels with dark steel clamping shoes and aligned folded seams.
                Box(-half+.20f,h*.50f,.13f,.29f,h,.37f,M04Steel);
                Box(0,.32f,.12f,w-.38f,.61f,.32f,"aab1a8");
                if(!end){Piece(Form.Wedge,0,h+.48f,.05f,1.94f,.96f,w-.03f,"93a6a7",90);Box(0,h+.98f,.05f,.15f,.10f,1.96f,M04Steel);}
                else Piece(Form.Block,0,h+.15f,.08f,w,.2f,1.15f,M04Steel,0,6);
                if(_lod>0)Box(-half+.2f,.36f,.34f,.43f,.41f,.20f,Brass);
                break;
            case 38: // Interchangeable pods with four conspicuous corner castings and an offset service spine.
                float offset=bay%2==0?.35f:0;string trim=bay%3==0?M04Clay:"60878a";
                Box(0,h*.55f,offset,w-.23f,h*.85f,.30f,"ab9b81");Piece(Form.Pane,0,h*.59f,offset+.18f,w*.69f,h*.57f,.08f,"91aaa8");
                for(int s=-1;s<=1;s+=2){Box(s*(half-.26f),h*.52f,offset+.27f,.26f,h,.4f,trim);Box(s*(half-.26f),h+.08f,offset+.28f,.48f,.32f,.56f,Iron);}
                Box(0,h+.11f,offset,w-.15f,.28f,1.08f,trim);
                if(top && bay%2==0)Piece(Form.Wedge,0,h+.55f,offset,w*.70f,.7f,1.35f,"a5b9b1");
                break;
            case 39: // The tran­sfer floor reads as a warm double-height loggia between cold curtain walls.
                bool lobby=storey is 0 or 16 or 23;float postH=lobby?h*1.32f:h;
                Piece(Form.Pane,0,postH*.50f,.02f,w-.18f,postH,.14f,"658893");
                Box(-half+.20f,postH*.50f,.18f,.30f,postH,.45f,Cream);
                if(lobby){Beam(new(-half+.3f,.12f,.27f),new(-.21f,postH,.27f),.28f,.46f,"b69a69");Box(0,postH+.12f,.28f,w,.28f,1.26f,Brass);}
                else Box(0,postH,.12f,w,.16f,.47f,M04Steel);
                if(top && bay%2==0)Box(-half+.20f,postH+.64f,.18f,.30f,1.36f,.45f,Cream);
                break;
            case 40: // Paired gantry rails and visible bolsters carry the hoist over the edge of the test bay.
                Box(-half+.34f,h*.56f,.37f,.45f,h*1.12f,.54f,M04Steel);
                Beam(new(-half+.34f,h-.65f,.37f),new(-half+1.24f,h+.15f,.37f),.23f,.33f,M04Steel);
                Box(0,h+.24f,.36f,w,.34f,.55f,"c69048");
                Box(-half+.34f,.24f,.37f,.79f,.42f,.85f,"7f8275");
                if(top || edge==2 && bay%2==0){Box(0,h+.42f,.34f,w,.12f,.76f,Iron);M04Hoist(w*.18f,h+.09f,.39f);}
                break;
        }
    }
}
