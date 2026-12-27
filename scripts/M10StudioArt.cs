using Godot;

internal sealed partial class OfficeFurnitureModels
{
    private void M10Workstation()
    {
        // Cantilever arms and a slatted, padded back face the aisle.
        foreach(int side in Signs) {
            Beam(side*22,24,27,side*26,44,31,3,Iron);
            Box(side*26,43,27,5,4,20,Ink);
            Box(side*17,37,47,4,18,3,Iron);
        }
        Box(0,55,46,39,8,5,Sage);
        Box(0,48,-41,68,6,9,Iron);
        Box(-32,43,-12,16,15,22,Cedar);
        Box(-32,51,0,9,2,2,Gold);
    }
    private void M10Mailbox()
    {
        // Pitched weather hood, envelope peeking from the slot and mail collection door.
        foreach(int side in Signs) {
            var c=new Vector3(side*14,108,0); var u=new Vector3(15,-side*9,0); var v=Vector3.Back*23;
            Loft(Corners(c,u,v),Corners(c+Vector3.Up*3,u,v),Rust);
        }
        Box(0,65,19,39,15,2,Cedar);Disc(15,73,21,2,2,Gold);
        Box(-4,86,20,20,8,2,Paper);
        Beam(-14,93,21,-4,88,21,1.4f,Oak); Beam(-4,88,21,6,93,21,1.4f,Oak);
    }
    private void M10SnackCart()
    {
        // A striped canvas hood turns the plain trolley into a food kiosk.
        foreach(int side in Signs) Beam(side*31,57,-15,side*31,103,-15,3,Cedar);
        for(int stripe=0;stripe<7;stripe++) {
            float x=(stripe-3)*10;var c=new Vector3(x,101,-1);
            var u=Vector3.Right*5; var v=new Vector3(0,-5,21);
            Loft(Corners(c,u,v),Corners(c+Vector3.Up*2,u,v),stripe%2==0?Rust:Paper);
            Box(x,91,20,10,6,2,stripe%2==0?Rust:Paper);
        }
        foreach(int side in Signs)Disc(side*28,9,22,8,3,Iron);
    }
    private void M10Jukebox()
    {
        M10Hoop(new(0,90,22),new(26,0,0),new(0,25,0),3,Mint,18);
        M10Hoop(new(0,91,24),new(17,0,0),new(0,16,0),2,Gold,14);
        for(int side=-1;side<=1;side+=2) {
            Beam(side*26,90,22,side*26,12,22,3,Mint);
            Beam(side*16,22,24,-side*14,54,24,3,Gold);
        }
        Box(0,62,23,38,5,6,Iron);
        for(int i=0;i<6;i++)Box(-14+i*5.5f,63,27,3,3,2,Paper);
    }
    private void M10ClawMachine()
    {
        // Crown marquee and overhead X/Y carriage. Open cage preserves the prizes.
        Disc(0,126,-6,15,9,Lake,14);Disc(0,126,3,10,2,Gold,10);
        foreach(int side in Signs) {
            Beam(side*23,111,-17,side*23,111,17,3,Iron);
            Box(side*30,6,27,4,35,3,Gold);
        }
        Box(0,110,3,49,4,4,Iron); Box(7,105,3,11,6,8,Oak);
        foreach(int x in new[]{-20,-14})Bud(x,68,4,3,7,3,Coral);
        Disc(19,27,27,4,2,Gold,8);
    }
    private void M10WaterCooler()
    {
        for(int ring=0;ring<3;ring++)Turn(0,75+ring*9,0,3,17,17,Mint,12);
        Box(0,7,19,32,23,2,Sage);
        for(int i=0;i<4;i++)Box(0,10+4*i,21,22,1.8f,2,Iron);
        Turn(23,30,-2,30,5,5,Iron,8);
        for(int cup=0;cup<4;cup++)Turn(23,57+cup*2,-2,3,4,6,Paper,8);
    }
    private void M10TeaStand()
    {
        M10Hoop(new(-11,65,-3),new(12,0,0),new(0,13,0),2.8f,Cedar);
        Turn(-10,47,2,2,20,20,Oak,8);
        M10Branch(new(8,47,-11),new(8,63,-11),6,6,Rust,8);
        Turn(8,63,-11,2,7,7,Gold,8);
        Box(0,12,-2,57,3,32,Cedar);
        for(int i=0;i<4;i++) Turn(13,15+i*2,-2,2,8,8,Paper,8);
    }
    private void M10Armchair()
    {
        foreach(int side in Signs) {
            var basePoint=new Vector3(side*30,48,-21);
            var top=basePoint+new Vector3(side*6,36,-5);
            Loft(Corners(basePoint,Vector3.Right*5,Vector3.Back*10),Corners(top,Vector3.Right*4,Vector3.Back*8),Pine);
            Beam(side*32,54,-21,side*32,54,26,5,Oak);
            Box(side*26,14,31,6,9,5,Oak);
        }
        for(int i=0;i<4;i++)Box(-21+i*14,57,-16,2,16,2,Sage);
    }
    private void M10EspressoBar()
    {
        Turn(28,86,-1,17,5,12,Cedar,10); Turn(28,103,-1,4,12,12,Iron,10);
        M10Hoop(new(-5,109,-4),new(18,0,0),new(0,0,9),2,Gold);
        Disc(-5,100,11,5,2,Paper);Beam(-7,98,13,-4,103,13,1.3f,Ink);
        foreach(int sign in Signs) {
            Beam(-5+sign*12,91,5,-5+sign*17,90,13,2.5f,Ink);
            Box(sign*19,9,24,29,31,2,Oak);
            Box(sign*19,34,26,13,2.5f,2,Iron);
        }
    }
    private void M10PartsDrawers()
    {
        // Sliding bins and angled fronts leave real dark gaps behind the open drawers.
        for(int i=0;i<3;i++) {
            int x=(i-1)*19,y=5+i*18;
            Box(x,y,26,17,3,16,Iron);Box(x,y,34,17,12,2,Accents[i]);
            foreach(int side in Signs)Box(x+side*7.5f,y,26,2,10,14,Sage);
            Box(x,y+7,36,8,2,1,Paper);
        }
        Box(0,82,-14,60,18,4,Iron);
        for(int i=0;i<4;i++) Disc(-22+i*14,91,-11,4,3,i%2==0?Gold:Lake,8);
    }
    private void M10DebugTerminal()
    {
        Box(0,84,-18,59,5,30,Ink);
        Box(-1,106,-9,50,4,24,Sage);
        foreach(int sign in Signs)Box(sign*21,76,7,2,26,2,Sage);
        Box(0,41,-16,56,4,19,Iron);
        Box(0,45,-16,44,13,17,Paper);
        Box(-6,51,-6,21,2,2,Iron);
        for(int i=0;i<4;i++) Box(-12+i*8,71,17,6,1.5f,6,Paper);
    }
    private void M10BuildRack()
    {
        foreach(int side in Signs) {
            Box(side*26,9,25,3,96,4,Sage);
            for(int row=0;row<6;row++)Box(side*21,14+row*15,27,3,7,3,Paper);
        }
        for(int i=0;i<2;i++) {
            float z=(i-.5f)*23;Turn(0,112,z,3,10,10,Ink,10);
            for(int j=0;j<3;j++)Box(0,115,z+(j-1)*4,14,1,1.5f,Sage);
        }
        Box(0,111,-18,43,8,6,Iron);
    }
    private void M10TestBench()
    {
        Box(0,101,-20,79,4,12,Oak);
        Box(-18,106,-18,18,9,13,Iron);Disc(-18,110,-11,4,1,Gold);
        for(int i=0;i<3;i++) {
            float x=-27+i*8;Turn(x,67,22,6,3,3,Iron,7);
            M10Branch(new(x,74,22),new(x+2,83,16),1.2f,1.2f,i==1?Coral:Gold);
        }
        Box(0,25,-1,69,4,41,Iron);Box(19,29,1,24,13,17,Rust);
    }
    private void M10PigmentCart()
    {
        Turn(-19,62,-16,19,5,6,Iron,8);
        for(int i=0;i<5;i++) {
            var start=new Vector3(-19,78,-16);var end=start+new Vector3((i-2)*3,18+(i%2)*6,i%3*3);
            M10Branch(start,end,1.3f,1.2f,Oak,5);M10Branch(end,end+Vector3.Up*7,2.6f,.5f,Accents[i],5);
        }
        Box(23,53,0,4,28,30,Paper);
        for(int j=0;j<3;j++) Box(26,63-j*4,4-j*6,2,7,4,Accents[j]);
    }
    private void M10Easel()
    {
        Box(0,104,5,21,5,8,Cedar);Turn(0,109,4,5,3,3,Iron);
        for(int i=0;i<4;i++) {
            var a=new Vector3(-24+i*10,62+i*3,9);var b=a+new Vector3(12,11-i,0);var c=a+new Vector3(16,-2,0);
            Loft(new[]{a,b,c},new[]{a+Vector3.Back,b+Vector3.Back,c+Vector3.Back},i%2==0?Pine:Sage);
        }
        for(int i=0;i<3;i++) Turn(-21+i*8,48,13,5,3,3,Accents[i],6);
    }
    private void M10LightTable()
    {
        foreach(int side in Signs) {
            Box(side*29,37,0,13,5,42,Iron); Disc(side*29,60,28,5,3,Gold);
        }
        // Articulated copy holder behind the tracing pane.
        Beam(23,68,-22,23,86,-22,3,Iron); Box(14,84,-22,32,21,2,Cedar);
        Box(14,86,-20,26,17,1,Paper);Box(14,102,-19,9,3,2,Iron);
        for(int i=0;i<3;i++)Box(-15+i*9,72,0,5,1,11,Sage);
    }
    private void M10PenDisplay()
    {
        Beam(-24,68,-14,-24,88,-21,3,Iron);
        Disc(-24,88,-21,5,3,Gold);
        Box(30,67,13,8,4,21,Ink);Turn(30,71,15,6,3,3,Iron);
        M10Branch(new(30,76,15),new(32,90,14),1.3f,.7f,Plum,5);
        // A stylus curve follows the actual display plane.
        for(int i=0;i<5;i++) {
            float z=-11+i*4,y=96-(z+11)*.875f;
            Beam(-16+i*5,y+2,z,-11+i*5,y-1.5f,z+4,2.8f,i<3?Mint:Gold);
        }
    }
    private void M10Microphone()
    {
        M10Hoop(new(16,108,0),new(10,0,0),new(0,0,9),2,Gold);
        foreach(int side in Signs)Beam(16+side*10,108,0,16+side*4,98,0,2,Iron);
        for(int i=0;i<3;i++)Turn(16,109+i*3,0,1.5f,6.3f,6.3f,Sage,8);
        M10Branch(new(14,101,-2),new(1,69,-3),1.4f,1.4f,Ink);
        M10Branch(new(1,69,-3),new(2,5,-3),1.4f,1.4f,Ink);
    }
    private void M10MonitorSpeaker()
    {
        foreach(int side in Signs) {
            Box(side*23,44,-1,4,61,37,Cedar);
            Disc(side*12,96,22,3,2,Iron,7);
        }
        M10Hoop(new(0,65,26),Vector3.Right*13,Vector3.Up*13,1.8f,Ink,14);
        Turn(0,36,0,7,17,19,Iron,8);
        for(int i=0;i<4;i++)Box(0,48+i*3,22,30,1.1f,2,Sage);
    }
    private void M10Synthesizer()
    {
        foreach(int s in Signs) {
            Box(s*39,63,0,5,10,45,Cedar);
            Beam(s*26,63,-11,s*22,81,-19,3,Iron);
        }
        Box(0,80,-16,61,5,19,Iron);
        for(int i=0;i<11;i++)Box(-24+i*4.8f,85,-14,4.3f,2,11,Paper);
        for(int i=0;i<8;i++)Box(-22+i*6,87,-17,2,2,6,Ink);
        Box(0,1,11,14,3,17,Iron);Box(0,4,11,6,2,12,Oak);
    }
    private void M10TapeDeck()
    {
        for(int side=-1;side<=1;side+=2) {
            Box(side*32,40,-2,5,57,33,Oak);
            Box(side*10,55,15,15,8,2,Paper);
            Beam(side*10-3,57,17,side*10+2,62,17,1.4f,Ink);
            Disc(side*22,66,17,3,2,Gold);
        }
        Box(0,6,21,41,23,2,Ink);
        for(int i=0;i<3;i++)Box(0,10+i*6,23,34,2,2,Cedar);
    }
    private void M10TokenTable()
    {
        foreach(int side in Signs) {
            Box(side*26,64,0,9,3,22,Cedar);
            for(int j=0;j<3;j++)Turn(side*26,67,-7+j*6,2,2.6f,2.6f,side<0?Gold:Coral,6);
        }
        for(int row=0;row<3;row++)for(int col=0;col<3;col++) if((row+col)%2==0)Box((col-1)*11,64,(row-1)*9,10,.5f,8,Sage);
        Box(0,5,0,40,4,40,Cedar);
    }
    private void M10PinBoard()
    {
        Beam(-22,98,8,0,80,8,1.6f,Rust); Beam(0,80,8,20,96,8,1.6f,Rust);
        Box(0,53,6,79,4,12,Iron);
        for(int i=0;i<3;i++) Box(-24+i*12,57,10,9,2,2,Accents[i]);
        Box(0,112,4,80,5,6,Cedar);
        foreach(int s in Signs) Disc(s*29,5,19,4,2,Ink,7);
    }
    private void M10MapTable()
    {
        foreach(int s in Signs) { Box(s*37,62,0,3,6,58,Oak);Box(0,62,s*28,76,6,3,Oak); }
        Beam(-10,72,12,9,72,12,3,Gold);
        foreach(int x in new[]{-9,7}) Box(x,65,12,2.5f,8,5,Cedar);
        for(int i=0;i<4;i++) Turn(19+i%2*6,67,-12+i/2*7,7+i,3.6f,0,Pine,5);
        Box(0,23,1,68,4,47,Iron);
    }
    private void M10ProofingPress()
    {
        M10Hoop(new(0,112,-2),Vector3.Right*21,Vector3.Back*16,3.5f,Iron,14);
        M10Branch(new(0,112,-2),new(0,112,14),2,2,Gold);
        for(int i=0;i<4;i++)Turn(0,83+i*4,-2,1.8f,4,4,Gold,7);
        Box(0,18,0,56,4,36,Oak);
        for(int i=0;i<3;i++)Box(-6+i,22+i*3,4,30,3,21,i==1?Oak:Paper);
    }
    private void M10ArchiveShelf()
    {
        foreach(int side in Signs)Box(side*34,2,0,4,108,43,Iron);
        Box(0,108,-15,61,17,5,Cedar);
        for(int i=0;i<3;i++) {Turn(-17+i*14,107,-3,14,4,4,Oak,8);Turn(-17+i*14,121,-3,2,4,4,Paper,8);}
        Beam(12,6,23,24,71,23,3,Cedar);Beam(24,6,23,36,71,23,3,Cedar);
        for(int i=0;i<4;i++)Beam(14+i*2.5f,17+i*14,23,26+i*2.5f,17+i*14,23,2.5f,Oak);
    }
    private void M10Microscope()
    {
        Disc(-11,87,3,7,2,Iron,10);Disc(-11,87,5,4,2,Gold,8);
        for(int j=0;j<3;j++){float x=1+j*4; M10Branch(new(x,95,-2),new(x-3,86+j,-2),2.3f,1.5f,Iron);}
        Disc(5,72,3,5,2,Mint);
        Box(20,62,-12,12,14,15,Iron);Turn(20,76,-12,2,4,4,Gold);
        Box(-17,62,13,16,2,9,Paper);
    }
    private void M10SampleCarousel()
    {
        M10Hoop(new(0,60,0),Vector3.Right*30,Vector3.Back*30,2,Gold);
        for(int i=0;i<3;i++){float a=i*Mathf.Tau/3;Beam(30*Mathf.Cos(a),49,30*Mathf.Sin(a),30*Mathf.Cos(a),60,30*Mathf.Sin(a),2,Iron);}
        Turn(0,87,0,20,3,3,Iron);M10Hoop(new(0,110,0),Vector3.Right*7,Vector3.Up*7,2.6f,Gold);
    }
    private void M10ComputeCluster()
    {
        foreach(int side in Signs) {
            M10Branch(new(side*24,79,-9),new(side*24,98,-9),3,3,Iron);
            M10Branch(new(side*24,98,-9),new(0,98,-9),3,3,Iron);
            for(int bay=0;bay<4;bay++)Box(side*23,18+bay*8,25,12,3,3,Ink);
        }
        Box(0,99,-9,18,6,9,Gold);
    }
    private void M10Lectern()
    {
        Box(0,26,-2,32,4,21,Cedar);Box(0,30,-5,21,3,14,Rust);
        foreach(int side in Signs)Beam(0,48,0,side*20,73,7,3,Gold);
        for(int i=0;i<3;i++)Box(-11,85-i*1.2f,1+i*3,13,1,1,Oak);
        Beam(8,88,-4,8,77,15,2,Rust);
    }
    private void M10Orrery()
    {
        M10Hoop(new(0,50,0),Vector3.Right*30,Vector3.Back*25,2,Gold,18);
        M10Hoop(new(0,57,0),new(20,4,0),new(0,0,18),1.6f,Oak,14);
        Turn(0,8,0,4,25,25,Iron,12);
        M10Branch(new(12,13,0),new(22,19,0),2.5f,2.5f,Gold); Bud(22,18,0,3,5,3,Cedar);
    }
    private void M10Arcade()
    {
        foreach(int sign in Signs) {
            var x=sign*29;Vector3[] outline={new(x,55,24),new(x,117,16),new(x,119,-23),new(x,55,-23)};
            var raised=new Vector3[4];for(int i=0;i<4;i++)raised[i]=outline[i]+Vector3.Right*(sign*3);
            Loft(outline,raised,Pine);
            Beam(x,60,24,x,114,16,3,Gold);
        }
        Disc(-15,116,20,4,1,Gold); Box(9,116,20,17,2,1,Pine);
        Box(0,6,25,36,8,3,Iron);Box(0,35,27,5,2,1,Gold);
    }
    private void M10FilmProjector()
    {
        foreach(int x in new[]{-20,13}) {
            M10Hoop(new(x,94,3),Vector3.Right*14,Vector3.Up*14,2,Oak,12);
            for(int i=0;i<3;i++){float a=i*Mathf.Tau/3;Disc(x+7*Mathf.Cos(a),94+7*Mathf.Sin(a),4,3,2,Sage,7);}
        }
        Box(0,18,0,53,3,31,Oak);
        for(int i=0;i<3;i++) Turn(0,21+i*3,1,3,14,14,i==1?Iron:Sage,12);
        Beam(-24,88,4,-16,70,5,1.4f,Rust);
    }
}
