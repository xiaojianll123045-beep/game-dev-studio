using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // Flush material inserts follow rectangular rooms with no voids or vertical circulation.
    // Edited finishes stay visible. Keep openings, fixtures and user furniture at their original positions.
    private void M01FloorInlays(string id,CampusSurveyView survey,Func<CampusPoint,double,Vector3> at)
    {
        var saved=_frame;
        foreach(var room in survey.Spaces){
            if(room.Outline.Length!=4 || room.Cutouts.Length>0 || room.Surface!="concrete" || room.Color!="ivory")continue;
            if(room.Kind=="corridor" || survey.Doors.Any(o=>o.ShaftId>0 && (o.From==room.Id||o.To==room.Id)))continue;
            double xmin=room.Outline.Min(p=>p.X),xmax=room.Outline.Max(p=>p.X),zmin=room.Outline.Min(p=>p.Z),zmax=room.Outline.Max(p=>p.Z);
            if(!room.Outline.All(p=>(p.X==xmin||p.X==xmax)&&(p.Z==zmin||p.Z==zmax)))continue;
            float w=(float)(xmax-xmin)-.35f,d=(float)(zmax-zmin)-.35f;
            if(w<1||d<1)continue;
            var center=at(new((xmin+xmax)/2,(zmin+zmax)/2),.046);
            float scale=at(room.Outline[0],1).Y-at(room.Outline[0],0).Y;
            _frame=saved*At(center.X,center.Y,center.Z,0,scale);
            string tint=id switch{"BP01"=>"ad8d69","BP02"=>"b49b7c","BP03"=>"929789","BP04"=>"b49a86","BP05"=>"95a5a0","BP06"=>"8d9489","BP07"=>"b9b09a","BP08"=>"aa8d72","BP09"=>"839797",_=>"9da798"};
            Box(0,0,0,w,.015f,d,tint);
            switch(id){
            case "BP01": case "BP08":
                int planks=Math.Clamp((int)(d/(id=="BP01"?.56f:1.30f)),2,11);
                for(int k=1;k<planks;k++)Box(0,.012f,d*(k/(float)planks-.5f),w,.01f,.032f,"866d57");
                break;
            case "BP03": case "BP06":
                foreach(int side in new[]{-1,1})Box(w*.37f*side,.013f,0,.083f,.01f,d*.88f,id=="BP06"?Brass:M01Stone);
                break;
            case "BP05":
                int cols=Math.Clamp((int)(w/1.6f),1,12),rows=Math.Clamp((int)(d/1.6f),1,8);
                for(int k=1;k<cols;k++)Box(w*(k/(float)cols-.5f),.012f,0,.052f,.01f,d,"758887");
                for(int k=1;k<rows;k++)Box(0,.012f,d*(k/(float)rows-.5f),w,.01f,.052f,"758887");break;
            case "BP09":
                for(int k=0;k<4;k++)Box(w*(k/4f-.375f),.012f,0,w*.125f,.010f,d,"94a4a0");break;
            default:
                foreach(int side in new[]{-1,1}){
                    Box(0,.012f,d*.44f*side,w*.90f,.01f,.085f,M01Stone);
                    Box(w*.45f*side,.012f,0,.085f,.01f,d*.88f,M01Stone);
                }break;
            }
        }
        _frame=saved;
    }
}
