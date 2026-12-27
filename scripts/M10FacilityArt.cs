using Godot;

internal partial class CampusView
{
    private void M10MeterHandle(float x,float y,float z,float width)
    {
        for(int side=-1;side<=1;side+=2) Beam(new(x+side*width/2,y-.04f,z),new(x+side*width/2,y+.13f,z),.042f,.042f,Iron);
        Bevel(x,y+.13f,z,width+.04f,.05f,.055f,Iron);
    }

    private void M10FacilityArchitecture(string id)
    {
        switch (id) {
            case "garage_desk":
                // Perforated tool rail and anglepoise task lamp over the bare board.
                Box(0,1.47f,-.408f,1.30f,.84f,.048f,"896b4f");
                Box(0,1.90f,-.37f,1.36f,.07f,.15f,Cedar);
                for(int i=0;i<3;i++) {
                    Box(.20f+i*.135f,1.44f,-.367f,.042f,.22f,.046f,Iron);
                    Bevel(.20f+i*.135f,1.57f,-.36f,.088f,.093f,.064f,i==1?Brass:Cream);
                }
                Beam(new(-.55f,1,-.25f),new(-.59f,1.42f,-.21f),.04f,.04f,Iron);
                Beam(new(-.59f,1.42f,-.21f),new(-.41f,1.59f,-.12f),.04f,.04f,Iron);
                Piece(Form.Lens,-.40f,1.54f,-.11f,.22f,.12f,.20f,"738777",0,15);
                break;
            case "open_studio":
                // Raised bridge carries the two monitors' leads and a pin-up rail.
                for(int side=-1;side<=1;side+=2) {
                    Box(side*.70f,1.23f,-.38f,.055f,.55f,.055f,Iron);
                    Bevel(side*.61f,1.115f,.14f,.19f,.28f,.18f,"96684d");
                    Piece(Form.Crown,side*.61f,1.32f,.14f,.22f,.24f,.18f,"68885f");
                }
                Box(0,1.48f,-.38f,1.44f,.08f,.13f,"669385");
                Box(.25f,.61f,-.22f,.58f,.29f,.31f,Iron);
                Box(-.38f,.56f,-.09f,.38f,.49f,.46f,"86a49b");
                for(int tray=0;tray<2;tray++)Box(-.38f,.52f+tray*.20f,.15f,.24f,.045f,.025f,Iron);
                break;
            case "quiet_code":
                Bevel(0,1.98f,-.13f,1.50f,.105f,.65f,"475771");
                Box(0,1.915f,.12f,1.17f,.028f,.08f,Cream);
                for(int side=-1;side<=1;side+=2) {
                    Box(side*.694f,1.06f,.37f,.11f,1.47f,.065f,Cedar);
                    Box(side*.68f,1.86f,-.04f,.13f,.14f,.80f,"546780");
                }
                for(int rib=0;rib<3;rib++)
                    Box(-.42f+rib*.42f,2.05f,-.13f,.11f,.04f,.55f,"677486");
                break;
            case "legal_wing":
                // Partner's desk with paneled pedestals and a green-shaded library light.
                for(int side=-1;side<=1;side+=2) {
                    Bevel(side*.51f,.54f,-.06f,.37f,.67f,.60f,"76513e");
                    for(int j=0;j<2;j++) { Box(side*.51f,.43f+j*.24f,.25f,.31f,.20f,.04f,Cedar); Box(side*.51f,.46f+j*.24f,.28f,.12f,.026f,.028f,Brass); }
                }
                Disc(-.22f,1,-.30f,.21f,.06f,.18f,Brass);
                Disc(-.22f,1.22f,-.30f,.038f,.40f,.038f,Brass);
                Bevel(-.22f,1.44f,-.30f,.42f,.14f,.18f,"4a7666");
                break;
            case "war_room":
                foreach(int side in new[]{-1,1}) {
                    Box(side*.69f,1.56f,-.36f,.048f,.82f,.048f,Iron);
                    Piece(Form.Bevel,side*.55f,1.93f,-.35f,.29f,.24f,.04f,side<0?"a15c46":"567b82");
                }
                for(int i=0;i<3;i++) Beam(new(-.52f+i*.3f,1.035f,.21f),new(-.25f+i*.30f,1.035f,-.03f),.035f,.018f,Brass);
                // Side wings turn the rear chart into a three-panel planning wall.
                for(int side=-1;side<=1;side+=2) {
                    Box(side*.63f,1.49f,-.28f,.26f,.63f,.045f,"496367",side*31);
                    Box(side*.63f,1.49f,-.25f,.18f,.43f,.022f,"b0bfa3",side*31);
                }
                break;
            case "review_board":
                // Rear easel brace, rolling feet and a flip-over pad.
                for(int side=-1;side<=1;side+=2) {
                    Beam(new(side*.57f,.25f,-.31f),new(side*.57f,1.73f,-.08f),.045f,.045f,Iron);
                    foreach(int end in new[]{-1,1}) Piece(Form.Column,side*.64f,.19f,end*.25f,.115f,.065f,.115f,Iron,90,90);
                }
                Box(-.34f,1.46f,.057f,.54f,.72f,.032f,"e8d6b3");
                for(int i=0;i<3;i++)Box(-.48f,1.30f+i*.15f,.083f,.12f+i*.09f,.06f,.02f,i==1?Brass:"73958a");
                Disc(-.34f,1.83f,.056f,.56f,.062f,.11f,Cedar);
                break;
            case "atrium":
                for(int side=-1;side<=1;side+=2) {
                    for(int end=-1;end<=1;end+=2) Beam(new(side*.70f,1.88f,end*.51f),new(side*.40f,2.32f,end*.51f),.055f,.055f,Cream);
                    Bevel(side*.59f,.43f,-.05f,.24f,.29f,.73f,Cedar);
                    for(int leaf=0;leaf<3;leaf++)Piece(Form.Crown,side*.59f,.64f,-.31f+leaf*.25f,.27f,.29f,.23f,leaf==1?"71905e":"557b65");
                }
                for(int rib=0;rib<3;rib++) {
                    float z=(rib-1)*.46f;
                    Beam(new(-.72f,2.235f,z),new(0,2.49f,z),.035f,.035f,Cream);
                    Beam(new(0,2.49f,z),new(.72f,2.235f,z),.035f,.035f,Cream);
                }
                break;
            case "scope_lab":
                Bevel(.55f,1.26f,-.19f,.34f,.52f,.36f,"798a78");
                Box(.55f,1.33f,.004f,.26f,.17f,.03f,Iron);
                Box(.55f,1.34f,.023f,.21f,.09f,.02f,"c2b787");
                for(int i=0;i<2;i++)Piece(Form.Column,.48f+i*.14f,1.13f,.026f,.07f,.04f,.07f,Brass,0,90);
                Beam(new(.48f,1.1f,.06f),new(.38f,1.025f,.32f),.023f,.023f,"984f42");
                Box(0,.43f,-.06f,1.24f,.08f,.61f,Iron);
                M10MeterHandle(-.17f,1.68f,-.09f,.51f);
                break;
            case "mocap_stage":
                Beam(new(-.60f,1.72f,.46f),new(-.60f,2.12f,.46f),.05f,.05f,Iron);
                Beam(new(.60f,1.72f,-.46f),new(.60f,2.12f,-.46f),.05f,.05f,Iron);
                Beam(new(-.60f,2.12f,.46f),new(.60f,2.12f,-.46f),.075f,.075f,Iron);
                for(int lamp=0;lamp<3;lamp++) {
                    float x=(lamp-1)*.37f,z=-x*.76f;
                    Piece(Form.Bevel,x,2.04f,z,.18f,.12f,.13f,Iron,0,20);
                    Box(x,1.98f,z,.14f,.02f,.10f,Cream);
                }
                break;
            case "thermal_chamber":
                Bevel(0,2.02f,-.09f,1.18f,.16f,.69f,"5b7277");
                Disc(.38f,2.15f,-.21f,.33f,.18f,.33f,Iron);
                for(int side=-1;side<=1;side+=2)Box(-.54f,1.12f+side*.37f,.48f,.096f,.15f,.11f,Brass);
                Piece(Form.Column,-.15f,1.27f,.506f,.38f,.033f,.38f,Iron,0,90);
                Piece(Form.Column,-.15f,1.27f,.531f,.30f,.024f,.30f,"8eb5ab",0,90);
                break;
            case "eda_suite":
                Box(0,2.21f,-.32f,1.29f,.11f,.23f,"9b795b");
                foreach(int side in new[]{-1,1})Box(side*.53f,2.11f,-.32f,.085f,.22f,.10f,Iron);
                Bevel(-.36f,1.18f,.51f,.47f,.33f,.08f,Iron);
                Box(-.36f,1.19f,.557f,.38f,.23f,.02f,"82aaa1");
                Piece(Form.Bevel,-.36f,1.005f,.54f,.50f,.047f,.16f,Cream,0,7);
                for(int bay=0;bay<6;bay++) {
                    float y=.44f+bay*.245f;
                    Box(.50f,y,.501f,.17f,.048f,.024f,Iron);
                    Box(.50f,y+.052f,.502f,.16f,.012f,.02f,Brass);
                }
                break;
            case "materials_pilot":
                foreach(int sign in new[]{-1,1}) {
                    Beam(new(sign*.64f,1.17f,.12f),new(sign*.64f,1.73f,.12f),.06f,.06f,Cedar);
                    Beam(new(sign*.64f,1.73f,.12f),new(sign*.36f,1.73f,.12f),.06f,.06f,Cedar);
                    Piece(Form.Column,sign*.63f,1.46f,.16f,.19f,.045f,.19f,"a6604e",0,90);
                }
                Bevel(0,.60f,-.10f,1.20f,.45f,.55f,"71867d");
                Box(0,1.32f,.31f,.46f,.16f,.08f,Iron);
                for(int k=0;k<3;k++)Piece(Form.Column,-.13f+k*.13f,1.32f,.36f,.068f,.035f,.068f,k==2?"af6651":Cream,0,90);
                break;
            case "canteen":
                for(int side=-1;side<=1;side+=2) {
                    Box(side*.70f,1.69f,-.28f,.042f,.48f,.05f,Iron);
                    Box(side*.70f,1.01f,.47f,.055f,.065f,.15f,Iron);
                }
                Box(0,1.91f,-.15f,1.51f,.11f,.35f,"b67650");
                Box(0,1.843f,-.12f,1.36f,.025f,.18f,Cream);
                Box(0,1.02f,.51f,1.47f,.042f,.045f,Iron);
                for(int i=0;i<3;i++)Box(-.49f+i*.49f,.67f,.43f,.42f,.66f,.03f,"a2774c");
                for(int tray=0;tray<3;tray++) {
                    float x=(tray-1)*.43f;
                    Beam(new(x+.08f,1.31f,.16f),new(x+.15f,1.37f,.28f),.033f,.033f,Iron);
                    Disc(x+.075f,1.306f,.155f,.075f,.023f,.06f,Cream);
                }
                break;
            case "coffee_bar":
                Box(0,1.66f,-.41f,1.37f,1.05f,.06f,Cedar);
                Box(0,1.99f,-.31f,1.34f,.07f,.22f,Iron);
                for(int jar=0;jar<4;jar++) {
                    float x=-.43f+jar*.28f;
                    Disc(x,2.11f,-.30f,.15f,.18f,.15f,jar%2==0?Cream:"927556");
                    Disc(x,2.21f,-.30f,.16f,.04f,.16f,Iron);
                }
                for(int side=-1;side<=1;side+=2) {
                    float x=-.18f+side*.23f;
                    Beam(new(x,1.44f,.12f),new(x+side*.095f,1.437f,.22f),.034f,.034f,Iron);
                    Piece(Form.Lens,x,1.243f,.11f,.20f,.025f,.18f,"d7bea0");
                }
                Bevel(-.18f,1.46f,.147f,.75f,.063f,.069f,"8c9f98");
                Box(0,.66f,.424f,1.22f,.64f,.035f,"8c6448");
                for(int j=0;j<3;j++)Box(-.40f+j*.40f,.89f,.453f,.22f,.026f,.035f,Brass);
                break;
            case "gym":
                Bevel(-.58f,.46f,0,.20f,.22f,.82f,Iron);
                Piece(Form.Bevel,.54f,1.39f,0,.18f,.045f,.52f,Iron,0,0,12);
                Box(.54f,1.42f,0,.12f,.018f,.29f,"6db1ab");
                Disc(.36f,1.28f,.36f,.10f,.21f,.10f,"aa6652");
                Box(-.02f,1.135f,-.39f,.21f,.06f,.14f,Cream);
                Box(-.02f,1.02f,-.445f,.20f,.23f,.04f,Cream);
                foreach(int side in new[]{-1,1}) {
                    Bevel(0,.483f,side*.37f,1.22f,.065f,.081f,"899c98");
                    Piece(Form.Column,-.61f,.392f,side*.415f,.19f,.07f,.19f,Iron,0,90);
                }
                for(int key=0;key<3;key++)Disc(.50f,1.417f,-.20f+key*.085f,.039f,.018f,.039f,key==2?"bd6f54":Cream);
                break;
            case "daycare":
                for(int side=-1;side<=1;side+=2) {
                    Box(side*.43f,.79f,.004f,.23f,.30f,.03f,"6f5e4d");
                    Piece(Form.Lens,side*.43f,.93f,.011f,.24f,.022f,.23f,"6f5e4d",0,90);
                }
                Box(0,.90f,-.12f,.53f,.065f,.04f,Cedar);
                for(int post=0;post<4;post++) Box(-.20f+post*.13f,.83f,-.12f,.035f,.16f,.035f,Cedar);
                Disc(-.43f,1.34f,-.25f,.025f,.29f,.025f,Iron);Box(-.35f,1.43f,-.25f,.15f,.083f,.025f,Brass);
                break;
            case "central_green":
                for(int side=-1;side<=1;side+=2) {
                    Bevel(0,.32f,side*.59f,1.56f,.08f,.075f,"aa916a");
                    for(int flower=0;flower<4;flower++) Piece(Form.Crown,-.61f+flower*.13f,.38f,side*.43f,.14f,.16f,.15f,flower%2==0?"ba8865":"879857");
                }
                Disc(.64f,.61f,-.36f,.06f,.68f,.06f,Iron);
                Piece(Form.Lens,.64f,.99f,-.36f,.21f,.18f,.21f,Cream);
                // A circular edging retains soil at the foot of the tree.
                Disc(-.29f,.325f,-.15f,.67f,.13f,.62f,Cedar);
                Disc(-.29f,.398f,-.15f,.54f,.032f,.49f,"798966");
                for(int slat=0;slat<3;slat++)Box(.33f,.68f+slat*.06f,.208f,.67f,.037f,.03f,"ab7957");
                break;
            case "shuttle_stop":
                // Side windbreak, route flag and a shallow fascia around the canopy.
                Piece(Form.Pane,-.73f,1.08f,-.09f,.035f,1.42f,.57f,"87afae");
                Box(-.73f,1.10f,.19f,.044f,1.56f,.044f,Iron);
                Box(0,1.91f,.52f,1.68f,.16f,.07f,"286568");
                Box(.65f,1.64f,.16f,.045f,1.70f,.045f,Iron);
                Piece(Form.Column,.65f,2.39f,.16f,.33f,.06f,.33f,Brass,0,90);
                Box(.65f,2.39f,.201f,.19f,.086f,.022f,Cream);
                for(int rib=0;rib<4;rib++) Box(-.66f+rib*.44f,2.045f,0,.045f,.028f,1.02f,"69938a");
                break;
        }
    }
}
