using Godot;
using System;

internal partial class CampusView
{
    private void M06SiteScaffold(float width,float depth,float scaffold)
    {
        var saved=_frame;
        for(int side=0;side<4;side++){
            bool end=side%2==0;float sign=side<2?-1:1,span=(end?width:depth)-.75f;
            _frame=saved*At(end?0:sign*(width/2-.34f),0,end?sign*(depth/2-.34f):0,end?0:90);
            int bays=Math.Clamp((int)Math.Ceiling(span/3.1f),1,9);float bay=span/bays;
            int tiers=Math.Clamp((int)Math.Ceiling(scaffold/1.45f),1,10);
            for(int i=0;i<=bays;i++){
                float x=i*bay-span/2;Box(x,.07f,0,.25f,.14f,.28f,"7d7f72");
                for(int s=-1;s<=1;s+=2)Box(x,(scaffold+.45f)/2,s*.21f,.075f,scaffold+.45f,.075f,"8a9c94");
                if(i==bays)continue;
                for(int j=0;j<tiers;j++){
                    float y=(j+1)*scaffold/tiers;
                    if(side%2==0 || i%2==0)Box(x+bay/2,y-.10f,0,bay,.12f,.52f,"ac875e");
                    Box(x+bay/2,y+.32f,.21f,bay,.058f,.058f,"c6a259");
                    Beam(new(x,y-scaffold/tiers+.12f,.22f),new(x+bay,y-.03f,.22f),.060f,.065f,"788b86");
                    if(i%2==0)Beam(new(x+bay,y-scaffold/tiers+.12f,.22f),new(x,y-.03f,.22f),.057f,.063f,"788b86");
                }
                if(i==1 && side==0){for(int j=0;j<5;j++)Box(x+.35f,.20f+j*.24f,-.24f,.44f,.056f,.065f,Brass);}
            }
        }
        _frame=saved;
    }

    private void M06FitoutStock(float width,float depth)
    {
        var saved=_frame;_frame*=At(-width*.27f,0,-depth*.33f);
        for(int i=-1;i<=1;i++)Box(i*.46f,.09f,0,.16f,.18f,1.03f,"886c4c");
        for(int i=0;i<5;i++)Box(0,.24f+i*.12f,0,1.47f,.09f,.83f,i%2==0?"b08c62":"c5a882");
        for(int s=-1;s<=1;s+=2)Box(s*.40f,.54f,0,.055f,.64f,.855f,"627872");
        _frame=saved*At(width*.22f,0,-depth*.30f);
        for(int i=0;i<6;i++){
            float x=(i%3-1)*.27f,y=.16f+(i/3)*.245f;
            Piece(Form.Column,x,y,0,.25f,1.34f,.25f,"889a95",0,90);
            Piece(Form.Column,x,y,.68f,.16f,.017f,.16f,"435858",0,90);
        }
        _frame=saved;
    }

    private MultiMesh M06Boots,M06Legs,M06Arms,M06Bands,M06Brims,M06ToolHeads;
    private void M06BuildWorkerDetails(int count)
    {
        MultiMesh Swatch(string name,Form shape,int n,string hex){var mesh=MotionBatch(name,shape,n);for(int i=0;i<n;i++)_palette.Paint(mesh,i,new Color(hex));return mesh;}
        M06Boots=Swatch("M06Boots",Form.Bevel,count*2,"4d4d45");
        M06Legs=Swatch("M06Trousers",Form.Bevel,count*2,"485d65");
        M06Arms=Swatch("M06Sleeves",Form.Bevel,count*2,"aa805a");
        M06Bands=Swatch("M06Reflectors",Form.Block,count*3,"e6dba3");
        M06Brims=Swatch("M06HatBrims",Form.Lens,count,"d6aa47");
        M06ToolHeads=Swatch("M06ToolHeads",Form.Bevel,count,"71817b");
    }

    private void M06WorkerPose(int i,Vector3 feet,float motion,CampusWorkStage stage)
    {
        float bob=.028f*motion;
        for(int j=0;j<2;j++){
            int k=i*2+j,sign=2*j-1;float stride=motion*.075f*sign;
            Pose(M06Boots,k,feet+new Vector3(sign*.108f,.09f,stride+.044f),new(.168f,.15f,.235f));
            Pose(M06Legs,k,feet+new Vector3(sign*.103f,.33f,stride),new(.157f,.41f,.169f));
            Pose(M06Arms,k,feet+new Vector3(sign*.225f,.665f+bob,-stride),new(.111f,.32f,.145f));
            Pose(M06Bands,i*3+j,feet+new Vector3(sign*.103f,.82f+bob,.164f),new(.052f,.24f,.022f));
        }
        Pose(M06Bands,i*3+2,feet+Vector3.Up*(.615f+bob),new(.423f,.068f,.323f));
        Pose(M06Brims,i,feet+Vector3.Up*(1.195f+.04f*motion),new(.42f,.055f,.39f));
        var tool=feet+new Vector3(.26f,.50f+.12f*motion,-.19f);
        var size=stage switch{CampusWorkStage.Foundation=>new Vector3(.20f,.18f,.06f),CampusWorkStage.Structure=>new Vector3(.215f,.09f,.10f),_=>new Vector3(.14f,.048f,.13f)};
        Pose(M06ToolHeads,i,tool+Vector3.Up*(stage==CampusWorkStage.Foundation?-.28f:stage==CampusWorkStage.Structure?.28f:.145f),size);
    }
}
