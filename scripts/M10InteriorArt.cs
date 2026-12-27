using Godot;

internal sealed partial class OfficeFurnitureModels
{
    // Open rings keep the interior visible through handles, guards and gimbals.
    private void M10Hoop(Vector3 center, Vector3 u, Vector3 v, float gauge, Color color, int segments=12)
    {
        var last=center+u;
        for(int i=1;i<=segments;i++) {
            float a=Mathf.Tau*i/segments;
            var next=center+u*Mathf.Cos(a)+v*Mathf.Sin(a);
            Beam(last.X,last.Y,last.Z,next.X,next.Y,next.Z,gauge,color);
            last=next;
        }
    }

    private void M10ConeLamp()
    {
        // Adjustable reading arm and a second, low task light.
        M10Branch(new(0,71,0),new(-20,82,1),3,2,Gold);
        Turn(-20,67,1,16,13,4,Pine);
        Turn(-20,66,1,2,12,12,Paper);
        Disc(0,73,3,4,3,Oak);
        Beam(18,99,0,18,82,0,1.4f,Gold);
        Bud(18,80,0,3,4,3,Gold);
        Turn(0,3,0,5,17,10,Cedar);
    }
    private void M10PaperLantern()
    {
        // Overlapping flared pleats give the paper body a scalloped cross section.
        for(int ring=0;ring<6;ring++) {
            float r=22+4*Mathf.Sin((ring+.5f)*Mathf.Pi/6);
            Turn(0,23+ring*7,0,4,r-3,r,Paper,12);
            Turn(0,27+ring*7,0,3,r,r-3,Oak,12);
        }
        // Dark bentwood carrying frame spans the light paper body.
        foreach(int side in Signs) {
            M10Branch(new(side*18,3,0),new(side*28,41,0),2.6f,2.6f,Cedar);
            M10Branch(new(side*28,41,0),new(side*15,82,0),2.6f,2.6f,Cedar);
            M10Branch(new(side*15,82,0),new(0,91,0),2.6f,2.6f,Cedar);
        }
        M10Hoop(new(0,84,0),new(9,0,0),new(0,11,0),2,Cedar);
        for(int i=0;i<3;i++) { float a=i*Mathf.Tau/3; M10Branch(new(17*Mathf.Cos(a),0,17*Mathf.Sin(a)),new(9*Mathf.Cos(a),16,9*Mathf.Sin(a)),2.4f,2,Cedar); }
    }
    private void M10TripodLamp()
    {
        foreach(int side in Signs) {
            Beam(side*19,97,-3,side*19,79,-3,3,Iron);
            Beam(side*19,79,-3,0,76,-3,3,Iron);
            Disc(side*17,96,-3,4,4,Gold);
            var c=new Vector3(side*17,96,26);
            var u=new Vector3(side*4,0,9); var v=Vector3.Up*13;
            Loft(Corners(c,u,v),Corners(c+new Vector3(side,0,0),u,v),Ink);
        }
        Box(0,112,23,31,2,14,Ink);
        Box(0,79,23,27,2,13,Ink);
        for(int j=0;j<3;j++) {float a=j*Mathf.Tau/3; M10Branch(new(14*Mathf.Cos(a),35,14*Mathf.Sin(a)),new(0,28,0),2,2,Iron);}
    }
    private void M10Beacon()
    {
        Turn(0,49,0,4,21,21,Paper,12);
        M10Hoop(new(0,60,0),new(20,0,0),new(0,0,20),2,Iron);
        for(int rail=0;rail<8;rail++) {float a=rail*Mathf.Tau/8; Turn(20*Mathf.Cos(a),52,20*Mathf.Sin(a),8,1,1,Iron,5);}
        Disc(0,22,15,4,2,Iron);
        Turn(0,82,0,9,2,0,Gold);
    }
    private void M10StripedMat()
    {
        foreach(int sign in Signs) {
            Box(sign*31,1.5f,0,5,.5f,45,Ink);
            for(int j=0;j<7;j++) Box(sign*38,1,j*6-18,5,.7f,2,Paper);
        }
        for(int i=-2;i<=2;i++) Box(i*10,1.5f,0,4,.4f,11,Oak);
    }
    private void M10CheckerMat()
    {
        for(int sign=-1;sign<=1;sign+=2) {
            Box(0,1,sign*34,69,.8f,2,Ink);
            Box(sign*34,1,0,2,.8f,69,Ink);
            for(int i=0;i<4;i++) Turn(sign*(24-i*16),2,sign*24,1,4.8f,4.8f,i%2==0?Cedar:Gold,8);
        }
    }
    private void M10RoundRug()
    {
        for(int ray=0;ray<12;ray++) {
            float a=ray*Mathf.Tau/12;var radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            var tangent=new Vector3(-radial.Z,0,radial.X);
            Vector3 center=Vector3.Up*2.2f+radial*21;
            Loft(Corners(center,radial*4+tangent*2,radial*4-tangent*2),Corners(center+Vector3.Up*.35f,radial*4+tangent*2,radial*4-tangent*2),ray%2==0?Paper:Gold);
        }
        Turn(0,2.1f,0,1,7,7,Rust,8);
    }
    private void M10FringeRunner()
    {
        foreach(int side in Signs) {
            Box(side*18,1.2f,0,1.8f,.7f,64,Oak);
            for(int i=-2;i<=2;i++) {
                var c=new Vector3(side*10,1.8f,i*11);
                var u=new Vector3(2,0,2); var v=new Vector3(-2,0,2);
                Loft(Corners(c,u,v),Corners(c+Vector3.Up*.4f,u,v),Paper);
            }
        }
    }
    private void M10Trophy()
    {
        Turn(0,12,0,4,16,15,Ink,8);
        Turn(0,24,0,6,7,5,Gold,8);
        foreach(int side in Signs) {
            M10Hoop(new(side*19,46,0),new(7,0,0),new(0,9,0),2.6f,Gold);
            Beam(side*14,46,3,side*15,27,5,3,side>0?Lake:Rust);
        }
        Disc(0,39,14,5,2,Paper,6);
    }
    private void M10PixelHeart()
    {
        // Backlit stepped outline repeats the silhouette one pixel larger.
        int[] widths={14,30,46,62,62};
        for(int row=0;row<widths.Length;row++) Box(0,16+row*8,-4,widths[row],10,8,Plum);
        foreach(int side in Signs) Box(side*16,56,-4,22,14,8,Plum);
        Box(0,0,0,49,3,31,Ink);
        Box(12,36,5,8,8,2,Rust); Box(5,27,5,8,8,2,Rust);
    }
    private void M10Rocket()
    {
        for(int wing=0;wing<3;wing++) {
            float a=wing*Mathf.Tau/3;var r=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));var t=new Vector3(-r.Z,0,r.X)*1.8f;
            var root=r*8+Vector3.Up*39; var toe=r*22+Vector3.Up*8;var heel=r*9+Vector3.Up*13;
            Loft(new[]{root-t,toe-t,heel-t},new[]{root+t,toe+t,heel+t},Rust);
        }
        Turn(0,48,0,4,11,11,Iron,8);
        Disc(0,43,10,4,3,Mint,8);
        Turn(0,6,0,9,7,4,Ink,8);
    }
    private void M10Globe()
    {
        M10Hoop(new(0,51,0),new(27,8,0),new(-7,24,0),2.8f,Gold,18);
        M10Hoop(new(0,50,0),new(22,0,0),new(0,3,22),1.4f,Paper,16);
        Disc(-5,48,20,5,1,Leaf,5); Disc(9,56,18,6,1,Leaf,7);
        Turn(0,4,0,6,16,10,Cedar,10);
    }
    private void M10PaperBoat()
    {
        // Wave crests and a raised wedge of blue water frame the folded paper.
        Box(0,4,0,60,3,33,Lake);
        for(int i=-1;i<=1;i++) {
            Beam(i*15-5,8,12,i*15,9,14,2,Mint);
            Beam(i*15,9,14,i*15+6,8,11,2,Mint);
        }
        Beam(-29,22,.4f,0,16,12.4f,1.4f,Oak);
        Beam(0,16,12.4f,29,22,.4f,1.4f,Oak);
    }
    private void M10CatFigure()
    {
        Turn(0,0,0,4,23,22,Rust,10);
        Bud(-11,2,9,6,6,5,Paper); Bud(10,2,9,6,6,5,Paper);
        Disc(-5,14,13,7,3,Gold,10); Box(-5,11,17,2,7,1,Cedar);
        foreach(int sign in Signs) {
            Beam(sign*6,31,12,sign*13,32,10,1.4f,Cedar);
            Bud(sign*7,38,-5,7,6,6,sign<0?Rust:Ink);
        }
        M10Branch(new(-9,6,-2),new(-19,16,-8),4,3,Rust);
    }
    private void M10MountainDiorama()
    {
        for(int tree=0;tree<7;tree++) {
            float x=-25+tree*8,z=14-(tree%2)*4;
            Turn(x,8,z,8+tree%3*3,4,0,Pine,5);
        }
        M10Branch(new(-30,8,-8),new(-23,9,3),2,2,Lake,4);
        M10Branch(new(-23,9,3),new(1,9,16),2,3,Lake,4);
        Turn(23,8,-10,27,12,2,Sage,6);
        Turn(23,32,-10,7,4,0,Paper,6);
    }
    private void M10FilmSlate()
    {
        Disc(-20,40,4,4,2,Iron,8); Disc(-20,40,6,2,1,Gold,6);
        foreach(int x in new[]{-15,-4,9})Box(x,7,3,1,9,1,Paper);
        Box(0,15,3,40,1,1,Paper);
        for(int i=0;i<7;i++) Box(-14+i*4,2,14,2,1,3,Gold);
        for(int sign=-1;sign<=1;sign+=2) Beam(sign*17,3,-10,sign*17,22,-3,3,Cedar);
    }
    private void M10Crate()
    {
        foreach(int side in Signs) {
            Beam(-24,6,side*23,24,31,side*23,4,Cedar);
            for(int i=0;i<3;i++) Disc(side*24,9+i*10,22,1.6f,1,Iron,6);
        }
        for(int i=0;i<4;i++) Turn(-13+i%2*18,4,-8+i/2*15,25,5,6,i==1?Lake:Pine,8);
    }
    private void M10Suitcases()
    {
        for(int i=0;i<3;i++) {
            int x=i%2==0?-2:3,y=i*16,w=62-i*7,d=42-i*4;
            Box(x,y+11,0,w+.5f,1.2f,d+1,Ink);
            foreach(int sign in Signs) {
                Box(x+sign*(w/2-3),y+11,d/2,6,5,4,Cedar);
                Box(x+sign*w/4,y+9,d/2+1,5,4,2,Paper);
            }
        }
        M10Hoop(new(0,49,0),new(7,0,0),new(0,5,0),2,Cedar,8);
    }
    private void M10UmbrellaStand()
    {
        M10Branch(new(-3,34,1),new(-14,65,1),2,7,Plum,7);
        M10Branch(new(-14,65,1),new(-17,76,1),2,2,Oak);
        M10Hoop(new(-14,76,1),new(4,0,0),new(0,4,0),2,Oak,8);
        for(int slat=0;slat<8;slat++) {float a=slat*Mathf.Tau/8; M10Branch(new(14*Mathf.Cos(a),3,14*Mathf.Sin(a)),new(17*Mathf.Cos(a),29,17*Mathf.Sin(a)),1.4f,1.4f,Gold,5);}
    }
    private void M10CoatTree()
    {
        // A brimmed hat and draped scarf show the purpose of the branching hooks.
        Turn(18,99,3,3,14,14,Oak,10); Turn(18,102,3,9,9,7,Cedar,10);
        Box(-14,64,8,7,37,4,Rust); Box(-10,78,5,6,23,4,Rust);
        for(int i=0;i<3;i++)Box(-14,66+i*5,10,7,2,1,Gold);
        for(int i=0;i<3;i++){float a=i*Mathf.Tau/3;M10Branch(new(0,18,0),new(22*Mathf.Cos(a),3,22*Mathf.Sin(a)),4,3,Cedar);}
    }
    private void M10RecordBin()
    {
        Disc(4,40,-2,18,2,Ink,14);Disc(4,40,0,6,2,Gold,10);
        Disc(-7,43,-12,17,2,Iron,14);Disc(-7,43,-10,5,2,Coral,8);
        foreach(int s in Signs)Box(s*22,4,0,4,6,44,Ink);
        Box(0,14,25,23,6,2,Oak);
    }
    private void M10Parcels()
    {
        Box(-8,52,-3,31,10,25,Paper);
        Box(-8,62,-3,3,1,25,Rust); Box(-8,62,-3,31,1,2,Rust);
        M10Hoop(new(-12,64,-3),new(4,0,0),new(0,1,3),1.4f,Cedar,7);
        M10Hoop(new(-4,64,-3),new(4,0,0),new(0,1,3),1.4f,Cedar,7);
        Box(17,6,22,14,9,1,Paper);
    }
    private void M10StepStool()
    {
        foreach(int side in Signs) {
            M10Branch(new(side*23,25,-15),new(side*23,59,-18),2,2,Iron);
            for(int j=0;j<3;j++) Box(0,side<0?24:43,(side<0?4:-18)+j*5,45,1.3f,2,Iron);
        }
        Beam(-23,59,-18,23,59,-18,4,Oak);
    }
    private void M10FoldingScreen()
    {
        for(int i=0;i<3;i++) {
            int x=(i-1)*23,tilt=i==1?-1:1;
            for(int side=-1;side<=1;side+=2) {
                Beam(x-10,76,-tilt*5+3,x,89,3,2,Oak);
                Beam(x,89,3,x+side*10,76,side*tilt*5+3,2,Oak);
            }
            Beam(x,18,3,x,75,3,1.8f,Cedar);
            Bud(x,92,0,4,7,3,Gold);
        }
    }
}
