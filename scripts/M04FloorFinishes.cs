using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // A surface finish on a bounded, rectangular room; leave stairs, voids and player-applied finishes alone.
    private void M04RoomFinishes(int n, CampusSurveyView v, Func<CampusPoint,double,Vector3> at)
    {
        var saved=_frame;
        foreach(var room in v.Spaces){
            var ring=room.Outline;
            if(room.Kind=="corridor" || room.Surface!="concrete" || room.Color!="ivory" || ring.Length!=4 || room.Cutouts.Length!=0)continue;
            if(v.Doors.Concat(v.PassingLifts).Any(o=>(o.From==room.Id || o.To==room.Id) && o.ShaftId!=0))continue;
            double x=ring.Min(p=>p.X),z=ring.Min(p=>p.Z),right=ring.Max(p=>p.X),far=ring.Max(p=>p.Z);
            if(ring.Any(p=>(p.X!=x && p.X!=right) || (p.Z!=z && p.Z!=far)))continue;
            float w=(float)(right-x)-1.5f,d=(float)(far-z)-1.3f;if(w<1.2f || d<1.3f)continue;
            CampusPoint center=new((x+right)/2,(z+far)/2);Vector3 pos=at(center,.045);float scale=at(center,1).DistanceTo(at(center,0));
            _frame=saved*At(pos.X,pos.Y,pos.Z,0,scale);
            switch(n){
                case 31: // Oiled end-grain skids run crosswise in the workshop.
                    if(room.Kind=="prototype")M04WorkCourt(w,d,"938777","b6a277");
                    else M04Boards(w,d,"b49c80","ad9376");break;
                case 32: // Narrow boards change direction across the shared-room parquet.
                    M04Parquet(w,d);break;
                case 33: // Cork isolation islands under the recording room have two decoupled reveals.
                    Box(0,0,0,w,.022f,d,"a38e7e");Box(0,.018f,0,w-.29f,.018f,d-.29f,"7c726b");
                    Box(0,.032f,0,w-.51f,.014f,d-.51f,room.Kind=="recording"?"bc947d":"b7a798");
                    if(room.Kind=="recording" && w>5 && d>3)for(int j=-1;j<=1;j++)Box(j*w*.29f,.047f,0,.13f,.012f,d-.73f,"8c786f");
                    break;
                case 34: // Gallery terrazzo with long contrasting aggregate bands.
                    Box(0,0,0,w,.02f,d,"aaa9a1");for(int j=-1;j<=1;j++)Box(w*j*.30f,.017f,0,w*.072f,.014f,d,"829394");break;
                case 35: // Conductive bench floor, copper bonding grid.
                    Box(0,0,0,w,.022f,d,"9da58e");M04Grid(w,d,3.2f,"b8ad7b");break;
                case 36:
                    M04Boards(w,d,"ada68a","a09e85");break;
                case 37:
                    M04WorkCourt(w,d,"99a5a2","c4ad76");break;
                case 38:
                    Box(0,0,0,w,.02f,d,"aea895");M04Grid(w,d,3.7f,"8b9288");break;
                case 39:
                    Box(0,0,0,w,.021f,d,"b3bab4");M04Grid(w,d,4.6f,"8b9d9a");
                    if(v.Level.Storey is 0 or 16 or 23){float radius=Math.Min(d*.68f,w*.56f);Disc(0,.028f,0,radius,.021f,radius,"8c978c");Disc(0,.043f,0,radius*.82f,.012f,radius*.82f,"c2b189");Disc(0,.052f,0,radius*.63f,.01f,radius*.63f,"abb4ac");}
                    break;
                case 40:
                    M04WorkCourt(w,d,"8f9e9d","ba9657");if(room.Kind is "prototype" or "eda_suite"){float r=Math.Min(d*.57f,w*.43f);Disc(0,.039f,0,r,.014f,r,"c4ac72");Disc(0,.050f,0,r*.83f,.01f,r*.83f,"899997");}break;
            }
        }
        _frame=saved;
    }
    private void M04WorkCourt(float w,float d,string field,string tape){
        Box(0,0,0,w,.02f,d,field);float thick=Math.Min(.16f,d*.06f);
        for(int s=-1;s<=1;s+=2){Box(s*(w/2-.42f),.012f,0,thick,.012f,d-.64f,tape);Box(0,.012f,s*(d/2-.36f),w-.68f,.012f,thick,tape);}
    }
    private void M04Grid(float w,float d,float pitch,string tint){
        int across=Math.Max(1,(int)(w/pitch)),deep=Math.Max(1,(int)(d/pitch));
        for(int j=1;j<across;j++)Box(w*j/across-w*.5f,.017f,0,.075f,.012f,d,tint);
        for(int j=1;j<deep;j++)Box(0,.018f,d*j/deep-d*.5f,w,.013f,.075f,tint);
    }
    private void M04Boards(float w,float d,string first,string second){
        int boards=Math.Clamp((int)(d/.81f),2,14);float pitch=d/boards;
        for(int j=0;j<boards;j++)Box(0,0,(j+.5f)*pitch-d*.5f,w,.021f,pitch-.04f,j%3==0?second:first);
    }
    private void M04Parquet(float w,float d){
        int count=Math.Clamp((int)(w/3.4f),1,10);float cell=w/count;
        for(int i=0;i<count;i++)for(int j=0;j<4;j++){
            float x=(i+.5f)*cell-w*.5f;string oak=j%2==0?"b49a77":"c3ac88";
            if(i%2==0)Box(x,0,(j+.5f)*d/4-d*.5f,cell-.05f,.022f,d/4-.04f,oak);
            else Box(x+((j+.5f)/4-.5f)*cell,0,0,cell/4-.04f,.022f,d-.05f,oak);
        }
    }
}
