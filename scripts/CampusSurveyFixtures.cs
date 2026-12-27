using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private void SurveyConnector(string kind,float w,float d)
    {
        if (kind!="E1" && !CampusConstructionProjection.In(kind,CampusConstructionProjection.Stairs)) {
            bool freight=kind.StartsWith("G",StringComparison.Ordinal), observation=kind.StartsWith("O",StringComparison.Ordinal);
            float h=Math.Min(2.25f,w*.82f);
            Box(0,.075f,0,w,.15f,d,"77847e");
            Piece(observation?Form.Pane:Form.Bevel,0,h/2,0,w*.94f,h,d*.94f,observation?"82aab3":freight?"70807d":"91a39f");
            Box(0,h*.49f,d*.472f,w*.73f,h*.91f,.045f,Iron);
            for(int side=-1;side<=1;side+=2) {
                float x=side*w*.166f;
                Box(x,h*.46f,d*.482f,w*.324f,h*.77f,.045f,freight?"87938b":"c0c7bc");
                Box(x,h*.62f,d*.493f,w*.22f,.09f,.028f,freight?Brass:Glazing);
            }
            Box(0,h*.90f,d*.49f,w*.18f,.075f,.045f,"a6cfad");
            Box(0,h,0,w,.09f,d,"526869"); M06LiftDetails(kind,w,d,h);return;
        }
        if(kind=="spiral") {
            Disc(0,.39f,0,.08f,.78f,.08f,Iron);
            for(int i=0;i<10;i++) {
                float angle=i*29, rad=Mathf.DegToRad(angle);
                Box(.22f*Mathf.Cos(rad),.07f+i*.065f,-.22f*Mathf.Sin(rad),.44f,.065f,.16f,"b99871",angle);
                Vector3 edge=new(.42f*Mathf.Cos(rad),.07f+i*.065f,-.42f*Mathf.Sin(rad));
                Beam(edge,edge+Vector3.Up*.31f,.031f,.031f,Iron);
                if(i<9){float next=rad+Mathf.DegToRad(29);Beam(edge+Vector3.Up*.31f,new(.42f*Mathf.Cos(next),edge.Y+.375f,-.42f*Mathf.Sin(next)),.049f,.049f,Brass);}
            }
            return;
        }
        bool escalator=kind=="E1", folded=kind=="switchback";
        float halfRun=d*.47f, rise=Math.Min(.82f,d*.58f);
        for(int flight=0;flight<(folded?2:1);flight++) {
            float width=folded?w*.48f:w, x=folded?(flight-.5f)*width:0;
            float baseY=folded?flight*rise/2:0, climb=folded?rise/2:rise, direction=flight==0?1:-1;
            Vector3 Along(float t,float side,float up)=>new(x+side*width,baseY+t*climb+up,(t*2-1)*halfRun*direction);
            if(kind=="ramp") {
                var delta=Along(1,0,0)-Along(0,0,0);
                Piece(Form.Block,x,climb/2,0,width,.065f,delta.Length(),"a5a69b",0,-Mathf.RadToDeg(Mathf.Atan2(climb,halfRun*2)));
            } else {
                for(int i=0;i<8;i++) {
                    var p=Along((i+.5f)/8,0,.045f);
                    Box(x,p.Y,p.Z,width*.94f,climb/8+.03f,halfRun/4,escalator?"818d8e":kind=="fire_stair"?"9aaba6":"bea98d");
                }
            }
            if(kind=="ramp"){
                for(int i=1;i<=5;i++){var p=Along(i/6f,0,.042f);Box(x,p.Y,p.Z,width*.68f,.021f,.042f,"7a847d");}
            }else{
                for(int i=0;i<8;i++){var p=Along((i+1)/8f,0,.056f);Box(x,p.Y,p.Z,width*.90f,.019f,.032f,kind=="fire_stair"?"c7a35e":escalator?Brass:"ded1b2");}
            }
            for(int side=-1;side<=1;side+=2) {
                float edge=side*.47f;
                if(kind=="fire_stair")for(int j=0;j<3;j++)Beam(Along(j/3f,edge,.04f),Along((j+1)/3f,edge,.30f),.033f,.04f,"a78a68");
                if(folded&&flight==0){var p=Along(1,edge,.025f);Box(p.X,p.Y,p.Z,.10f,.09f,.18f,Brass);}
                if (escalator) {
                    var mid=Along(.5f,edge,.17f);
                    float pitch=-Mathf.RadToDeg(Mathf.Atan2(climb,2*halfRun));
                    Piece(Form.Pane,mid.X,mid.Y,mid.Z,.05f,.27f,Along(0,0,0).DistanceTo(Along(1,0,0)),"93b9bb",0,pitch);
                    for(int end=0;end<=1;end++) {
                        var newel=Along(end,edge,.16f);
                        Bevel(newel.X,newel.Y,newel.Z,.09f,.32f,.14f,"657978");
                    }
                }
                Beam(Along(0,edge,0),Along(1,edge,0),.07f,.08f,Iron);
                for(int i=0;i<=2;i++) Beam(Along(i/2f,edge,0),Along(i/2f,edge,.31f),.04f,.04f,"80918c");
                Beam(Along(0,edge,.31f),Along(1,edge,.31f),escalator?.10f:.055f,escalator?.095f:.055f,escalator?"414e51":Iron);
            }
        }
    }

    private void SurveyEquipment(string kind)
    {
        M06EquipmentDetails(kind);
        switch(kind) {
            case "desk":
                Bench(1.15f,.78f,Cedar); Bevel(-.34f,.56f,0,.35f,.54f,.56f,"9d896f"); Box(-.34f,.71f,.29f,.17f,.029f,.025f,Iron);return;
            case "meeting_table":
                Disc(0,.83f,0,1.65f,.12f,.78f,"b28a64");
                foreach(int s in new[]{-1,1}) {Disc(s*.45f,.42f,0,.15f,.75f,.15f,Iron);Disc(s*.45f,.07f,0,.40f,.08f,.40f,Iron);}return;
            case "chair":
                Chair(0,0,0,"5e827e");foreach(int s in new[]{-1,1}){Box(s*.205f,.64f,0,.038f,.18f,.04f,Iron);Bevel(s*.205f,.73f,0,.065f,.045f,.24f,"586966");}return;
            case "cabinet": case "parts_cabinet": case "locker": case "network": case "build_rack": case "bookshelf": M06Storage(kind);return;
            case "water_cooler":
                Bevel(0,.40f,0,.43f,.80f,.40f,"bebfaf"); Box(0,.52f,.205f,.29f,.23f,.024f,Iron);
                Disc(0,.83f,0,.18f,.11f,.18f,Glazing);Piece(Form.Lens,0,1.06f,0,.37f,.42f,.37f,"72a3ac");
                foreach(int s in new[]{-1,1})Box(s*.075f,.59f,.228f,.045f,.050f,.05f,s<0?"aa6253":"6591a2");return;
            case "coat_rack":
                FloorLamp("coat_tree");foreach(int s in new[]{-1,1})Beam(new(0,1.25f,0),new(-s*.14f,1.48f,s*.24f),.055f,.055f,Cedar);return;
            case "microphone":
                Disc(0,.65f,0,.045f,1.26f,.045f,Iron);for(int i=0;i<3;i++){float a=i*Mathf.Tau/3;Beam(new(0,.20f,0),new(.22f*Mathf.Cos(a),.035f,.22f*Mathf.Sin(a)),.035f,.04f,Iron);}
                Beam(new(-.16f,1.16f,0),new(.27f,1.49f,0),.036f,.036f,Iron);Piece(Form.Lens,.26f,1.49f,0,.13f,.19f,.13f,"aab3aa",0,0,-38);return;
            case "debug_terminal":
                Bench(1.02f,.65f,"82968d");Instrument(-.10f,-.06f,true,false);Box(.28f,1.07f,.07f,.24f,.20f,.22f,"8e8b70");Box(0,.989f,.22f,.52f,.03f,.14f,Iron);return;
            case "monitors":
                Bench(1.02f,.65f,"82968d");Disc(0,1.14f,-.09f,.075f,.34f,.075f,Iron);
                foreach(int s in new[]{-1,1}) {Box(s*.235f,1.32f,-.08f,.46f,.31f,.075f,Iron,s*12);Box(s*.235f,1.32f,-.035f,.42f,.265f,.025f,Glazing,s*12);}return;
            case "devkit":
                Bench(1.02f,.65f,"82968d");Bevel(.15f,1.08f,0,.55f,.20f,.38f,"566261");Box(.16f,1.12f,.195f,.32f,.028f,.02f,Iron);
                Bevel(-.26f,1.02f,.14f,.23f,.08f,.14f,"363e42");Disc(-.32f,1.07f,.13f,.041f,.025f,.041f,Brass);return;
            case "extinguisher":
                Disc(0,.31f,0,.23f,.53f,.23f,"b45141");Piece(Form.Lens,0,.56f,0,.22f,.13f,.22f,"ac493c");Disc(0,.64f,0,.09f,.09f,.09f,Brass);
                Box(.04f,.69f,0,.20f,.035f,.065f,Iron);Beam(new(-.035f,.64f,0),new(-.13f,.51f,0),.033f,.033f,Iron);Box(-.13f,.40f,0,.033f,.22f,.033f,Iron); Box(0,.34f,.114f,.12f,.15f,.018f,Cream);return;
            case "detector":
                Disc(0,.06f,0,.30f,.085f,.30f,Cream);Disc(0,.12f,0,.245f,.055f,.245f,Iron);Piece(Form.Lens,0,.16f,0,.235f,.09f,.235f,Cream);Box(.07f,.19f,0,.027f,.018f,.027f,"b56748");return;
            case "sprinkler":
                Disc(0,.055f,0,.22f,.05f,.22f,Cream);for(int s=-1;s<=1;s+=2)Beam(new(s*.075f,.07f,0),new(s*.042f,.21f,0),.028f,.028f,Brass);
                Disc(0,.14f,0,.036f,.12f,.036f,"a5493d");Disc(0,.22f,0,.15f,.025f,.15f,Brass);return;
            case "generator": case "ups": case "exhaust": case "filter": case "recovery": case "printer": case "copier": case "fax": M06Machine(kind);return;
            case "alarm_panel":
                Bevel(0,.29f,0,.51f,.56f,.36f,"a65949");Box(0,.34f,.184f,.37f,.25f,.023f,"e1ceb0");Box(-.045f,.38f,.201f,.20f,.077f,.02f,Iron);for(int i=0;i<3;i++)Box(-.10f+i*.09f,.285f,.201f,.045f,.034f,.018f,i==2?Brass:Iron);return;
            default:
                Bevel(0,.29f,0,.51f,.56f,.36f,kind=="alarm_panel"?"b5634d":"768b87");
                Box(0,.36f,.184f,.32f,.17f,.025f,Iron); Box(.10f,.21f,.19f,.06f,.04f,.025f,Brass);return;
        }
    }
}
