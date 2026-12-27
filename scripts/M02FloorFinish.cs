using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    // Thin inlaid finishes stay below equipment feet. Cut the finish out around every shaft and atrium.
    private void M02FloorFinish(string id,CampusSurveyView survey,Func<CampusPoint,double,Vector3> at)
    {
        var saved=_frame;
        var openings=survey.Doors.Concat(survey.PassingLifts).Where(o=>o.Kind!="skybridge" && !CampusConstructionProjection.In(o.Kind,CampusConstructionProjection.Doors));
        var cuts=new List<Rect2>();
        foreach(var o in openings){
            var shaft=GameManager.BuildRules.Lifts.FirstOrDefault(l=>l.Id==o.Kind)?.ShaftM;
            float w=(float)(shaft?[0]??1)+.22f,d=(float)(shaft?[1]??1)+.22f;
            cuts.Add(new((float)o.At.X-w/2,(float)o.At.Z-d/2,w,d));
        }
        Rect2 Bounds(CampusPoint[] points){float x=(float)points.Min(p=>p.X),z=(float)points.Min(p=>p.Z);return new(x,z,(float)points.Max(p=>p.X)-x,(float)points.Max(p=>p.Z)-z);}
        cuts.AddRange(survey.Level.Voids.Select(Bounds));
        foreach(var room in survey.Spaces){
            var r=Bounds(room.Outline);
            if(Math.Abs(CampusBoundary.Area(room.Outline)-r.Area)>.05 || room.Cutouts.Length>0)continue;
            if(room.Color!="ivory" || room.Surface!="concrete")continue;
            float width=r.Size.X,depth=r.Size.Y,x=r.Position.X,z=r.Position.Y;
            float scale=(at(room.Outline[0],1)-at(room.Outline[0],0)).Length();
            void Inlay(float u,float v,float w,float d,string tint,bool raised=false){
                var patch=new Rect2(x+u,z+v,w,d).Intersection(r.Grow(-.15f));
                if(!patch.HasArea())return;
                void Stamp(Rect2 rect,int index){
                    if(rect.Size.X<.035f||rect.Size.Y<.035f)return;
                    for(int i=index;i<cuts.Count;i++){
                        var hole=rect.Intersection(cuts[i]);if(!hole.HasArea())continue;
                        Stamp(new(rect.Position.X,rect.Position.Y,rect.Size.X,hole.Position.Y-rect.Position.Y),i+1);
                        Stamp(new(rect.Position.X,hole.End.Y,rect.Size.X,rect.End.Y-hole.End.Y),i+1);
                        Stamp(new(rect.Position.X,hole.Position.Y,hole.Position.X-rect.Position.X,hole.Size.Y),i+1);
                        Stamp(new(hole.End.X,hole.Position.Y,rect.End.X-hole.End.X,hole.Size.Y),i+1);return;
                    }
                    var center=rect.GetCenter();var pos=at(new(center.X,center.Y),raised?.037:.031);
                    _frame=saved*At(pos.X,pos.Y,pos.Z,0,scale);Box(0,0,0,rect.Size.X,.005f,rect.Size.Y,tint);
                }
                Stamp(patch,0);
            }
            bool hall=room.Kind=="corridor";
            switch(id){
                case "BP11": // Pine-board working floor and two dark rubber runners at the threshold.
                    Inlay(0,0,width,depth,hall?"b89b75":"bd9e74");
                    for(float v=.8f;v<depth;v+=.85f)Inlay(.15f,v,width-.3f,.055f,"977c5d",true);
                    if(hall)Inlay(.16f,depth*.28f,width*.24f,depth*.44f,"738076",true);break;
                case "BP12": // Recording booths sit on a textile field enclosed by a honey-coloured floor border.
                    Inlay(0,0,width,depth,hall?"bd9b79":"ac8769");
                    Inlay(.54f,.50f,width-1.08f,depth-1,hall?"7d8c7d":room.Kind=="recording"?"677c76":"988071",true);break;
                case "BP13": // Low-gloss workshop slab, service lane and safety-yellow paint outlining the loading bays.
                    Inlay(0,0,width,depth,hall?"81948e":"99a8a1");
                    for(int s=0;s<2;s++)Inlay(.20f,s==0?.34f:depth-.54f,width-.40f,.20f,"c49d59",true);
                    if(!hall)for(float u=2.2f;u<width-.8f;u+=4.1f)Inlay(u,.53f,.14f,Math.Min(2,depth*.32f),"d1b578",true);break;
                case "BP14": // Stone tile courses, a dark terrazzo spine and brass perimeter inlay.
                    Inlay(0,0,width,depth,hall?"6e8c89":"a1b2aa");
                    for(float u=2.5f;u<width;u+=3.2f)Inlay(u,.18f,.07f,depth-.36f,"829993",true);
                    if(hall){Inlay(.18f,.28f,width-.36f,.16f,"c6a97a",true);Inlay(.18f,depth-.44f,width-.36f,.16f,"c6a97a",true);}break;
                case "BP15":Inlay(0,0,width,depth,hall?"bd9a7d":"acb9ab");if(!hall)Inlay(.56f,.56f,width-1.12f,depth-1.12f,"95aaa0",true);break;
                case "BP16": // Wide end-grain timber strips in the barn and an oiled concrete work aisle.
                    Inlay(0,0,width,depth,hall?"958c79":"bb936b");
                    if(!hall)for(float u=1.2f;u<width;u+=1.38f)Inlay(u,.18f,.10f,depth-.36f,"a4805d",true);break;
                case "BP17":Inlay(0,0,width,depth,hall?"bba388":"b8a487");Inlay(.45f,.40f,width-.9f,depth-.8f,hall?"7e8f7f":"aa9278",true);break;
                case "BP18":Inlay(0,0,width,depth,hall?"af9471":"adb39a");if(hall)for(float u=.65f;u<width;u+=1.18f)Inlay(u,.15f,.065f,depth-.30f,"998565",true);break;
                case "BP19":Inlay(0,0,width,depth,survey.Level.Storey<0?"7f8c84":hall?"869890":"abb2a3");if(hall||survey.Level.Storey<0)for(float u=.68f;u<width-1;u+=3.65f)Inlay(u,depth*.49f,1.88f,.19f,"d4c190",true);break;
                case "BP20":Inlay(0,0,width,depth,hall?"829e95":"a6b8aa");for(int s=0;s<2;s++)Inlay(.22f,.34f+s*.32f,width-.44f,.15f,s==0?"6c918c":"b29770",true);break;
            }
        }
        _frame=saved;
    }
}
