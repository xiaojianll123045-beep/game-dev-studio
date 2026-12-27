using Godot;

internal sealed partial class OfficeFurnitureModels
{
    // Tapered limbs and branches use a ring perpendicular to the growth direction.
    private void M10Branch(Vector3 a, Vector3 b, float baseRadius, float tipRadius, Color tint, int sides=7)
    {
        var axis=(b-a).Normalized();
        var across=(Mathf.Abs(axis.Y)>.94f ? Vector3.Right : Vector3.Up).Cross(axis).Normalized();
        Rings(a,b,across,across.Cross(axis),baseRadius,tipRadius,tint,sides);
    }

    private void M10Cactus()
    {
        // Tall organ pipe with a shorter, forward-leaning pup.
        Turn(-3,66,-2,31,7,6,Pine,9);
        Bud(-3,95,-2,6,7,6,Sage);
        M10Branch(new(8,27,8),new(11,52,12),6,4,Leaf);
        for(int ridge=0;ridge<6;ridge++) {
            float angle=ridge*Mathf.Tau/6;
            var normal=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
            for(int node=0;node<4;node++) {
                var origin=new Vector3(0,34+node*9,0)+normal*7.6f;
                M10Branch(origin,origin+normal*2.8f+Vector3.Up*2,1.5f,0,Paper,3);
            }
        }
        Turn(0,19,0,3,18,19,Oak);
        for(int petal=0;petal<5;petal++) {
            float a=petal*Mathf.Tau/5;
            Bud(-3+Mathf.Cos(a)*4,98,-2+Mathf.Sin(a)*4,3,5,3,Coral);
        }
    }

    private void M10Bamboo()
    {
        for(int stalk=0;stalk<5;stalk++) {
            int x=(stalk-2)*10,z=stalk%2*9-4,h=54+stalk*17%37;
            for(int tier=0;tier<2;tier++) {
                int sign=(stalk+tier)%2==0?-1:1;
                var fork=new Vector3(x,23+h-11-tier*22,z);
                var tip=fork+new Vector3(sign*(12+tier*2),12,4);
                M10Branch(fork,tip,1.8f,.9f,Leaf,5);
                for(int j=0;j<3;j++) {
                    var leaf=fork.Lerp(tip,.45f+j*.25f);
                    Blade(leaf.X,leaf.Y,leaf.Z,leaf.X+sign*(8+j*2),leaf.Y+3-j*3,leaf.Z+(j-1)*7,2.8f,j==1?Sage:Leaf);
                }
            }
        }
        foreach(int sign in Signs) Box(sign*20,0,0,7,24,29,Cedar);
    }

    private void M10PinePad(Vector3 center, float spread, Color tint)
    {
        Bud(center.X,center.Y,center.Z,spread,10,spread*.66f,tint);
        for(int sprig=0;sprig<7;sprig++) {
            float a=sprig*Mathf.Tau/7;
            float x=center.X+Mathf.Cos(a)*spread*.68f,z=center.Z+Mathf.Sin(a)*spread*.48f;
            Bud(x,center.Y+2+(sprig%2)*2,z,spread*.48f,7,spread*.35f,sprig%3==0?Leaf:tint);
        }
    }

    private void M10Bonsai()
    {
        M10Branch(new(-6,14,0),new(-18,32,3),8,5,Cedar);
        M10Branch(new(-18,32,3),new(7,47,-2),5,3,Oak);
        M10Branch(new(5,45,-2),new(15,61,-7),4,2,Cedar);
        M10Branch(new(-16,30,2),new(-27,35,9),4,2,Cedar);
        M10PinePad(new(-25,34,8),16,Pine);
        M10PinePad(new(17,60,-7),19,Pine);
        M10Branch(new(12,58,-5),new(3,68,-4),3.3f,2,Cedar);
        M10PinePad(new(2,67,-4),13,Leaf);
        foreach(int sign in Signs) {
            M10Branch(new(-7,20,0),new(-6+sign*14,14,sign*8),5,1,Cedar);
            Bud(sign*18,12,-6,6,5,4,Sage);
            Box(sign*22,0,0,6,3,29,Ink);
        }
    }

    private void M10Aloe()
    {
        for(int i=0;i<7;i++) {
            float a=(i+.5f)*Mathf.Tau/7,x=Mathf.Cos(a),z=Mathf.Sin(a);
            var foot=new Vector3(3*x,24,3*z);var elbow=new Vector3(15*x,36,15*z);
            var tip=new Vector3(30*x,38+(i%2)*5,30*z);
            var lateral=new Vector3(-z,0,x)*5;
            var ridge=elbow+Vector3.Up*3;
            Triangle(foot,elbow-lateral,ridge,Leaf); Triangle(foot,ridge,elbow+lateral,Sage);
            Triangle(ridge,elbow-lateral,tip,Leaf); Triangle(elbow+lateral,ridge,tip,Sage);
            for(int tooth=0;tooth<3;tooth++) {
                var anchor=(elbow+lateral).Lerp(tip,.15f+tooth*.22f);
                M10Branch(anchor,anchor+lateral*.42f+Vector3.Up,1,0,Paper,3);
            }
        }
        for(int i=0;i<5;i++) {
            float a=i*Mathf.Tau/5;
            Blade(0,25,0,10*Mathf.Cos(a),67-i,10*Mathf.Sin(a),4.5f,i%2==0?Leaf:Sage);
        }
        Turn(0,6,0,3,17,18,Mint);
    }

