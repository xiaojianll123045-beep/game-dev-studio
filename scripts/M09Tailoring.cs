using Godot;
using System;
using System.Collections.Generic;

internal partial class CampusView
{
    private enum M09Cut { Shirt, Tee, Hood, Suit, Skirt }
    private static readonly M09Cut[] M09EarlyCuts=[M09Cut.Shirt,M09Cut.Skirt,M09Cut.Tee,M09Cut.Suit,M09Cut.Shirt];
    private static readonly M09Cut[] M09MidCuts=[M09Cut.Shirt,M09Cut.Tee,M09Cut.Skirt,M09Cut.Hood,M09Cut.Shirt];
    private static readonly string[] M09EarlyDyes=["9a563b","c09444","69816b","865b62","828646"];
    private static readonly float[] M09EyeCenters=[-.052f,.052f];
    private static readonly float[] M09LensCenters=[-.065f,.065f];
    private static readonly float[] M09LensRows=[-.019f,.024f];
    private static readonly float[] M09LensColumns=[-.045f,.045f];
    private static readonly int[] M09Sides=[-1,1];
    private enum M09Haircut { Sweep, Bob, Tail, Curls, Bare }
    private readonly record struct M09Look(M09Cut Cut,M09Haircut Hair,int Pigment,bool Silver,bool Glasses,bool Badge,bool Winter,bool Lean,CampusAvatarSkin Skin=null);
    private Color[] M09ActorUV=[];
    private CampusAvatarSkin M09CachedSkin;
    private readonly Dictionary<(M09Look Look,bool Seated,int Kind),Mesh> M09SkinnedMeshes=new();
    private ShaderMaterial M09PlaidCloth;
    private ShaderMaterial M09MetalFrame;
    // Torso, two arms and two thigh/shin/shoe chains. Left and right share mesh resources.
    private static readonly int[] M09PartKinds=[0,1,1,2,3,4,2,3,4];

