using Godot;

internal partial class CampusView
{
    private void M07LoadingLane()
    {
        // Narrow delivery drive between the pallet stack and the lawn.
        Box(15,-.095f,-3.58f,13.82f,.055f,.82f,"747e77");
        for(int i=0;i<7;i++)Box(9.1f+i*1.90f,-.060f,-3.86f,.90f,.012f,.055f,"ddcda1");
        Box(15,-.061f,-3.99f,14.06f,.15f,.18f,"c6bf9f");
        Box(15,-.17f,-4.22f,14.05f,.16f,.39f,"879764");
        for(int i=0;i<9;i++)Piece(Form.Crown,8.65f+i*1.58f,-.035f,-4.23f,1.19f,.25f,.33f,i%2==0?"839363":"9a9c66",i*11);
        // The loading-room door is mounted on the outer face of the existing shutter.
        Box(20.8f,1.47f,-.31f,4.40f,2.77f,.10f,Iron);
        for(int i=0;i<9;i++)Box(20.8f,.30f+i*.29f,-.39f,4.09f,.264f,.09f,i==6?"627975":"9ba99b");
        for(int i=0;i<4;i++)Box(19.36f+i*.96f,2.04f,-.45f,.65f,.17f,.04f,"496565");
        for(int i=0;i<3;i++){
            float x=8.65f+i*3.35f;
            Box(x,1.57f,-.34f,2.99f,2.50f,.09f,"88644e");
            for(int slat=0;slat<7;slat++)Box(x, .51f+slat*.35f,-.40f,2.93f,.32f,.08f,slat%2==1?"ab8262":"b48a68");
            Box(x,2.68f,-.49f,2.98f,.15f,.18f,Iron);
        }
        // Pillar box with a hood, flag and inset slot at the end of the drive.
        Box(8.38f,.50f,-2.25f,.15f,1.18f,.15f,"735741");
        Bevel(8.38f,1.21f,-2.25f,.55f,.44f,.57f,"9c5844");
        Piece(Form.Wedge,8.38f,1.49f,-2.25f,.60f,.16f,.62f,"774c40");
        Box(8.38f,1.26f,-2.55f,.32f,.072f,.034f,Iron);
        Box(8.68f,1.41f,-2.22f,.035f,.26f,.09f,Brass);
        for(int i=0;i<2;i++){
            float x=14.65f+i*.80f;
            Bevel(x,.42f,-1.10f,.64f,.90f,.66f,i==0?"496958":"686b64");
            Bevel(x,.91f,-1.13f,.70f,.13f,.72f,i==0?"73866c":"a69b73");
            Box(x,.99f,-1.12f,.24f,.06f,.085f,Iron);
            for(int j=-1;j<=1;j+=2)Piece(Form.Column,x+j*.26f,.035f,-.83f,.18f,.08f,.18f,Iron,0,0,90);
        }
    }
}