    private void M10Sunflower()
    {
        // Golden ray florets around a dark seed head. A second, younger flower turns sideways.
        for(int i=0;i<14;i++) {
            float a=i*Mathf.Tau/14,x=Mathf.Cos(a),y=Mathf.Sin(a);
            var root=new Vector3(9*x,85+9*y,1);var middle=new Vector3(16*x,85+16*y,3);
            var tip=new Vector3(22*x,85+22*y,0);var across=new Vector3(-y,x,0)*4;
            var shoulder=root.Lerp(middle,.55f);
            var outline=new[]{root,shoulder+across*.72f,middle+across,tip,middle-across,shoulder-across*.72f};
            var rear=new Vector3[outline.Length];
            for(int j=0;j<outline.Length;j++)rear[j]=outline[j]+Vector3.Forward*1.3f;
            Loft(rear,outline,i%3==0?Oak:Gold);

        }
        Disc(0,85,3,9,3,Ink,12);
        for(int j=0;j<7;j++) { float a=j*Mathf.Tau/7; Disc(5*Mathf.Cos(a),85+5*Mathf.Sin(a),6,1,1,Oak,5); }
        M10Branch(new(0,46,0),new(-15,68,4),2,1.5f,Leaf);
        Bud(-15,65,4,6,10,5,Gold);
        Turn(0,3,0,2,13,13,Sage);
    }

    private void M10MushroomLog()
    {
        // Fallen log lies across the stump. The sawn end faces the aisle.
        var end=new Vector3(16,15,21);var back=new Vector3(-20,18,-17);
        var direction=(end-back).Normalized();
        for(int bark=0;bark<6;bark++) {
            float a=bark*Mathf.Tau/6;
            var offset=new Vector3(-direction.Z*Mathf.Cos(a),Mathf.Sin(a),direction.X*Mathf.Cos(a))*12;
            M10Branch(back+offset,end+offset,2.8f,1.5f,bark%2==0?Oak:Rust,5);
        }
        M10Branch(back,end,14,13,Cedar,10);
        M10Branch(end,end+direction*1.4f,11,11,Oak,10);
        M10Branch(end+direction*1.4f,end+direction*2,6,6,Cedar,9);
        M10Branch(end+direction*2,end+direction*2.5f,4,4,Oak,8);
        for(int i=0;i<3;i++) {
            int x=-12+i*10,z=i%2==0?-2:8,h=38+i*3;
            Turn(x,h-1,z,3,10+i,11+i,Paper,9);
            Turn(x,h+2,z,6,11+i,5+i,i==1?Gold:Rust,9);
            Bud(x-3,h+7,z+1,2,2,2,Paper);
        }
    }

    private void M10Topiary()
    {
        // Clipped foliage pads overlap around each crown, keeping the waist in silhouette.
        for(int i=0;i<7;i++) {
            float a=i*Mathf.Tau/7;
            Bud(17*Mathf.Cos(a),51+(i%2)*3,17*Mathf.Sin(a),12,23,12,i%3==0?Leaf:Pine);
            Bud(12*Mathf.Cos(a+.4f),94,12*Mathf.Sin(a+.4f),10,20,9,i%3==1?Sage:Leaf);
        }
        for(int side=-1;side<=1;side+=2) {
            M10Hoop(new(side*19,22,0),Vector3.Right*6,Vector3.Up*8,2.5f,Gold,10);
        }
        Turn(0,3,0,5,18,16,Iron);
        Turn(0,26,0,3,24,24,Oak);
    }

    private void M10ReedBowl()
    {
        Turn(0,12,0,3,30,32,Sage,14);
        for(int i=0;i<4;i++) {
            float a=i*1.7f;float x=17*Mathf.Cos(a),z=17*Mathf.Sin(a);
            Turn(x,18,z,1,6,6,Leaf,7);
            if(i==1) Bud(x,19,z,4,5,4,Coral);
            Blade(x,18,z,x*1.5f,49+i*4,z*1.35f,3,Sage);
        }
        M10Branch(new(6,18,-4),new(16,72,-6),1.8f,1.4f,Leaf);
        M10Branch(new(16,65,-6),new(17,77,-6),3,2.5f,Rust);
    }
}