    private void M09Tailor(CampusRenderSnapshot site,int named,int ordinary,int seniors)
    {
        int count=_actors.Length;
        M09Figures=new M09Figure[count]; M09ActorUV=new Color[count];
        if(count==0)return;
        M09PrepareMaterial();
        var keys=new (M09Look look,bool seated)[count];
        var groups=new Dictionary<(M09Look,bool),M09Group>();
        void Reserve(M09Look look,bool seated) {
            if(!groups.TryGetValue((look,seated),out var group))groups[(look,seated)]=group=new();
            group.M09Count++;
        }
        for(int i=0;i<count;i++) {
            var a=_actors[i];int v=a.Seed, row=i-named;
            bool senior=a.Person?.Tenure>=12 || (row>=0 && row<ordinary && (long)(row+1)*seniors/ordinary>(long)row*seniors/ordinary);
            // Five recurring silhouettes keep the crowd instanced even in large companies.
            int style=(v/107)%5;
            bool distant=(count>64 && a.Person==null) || _lod==0;
            var cut=senior?M09Cut.Suit:site.Year<1985?M09EarlyCuts[style]:site.Year<2005?M09MidCuts[style]:(M09Cut)style;
            bool silver=a.Person is {} person ? person.Age>=52 || person.Tenure>=25 : senior;
            if(a.Person is {Age:>=55} && cut==M09Cut.Tee)cut=M09Cut.Shirt;
            int identity=distant?(senior?7:style+(site.Year<1990?5:0)):(v/71)%10;
            var look=new M09Look(cut,(M09Haircut)(identity%5),identity/2,silver,(identity==2 || identity==6),site.Year>=1990 && (a.Seated || cut==M09Cut.Suit),site.Climate.Coats,distant);
            if(a.Person is {Id:1,Skin:{} skin}) {
                var skinCut=skin.HasJacket switch { true => M09Cut.Suit, false => M09Cut.Shirt, _ => skin.Plaid ? M09Cut.Shirt : cut };
                look=look with { Cut=skinCut, Winter=skin.HasJacket == null && !skin.Plaid && look.Winter, Skin=skin };
            }
            keys[i]=(look,a.Seated);Reserve(look,false);if(a.Seated)Reserve(look,true);
        }
        var activeSkin=Array.Find(keys, key=>key.look.Skin!=null).look.Skin;
        if(M09CachedSkin!=activeSkin){M09SkinnedMeshes.Clear();M09PlaidCloth=null;M09CachedSkin=activeSkin;}
        foreach(var (key,group) in groups) {
            var (look,seated)=key;
            group.M09Batch=MotionBatch("M09Figure",Form.Bevel,group.M09Count);group.M09Batch.Mesh=M09FitMesh(look,seated,-1);
        }
        M09Slot Assign(M09Look look,bool sit,Color dye){var group=groups[(look,sit)];var slot=new M09Slot(group.M09Batch,group.M09Cursor++);_palette.Paint(slot.Batch,slot.Index,dye);return slot;}
        for(int i=0;i<count;i++) {
            var (look,seat)=keys[i];int v=_actors[i].Seed;
            var dye=new Color(look.Cut==M09Cut.Suit?(v%2==0?"404f61":"594c55"):site.Year<1985?M09EarlyDyes[v%5]:Coats[v%Coats.Length]);
            if(look.Winter)dye=dye.Darkened(.18f);
            dye=(look.Cut==M09Cut.Suit ? look.Skin?.Jacket : look.Skin?.Shirt) ?? dye;
            var stand=Assign(look,false,dye); M09ActorUV[i]=stand.Batch.GetInstanceCustomData(stand.Index);
            M09Figures[i]=new(stand,seat?Assign(look,true,dye):default,seat,Array.Empty<M09Slot>());
            if(M09LoadSlots[i]>=0)_palette.Paint(_loads,M09LoadSlots[i],new Color(_actors[i].Action==Activity.CarryBox?"b28a5e":"efe2c7"));
        }
        if(_lod==2) M09FitWalkers(keys);
    }
    private void M09FitWalkers((M09Look look,bool seated)[] keys)
    {
        var groups=new Dictionary<(M09Look,int),M09Group>();
        for(int i=0;i<keys.Length;i++) {
            if(_journeys[i].Done) continue;
            var look=keys[i].look with { Lean=false };
            var parts=new M09Slot[9];
            M09Figures[i]=M09Figures[i] with { Parts=parts };
            foreach(int kind in M09PartKinds) {
                var key=(M09PartLook(look,kind),kind);
                if(!groups.TryGetValue(key,out var group)) groups[key]=group=new();
                group.M09Count++;
            }
        }
        foreach(var (key,group) in groups) {
            var (look,kind)=key;
            group.M09Batch=MotionBatch("M09Joint",Form.Bevel,group.M09Count);
            group.M09Batch.Mesh=M09FitMesh(look,false,kind);
        }
        for(int i=0;i<keys.Length;i++) {
            var parts=M09Figures[i].Parts;
            for(int n=0;n<parts.Length;n++) {
                int kind=M09PartKinds[n];
                var group=groups[(M09PartLook(keys[i].look with { Lean=false },kind),kind)];
                var slot=new M09Slot(group.M09Batch,group.M09Cursor++);
                parts[n]=slot;
                var uv=M09ActorUV[i]; uv.B=.5f; uv.A=0;
                slot.Batch.SetInstanceCustomData(slot.Index,uv);
            }
        }
    }
    private static M09Look M09PartLook(M09Look look,int kind) => kind==0 ? look :
        new(look.Cut,default,kind==1 ? look.Pigment : 0,false,false,false,false,false,kind==4 ? null : look.Skin);

    private Mesh M09FitMesh(M09Look look,bool seated,int kind)
    {
        Mesh Build() => kind<1 ? M09Mannequin(look,seated,kind==0) : M09Limb(look,kind);
        if(look.Skin!=null) {
            var key=(look,seated,kind);
            if(!M09SkinnedMeshes.TryGetValue(key,out var custom))M09SkinnedMeshes[key]=custom=Build();
            return custom;
        }
        string id=kind<0 ? $"m09.figure.{look}.{seated}" : $"m09.walk.{kind}.{look}";
        if(!M09MeshLibrary.TryGetValue(id,out var mesh))M09MeshLibrary[id]=mesh=Build();
        return mesh;
    }

    private static string M09Hex(Color? color,string fallback) => color?.ToHtml(false) ?? fallback;
    private static bool M09Plaid(M09Look look) => look.Skin?.Plaid==true;

