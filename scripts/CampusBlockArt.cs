using Godot;
using System;

internal partial class CampusView
{
    private void BlockBuilding(CampusBlock block,int index,bool quiet)
    {
        float x=29+index%5*10,z=-3-index/5*9;_frame=At(x,0,z);
        if(PresetExterior(block)){_frame=Transform3D.Identity;return;}
        block=M05ResolveOwner(block);
        int floors=Math.Clamp(block.Floors,1,20);
        if(block.Year>=2010){CourtyardTower(floors,block.Year>=2020,block);_frame=Transform3D.Identity;return;}
        var origin=_frame;
        string skin=M05Skin(block),wall=M05Wall(block),accent=M05Accent(block);
        bool frame=block.Region=="EM", arches=wall is "brick" or "stone" && block.Window is null or "casement";
        float baseW=block.Region=="EA"?6.92f:7.88f, d=block.Region=="NA"?5.35f:5.62f;
        int profile=M05Profile(block);
        int bays=(block.Region=="EU"?4:3)+profile%3;
        float inset=.75f+.31f*profile;
        float shift=(profile%2==0?-1:1)*inset*.43f;
        int setback=block.Structure switch {"terrace"=>Math.Max(1,floors/2),"podium"=>2,"tower"=>1,"garage"=>floors,_=>block.Year>=2000?Math.Max(1,floors-1-profile%3):floors};
        float topW=baseW; Bevel(0,-.20f,0,8.8f,.47f,6.85f,"7f8e82");
        for(int i=0;i<floors;i++) {
            var tier=origin*At(i>=setback?shift:0,0,0);
            _frame=tier;
            float y=i*1.87f,w=topW=baseW-(i>=setback?inset:0),wh=M05WindowHeight(block);
            bool dark=i<block.QuietFloors.Length?block.QuietFloors[i]:quiet;
            Form pane=dark?Form.Block:Form.Pane; string glass=dark?"344748":M05Glass(block);
            Bevel(0,y+.93f,0,w,1.86f,d,skin);
            Bevel(0,y+1.81f,0,w+.22f,frame?.24f:.14f,d+.22f,arches?"c3a486":Cream);
            for(int side=-1;side<=1;side+=2) {
                _frame=tier*At(0,0,side*d/2,side>0?0:180);
                float pitch=(w-.44f)/bays;
                if(arches && _lod>0) for(int j=0;j<bays;j++) {
                    float bx=(j-(bays-1)*.5f)*pitch;
                    Custom("m05.arch",M05ArchMesh,bx,y+1, .02f,pitch*.81f,1.32f,.14f,"c6a587");
                    Custom("m05.arch",M05ArchMesh,bx,y+.96f,.10f,pitch*.67f,1.13f,.06f,glass);
                    Box(bx,y+.91f,.15f,.055f,.97f,.054f,Iron); Box(bx,y+1.09f,.15f,pitch*.66f,.055f,.054f,Iron);
                    Box(bx,y+.40f,.12f,pitch*.86f,.12f,.28f,"d2bba0");
                } else {
                    Piece(pane,0,y+.96f,.025f,w-.39f,wh,.09f,glass);
                    for(int j=1;j<bays;j++)Box((j-bays*.5f)*pitch,y+.97f,.09f,frame?.32f:arches?.29f:.095f,wh+.11f,frame?.32f:.19f,frame?skin:arches?skin:Iron);
                    if(_lod>0 && (block.Region is "NA" or "AU" || wall=="timber")) Box(0,y+1.49f,.13f,w-.25f,.09f,.34f,wall=="timber"?Cedar:Cream);
                }
                M05StreetBay(block,i,w,wh,bays,dark);
                _frame=tier;
                Piece(pane,side*(w/2+.02f),y+.97f,0,.095f,wh,d-.59f,glass);
                if(_lod>0)for(int j=-1;j<=1;j++)Box(side*(w/2+.08f),y+.98f,j*d*.27f,.17f,wh+.08f,arches?.29f:.13f,skin);
            }
            if(block.Region=="NA")M05OfficeBay(block,i,w,d);
            if(i==0 && block.Structure=="garage") for(int j=0;j<4;j++)Box(-w*.24f,.48f+j*.21f,d/2+.18f,2.05f,.14f,.12f,Iron);
        }
        float roofY=floors*1.87f;
        M05Roof(block,roofY,topW,d);
        M05RoofSignature(block,roofY,topW,d);
        if(block.Structure=="atrium_void" && M05RoofKind(block)=="flat")Piece(Form.Wedge,0,floors*1.87f+.49f,1.47f,topW*.52f,.56f,.91f,"89aaa3");
        _frame=origin;
        float door=(profile-2.5f)*.81f;
        M05RegionalFront(block,floors,baseW,d,topW,floors>setback?shift:0,setback);
        M05StreetFront(block,baseW,d,Math.Min(floors,setback)*1.87f,door);
        Box(door,.84f,d/2+.30f,1.36f,1.66f,.46f,Iron);
        for(int s=-1;s<=1;s+=2)Box(door+s*.30f,.84f,d/2+.56f,.53f,1.44f,.07f,M05Glass(block));
        Bevel(door,1.75f,d/2+.38f,block.Region=="NA"?3.23f:2.19f,.18f,.94f,accent);
        if(frame || block.Division=="Cloud") {
            float finX=door<=0?baseW*.32f:-baseW*.32f;
            for(int j=-1;j<=1;j++)Box(finX+j*.21f,Math.Min(floors,setback)*.935f,d/2+.19f,.10f,Math.Min(floors,setback)*1.87f,.35f,accent);
        }
        _frame=Transform3D.Identity;
    }