    // The extra surfaces inherit the actor palette and per-instance gait shader.
    private ShaderMaterial M09PlaidMaterial(Color accent)
    {
        if(M09PlaidCloth!=null)return M09PlaidCloth;
        var shader=new Shader { Code=M09FigureMaterial.Shader.Code
            .Replace("varying flat vec2 swatch;", "varying flat vec2 swatch; varying vec2 cloth_uv; uniform vec4 plaid_accent : source_color;")
            .Replace("void vertex(){", "void vertex(){cloth_uv=vec2(abs(NORMAL.x)>.65?VERTEX.z:VERTEX.x,VERTEX.y);")
            .Replace("ROUGHNESS=.88;", "vec2 bands=step(vec2(.61),fract(cloth_uv*13.)); ALBEDO=mix(ALBEDO,plaid_accent.rgb,.48*bands.x+.48*bands.y-.09*bands.x*bands.y); ROUGHNESS=.88;") };
        M09PlaidCloth=new ShaderMaterial { Shader=shader };
        M09PlaidCloth.SetShaderParameter("palette",M09FigureMaterial.GetShaderParameter("palette"));
        M09PlaidCloth.SetShaderParameter("plaid_accent",accent);
        return M09PlaidCloth;
    }

    private ShaderMaterial M09MetalMaterial()
    {
        if(M09MetalFrame!=null)return M09MetalFrame;
        M09MetalFrame=new ShaderMaterial { Shader=new Shader { Code=M09FigureMaterial.Shader.Code
            .Replace("ROUGHNESS=.88;","ROUGHNESS=.32; METALLIC=.72;") } };
        M09MetalFrame.SetShaderParameter("palette",M09FigureMaterial.GetShaderParameter("palette"));
        return M09MetalFrame;
    }

    private static void M09AddSurface(ArrayMesh mesh,M09Sculpt sculpt,Material material)
    {
        using var extra=(ArrayMesh)sculpt.M09Finish(material);
        int index=mesh.GetSurfaceCount();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,extra.SurfaceGetArrays(0));
        mesh.SurfaceSetMaterial(index,material);
    }

    private Mesh M09FinishClothed(M09Sculpt body,M09Sculpt plaid,M09Sculpt frame,M09Look look)
    {
        var mesh=(ArrayMesh)body.M09Finish(M09FigureMaterial);
        if(plaid!=null)M09AddSurface(mesh,plaid,M09PlaidMaterial(look.Skin.Accent ?? new Color("2d333d")));
        if(frame!=null)M09AddSurface(mesh,frame,M09MetalMaterial());
        return mesh;
    }
    private Mesh M09Limb(M09Look look,int kind)
    {
        var m=new M09Sculpt(this);
        string pants=M09Hex(look.Skin?.Pants,look.Cut==M09Cut.Suit?"434852":look.Cut==M09Cut.Skirt?"72635a":"51656b");
        var plaid=kind==1 && M09Plaid(look) && look.Cut!=M09Cut.Suit ? new M09Sculpt(this) : null;
        switch(kind) {
            case 1:
                var sleeve=plaid ?? m;
                sleeve.M09Shell(M09Dye,5,new(-.21f,.112f,.128f,0,.018f),new(-.04f,.15f,.167f),new(.017f,.101f,.12f));
                sleeve.M09Shell(look.Cut==M09Cut.Tee?Skin[look.Pigment]:M09Dye,5,new(-.36f,.087f,.098f,0,-.035f),new(-.17f,.113f,.133f,0,.018f));
                m.M09Oval(Skin[look.Pigment],0,-.395f,-.04f,.098f,.121f,.09f);
                break;
            case 2:
                m.M09Shell(pants,6,new(-.28f,.137f,.155f),new(-.10f,.17f,.178f),new(.03f,.17f,.19f));
                break;
            case 3:
                m.M09Shell(pants,6,new(-.27f,.116f,.136f),new(-.09f,.137f,.153f),new(.018f,.137f,.155f));
                break;
            default:
                m.M09Oval(look.Cut==M09Cut.Suit?"403c39":"56524c",0,-.034f,-.042f,.153f,.123f,.244f);
                m.M09Tile(look.Cut==M09Cut.Suit?"55483f":"baad96",0,-.085f,-.045f,.145f,.03f,.223f);
                break;
        }
        return M09FinishClothed(m,plaid,null,look);
    }
    private Mesh M09Mannequin(M09Look look,bool seated,bool torsoOnly=false)
    {
        var m=new M09Sculpt(this);
        var plaid=M09Plaid(look) ? new M09Sculpt(this) : null;
        var frame=look.Skin is {Sunglasses:true, MetallicFrame:true} ? new M09Sculpt(this) : null;
        if(look.Lean)return M09DistantFigure(m,plaid,frame,look,seated);
        string skin=Skin[look.Pigment];
        float shift=seated?-.12f:0;
        // The slim neck sits inside both collar and jaw. Face points to local -Z.
        float eye=.505f+shift, chin=eye-.112f;
        m.M09Shell(skin,6,new(chin-.07f,.115f,.12f),new(chin+.03f,.131f,.14f));
        m.M09Shell(skin,look.Lean?6:8,new(chin,.115f,.135f,0,-.035f),new(eye-.05f,.234f,.206f,0,-.018f),new(eye+.022f,.273f,.249f),new(eye+.108f,.233f,.211f),new(eye+.142f,.155f,.157f));
        if(!look.Lean) {
            m.M09Oval(skin,0,eye-.024f,-.123f,.053f,.070f,.070f);
            foreach(float x in M09EyeCenters) {
                m.M09Tile("423c35",x,eye+.001f,-.122f,.026f,.014f,.013f);
                m.M09Oval(skin,x*2.58f,eye-.024f,0,.040f,.072f,.050f);
            }
        }
        M09Eyewear(m,frame,look,eye);
        M09Coiffure(m,look,eye);
        M09Clothes(m,plaid,look,seated,shift,torsoOnly);
        if(!torsoOnly) M09Shoes(m,look,seated);
        return M09FinishClothed(m,plaid,frame,look);
    }
    private static void M09Eyewear(M09Sculpt m,M09Sculpt frame,M09Look look,float eye)
    {
        bool shades=look.Skin?.Sunglasses==true;
        if(!(look.Skin?.Sunglasses ?? (look.Glasses && !look.Lean)))return;
        var rim=frame ?? m;
        string rimColor=shades?M09Hex(look.Skin.Frame,"464c50"):"464c50";
        float z=shades?-.161f:-.132f;
        foreach(float x in M09LensCenters) {
            if(shades)m.M09Tile(M09Hex(look.Skin.Lens,"182129"),x,eye+.002f,z+.006f,.09f,.043f,.012f);
            foreach(float dy in M09LensRows)rim.M09Tile(rimColor,x,eye+dy,z,.101f,.012f,.014f);
            foreach(float dx in M09LensColumns)rim.M09Tile(rimColor,x+dx,eye+.002f,z,.012f,.043f,.014f);
            rim.M09Tile(shades?rimColor:"554c47",x*1.95f,eye+.017f,-.061f,.011f,.016f,.142f);
        }
        rim.M09Tile(shades?rimColor:"544b44",0,eye+.012f,z,.042f,.012f,.018f);
    }
    // Small figures in a crowded hall: retain garment hem, hair outline, stride
    // and two shoe tips. Bevels, ears, lanyards and facial details use the close mesh.
    private Mesh M09DistantFigure(M09Sculpt m,M09Sculpt plaid,M09Sculpt frame,M09Look look,bool seated)
    {
        float s=seated?-.12f:0;
        string skin=Skin[look.Pigment],hair=look.Silver?"b6b5a9":Hair[(int)look.Hair],pants=M09Hex(look.Skin?.Pants,look.Cut==M09Cut.Suit?"454958":"576669");
        m.M09Shell(skin,4,new(.38f+s,.133f,.145f),new(.46f+s,.254f,.230f),new(.61f+s,.238f,.210f));
        if(look.Hair!=M09Haircut.Bare) {
            m.M09Shell(hair,5,new((look.Hair==M09Haircut.Bob?.351f:.55f)+s,.263f,.181f,0,.043f),new(.60f+s,look.Hair==M09Haircut.Curls?.336f:.282f,.26f),new(.669f+s,.184f,.16f));
            if(look.Hair==M09Haircut.Tail)m.M09Tile(hair,0,.46f+s,.148f,.092f,.20f,.092f);
        }
        M09Eyewear(m,frame,look,.505f+s);
        bool suit=look.Cut==M09Cut.Suit;
        var cloth=!suit ? plaid ?? m : m;
        cloth.M09Shell(M09Dye,4,new(-.18f+s,.34f,.23f),new(.20f+s,.407f,.262f),new(.331f+s,.244f,.188f));
        if(look.Cut==M09Cut.Skirt)m.M09Shell("685d6d",4,new(-.42f+s,.42f,.27f),new(-.12f+s,.29f,.23f));
        if(suit || look.Cut==M09Cut.Shirt)(suit ? plaid ?? m : m).M09Shell(M09Hex(look.Skin?.Shirt,"d7c8aa"),4,new(.099f+s,.043f,.012f,0,-.134f),new(.278f+s,.136f,.028f,0,-.119f));
        if(look.Skin?.Tie is { A:>0 } tie)m.M09Tile(tie.ToHtml(false),0,.172f+s,-.143f,.032f,.146f,.015f);
        if(look.Cut==M09Cut.Hood)m.M09Tile(M09Dye,0,.24f+s,.109f,.271f,.146f,.131f);
        foreach(int side in M09Sides) {
            float x=side*.203f,z=seated?-.193f:-.032f;
            cloth.M09Shell(M09Dye,4,new(-.052f+s,.093f,.111f,x,z),new(.217f+s,.125f,.136f,x*.96f));
            m.M09Lift=side>0?1:0;m.M09Tile(skin,x,-.101f+s,z,.09f,.111f,.099f);m.M09Lift=0;
            m.M09Weight=seated?0:side;x=side*.096f;z=seated?-.23f:side*.05f;float bottom=seated?-.56f:-.754f;
            if(seated)m.M09Tile(pants,x,-.174f,-.114f,.154f,.151f,.31f);
            m.M09Shell(pants,4,new(bottom+.088f,.117f,.133f,x,z),new(-.168f,.153f,.176f,x,seated?z:0));
            m.M09Tile("524c43",x,bottom+.05f,z-.042f,.15f,.10f,.236f);
        }
        return M09FinishClothed(m,plaid,frame,look);
    }

    private void M09Coiffure(M09Sculpt m,M09Look look,float eye)
    {
        string ink=look.Silver?"b6b5a9":Hair[((int)look.Hair+look.Pigment)%Hair.Length];
        switch(look.Hair) {
            case M09Haircut.Bare:
                m.M09Oval(look.Silver?"92938e":"615347",0,eye+.03f,.086f,.255f,.099f,.125f); break;
            case M09Haircut.Bob:
                m.M09Shell(ink,8,new(eye-.224f,.325f,.184f,0,.098f),new(eye+.03f,.322f,.245f,0,.065f),new(eye+.128f,.282f,.244f),new(eye+.157f,.174f,.166f));
                m.M09Oval(ink,-.108f,eye-.037f,-.043f,.085f,.284f,.149f);break;
            case M09Haircut.Tail:
                m.M09Oval(ink,0,eye+.098f,.018f,.29f,.17f,.26f);
                m.M09Shell(ink,6,new(eye-.168f,.056f,.068f,0,.195f),new(eye-.07f,.116f,.127f,0,.21f),new(eye+.063f,.097f,.100f,0,.161f));
                m.M09Oval("ba814f",0,eye+.06f,.146f,.111f,.046f,.08f);break;
            case M09Haircut.Curls:
                m.M09Oval(ink,0,eye+.102f,.018f,.324f,.204f,.30f);
                for(int j=0;j<(look.Lean?4:7);j++){float a=j*Mathf.Tau/(look.Lean?4:7);m.M09Oval(ink,.119f*MathF.Sin(a),eye+.08f+.024f*(j%2),.11f*MathF.Cos(a),.123f,.14f,.122f,5);}break;
            default:
                m.M09Shell(ink,8,new(eye+.048f,.268f,.236f,0,.011f),new(eye+.111f,.290f,.25f,-.012f,-.014f),new(eye+.177f,.181f,.159f,-.042f,-.017f));
                m.M09Oval(ink,-.107f,eye+.04f,-.066f,.063f,.126f,.126f);break;
        }
    }
    private void M09Clothes(M09Sculpt m,M09Sculpt plaid,M09Look look,bool seat,float shift,bool torsoOnly)
    {
        var cut=look.Cut;string cloth=M09Dye, skin=Skin[look.Pigment];float hip=seat?-.12f:-.21f, shoulder=.28f+shift;
        bool hood=cut==M09Cut.Hood || look.Winter, suit=cut==M09Cut.Suit;
        float width=hood?.43f:suit?.416f:.377f;
        var shell=!suit ? plaid ?? m : m;
        shell.M09Shell(cloth,6,new(hip,hood?.40f:.345f,.256f),new(hip+.1f,.334f,.245f),new(shoulder-.04f,width,.265f),new(shoulder+.036f,.268f,.224f),new(shoulder+.066f,.143f,.150f));
        if(suit || cut==M09Cut.Shirt) {
            var insert=suit ? plaid ?? m : m;
            insert.M09Shell(M09Hex(look.Skin?.Shirt,suit?"dacdb8":"d4c5a4"),4,new(shoulder-.17f,.035f,.022f,0,-.135f),new(shoulder+.035f,.183f,.045f,0,-.111f));
            var tie=look.Skin?.Tie;
            if(tie is { A:>0 } || (suit && tie==null))m.M09Shell(M09Hex(tie,"925949"),4,new(shoulder-.147f,.031f,.020f,0,-.15f),new(shoulder-.033f,.044f,.022f,0,-.149f),new(shoulder+.006f,.028f,.023f,0,-.143f));
            else if(!suit)m.M09Tile("ab9f83",.103f,shoulder-.116f,-.115f,.064f,.064f,.028f);
        } else if(hood) {
            m.M09Oval(cloth,0,shoulder+.035f,.106f,.32f,.196f,.209f);
            m.M09Tile("ded2b9",-.034f,shoulder-.03f,-.129f,.012f,.127f,.02f);
            m.M09Tile("ded2b9",.034f,shoulder-.023f,-.129f,.012f,.114f,.02f);
            m.M09Tile("586864",0,hip+.125f,-.134f,.174f,.085f,.023f);
        } else if(cut==M09Cut.Tee) {
            m.M09Shell("e5d6ae",6,new(shoulder+.049f,.158f,.153f),new(shoulder+.073f,.137f,.145f));
            m.M09Tile("dac08e",0,shoulder-.1f,-.137f,.165f,.042f,.022f);
        }
        if(look.Badge){m.M09Tile("bf8e49",.092f,shoulder-.087f,-.137f,.017f,.195f,.014f);m.M09Tile("e4d8bb",.092f,shoulder-.198f,-.142f,.065f,.075f,.019f);}
        if(!torsoOnly) foreach(int side in M09Sides) {
            float x=side*.20f;float elbow=shoulder-.207f;float wrist=seat?elbow-.004f:elbow-.153f;
            float z=seat?-.235f:side*.06f-.044f;
            shell.M09Shell(cloth,5,new(elbow,.112f,.128f,x*1.10f,-.04f),new(shoulder-.04f,.15f,.167f,x),new(shoulder+.017f,.101f,.12f,x*.90f));
            var cuff=cut==M09Cut.Tee?m:shell;
            cuff.M09Lift=side>0?.46f:0;
            cuff.M09Shell(cut==M09Cut.Tee?skin:cloth,5,new(wrist,.087f,.098f,x,z),new(elbow+.04f,.113f,.133f,x*1.1f,-.044f));
            cuff.M09Lift=0;
            m.M09Lift=side>0?1:0;
            m.M09Oval(skin,x,wrist-.035f,z-.011f,.098f,.121f,.09f);
            m.M09Lift=0;
        }
        if(cut==M09Cut.Skirt)m.M09Shell("5c596c",8,new(seat?hip-.207f:hip-.314f,.472f,seat?.434f:.303f,0,seat?-.085f:0),new(hip+.037f,.302f,.235f));
    }
    private void M09Shoes(M09Sculpt m,M09Look look,bool seated)
    {
        string trouser=M09Hex(look.Skin?.Pants,look.Cut==M09Cut.Suit?"434852":look.Cut==M09Cut.Skirt?"72635a":"51656b");
        foreach(int side in M09Sides) {
            float x=side*.098f,z=seated?-.246f:side*.054f;
            float bottom=seated?-.55f:-.754f;
            m.M09Weight=seated?0:side;
            if(seated)m.M09Shell(trouser,4,new(-.25f,.149f,.342f,x,-.134f),new(-.107f,.168f,.333f,x,-.129f));
            m.M09Shell(trouser,look.Lean?4:6,new(bottom+.092f,.116f,.136f,x,z),new(bottom+.27f,.149f,.161f,x,z+.012f),new(seated?-.163f:-.18f,.173f,.197f,x,seated?z:0));
            m.M09Oval(look.Cut==M09Cut.Suit?"403c39":"56524c",x,bottom+.066f,z-.042f,.153f,.123f,.244f);
            m.M09Tile(look.Cut==M09Cut.Suit?"55483f":"baad96",x,bottom+.015f,z-.045f,.145f,.03f,.223f);
        }
        m.M09Weight=0;
    }
}