    private void Passage(CampusPassage link)
    {
        var blocks=_snapshot.Blocks;
        if((uint)link.From>=blocks.Length || (uint)link.To>=blocks.Length || link.From==link.To)return;
        Vector2 Position(int i)=>new(29+i%5*10,-3-i/5*9);
        Vector2 a=Position(link.From),b=Position(link.To),direction=(b-a).Normalized();
        // Intersect the link with the podium footprint, not the wider foundation slab.
        float Exit(CampusBlock raw,Vector2 ray) {
            var owner=M05ResolveOwner(raw);
            int n=raw.PresetId is {Length:4} id && int.TryParse(id.AsSpan(2),out int value)?value:0;
            if(n==0 && owner.Year>=2010)return owner.Region=="EA"?3.345f:3.54f;
            if(n==23)return 1/Mathf.Sqrt(ray.X*ray.X/16+ray.Y*ray.Y/10.24f);
            float w=n switch {1=>6.4f,2=>5.5f,3=>5.8f,7=>7.2f,>=1 and <=10=>8,
                11=>6,14=>5.9f,17=>4.9f,19=>6.3f,>=11 and <=20=>7.85f,
                22 or 26=>7.8f,24=>8,25=>7.7f,27=>7.95f,28=>7.65f,29=>7.1f,30=>7.05f,
                31=>7.55f,36=>6.85f,39=>6.4f,>=31 and <=40=>7.8f,_=>owner.Region=="EA"?6.92f:7.88f};
            float d=n switch {2 or 3=>5.9f,>=1 and <=10=>5.35f,18=>4.35f,>=11 and <=20=>5.55f,
                22=>5.95f,24=>5.8f,26=>4.85f,29=>5.35f,30=>5.7f,>=21 and <=30=>5.5f,
                31 or 36=>4.7f,>=31 and <=40=>5.65f,_=>owner.Region=="NA"?5.35f:5.62f};
            float x=w/2-(n==30?.42f*Math.Sign(ray.X):0),z=d/2-(n==26?.38f*Math.Sign(ray.Y):0);
            return Math.Min(x/Math.Max(.0001f,Math.Abs(ray.X)),z/Math.Max(.0001f,Math.Abs(ray.Y)));
        }
        a+=direction*Exit(blocks[link.From],direction);
        b-=direction*Exit(blocks[link.To],-direction);
        Vector2 delta=b-a,mid=(a+b)*.5f;
        if(delta.Dot(direction)<.15f)return;
        _frame=At(mid.X,0,mid.Y,-Mathf.RadToDeg(delta.Angle()));
        float len=delta.Length(); Box(0,1.64f,0,len,.22f,1.62f,Iron);
        for(int end=-1;end<=1;end+=2) {
            var block=M05ResolveOwner(blocks[end<0?link.From:link.To]); string wall=M05Wall(block),skin=M05Skin(block);
            bool masonry=wall is "brick" or "stone" or "block";
            float x=end*len/4; Box(x,2.91f,0,len/2,.16f,1.67f,masonry?"b09a80":Cream);
            if(M05RoofKind(block)=="pitched") Piece(Form.Wedge,x,3.14f,0,len/2,.33f,1.70f,"a06951");
            int spans=Math.Max(1,(int)Math.Ceiling(len/3)); float bay=len/(2*spans);
            for(int s=-1;s<=1;s+=2) {
                Box(x,masonry?1.99f:1.83f,s*.73f,len/2,masonry?.56f:.24f,.17f,skin);
                Piece(Form.Pane,x,2.42f,s*.71f,len/2,masonry?.78f:.98f,.08f,M05Glass(block));
                for(int j=0;j<spans;j++) {
                    float start=end*j*bay,finish=start+end*bay;
                    Box(start+end*.07f,2.29f,s*.77f,masonry?.26f:.13f,1.12f,.17f,wall=="timber"?Cedar:skin);
                    if(!masonry && wall!="curtain" && _lod>0) Beam(new(start,1.86f,s*.78f),new(finish,2.82f,s*.78f),.095f,.10f,M05Accent(block));
                }
            }
        }
        // Daylit expansion bay masks the joint between different roof pitches.
        var left=blocks[link.From]; var right=blocks[link.To];
        float joint=M05Wall(left)==M05Wall(right)?.49f:.82f;
        Box(0,1.69f,0,joint+.16f,.26f,1.74f,"85908a");
        for(int side=-1;side<=1;side+=2){
            Box(0,2.31f,side*.80f,joint,1.03f,.10f,Iron);
            Piece(Form.Pane,0,2.36f,side*.87f,joint-.14f,.73f,.06f,_snapshot.Night?"d6bc95":"91aca7");
            Box(0,2.03f,side*.91f,joint+.15f,.10f,.13f,Cream);
            for(int end=-1;end<=1;end+=2){
                Box(end*joint*.49f,2.34f,side*.86f,.10f,1.31f,.16f,"a88c67");
                if(_lod>0 && len>2.36f)Box(end*.82f,2.09f,side*.81f,.71f,.075f,.12f,Iron);
            }
        }
        Box(0,3.01f,0,joint+.24f,.17f,1.85f,"bba889");
        Piece(Form.Wedge,0,3.29f,0,1.72f,.40f,joint+.15f,"729791",90);
        if(_lod>0)for(int side=-1;side<=1;side+=2){
            Beam(new(-joint*.56f,3.09f,side*.83f),new(0,3.51f,side*.83f),.065f,.08f,Iron);
            Beam(new(0,3.51f,side*.83f),new(joint*.56f,3.09f,side*.83f),.065f,.08f,Iron);
        }
        _frame=Transform3D.Identity;
    }
}
