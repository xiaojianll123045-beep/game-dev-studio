using Godot;

internal partial class CampusView
{
    private void M05RingPavilion(CampusBlock block,float roof,float diameter,int index)
    {
        // Four rooftop stations align with the structural bays, leaving the central oculus open.
        float angle=(index+.5f)*Mathf.Tau/16;
        var origin=_frame;
        _frame=origin*At(Mathf.Sin(angle)*diameter*.401f,roof,Mathf.Cos(angle)*diameter*.401f,(index+.5f)*22.5f);
        string metal=M05Metal(block);
        switch(block.Region){
            case "EU":
                // Copper lanterns and pale stone corbels above the courtyard stairwells.
                Bevel(0,.69f,0,1.36f,1.14f,1.07f,"bca387");
                Piece(Form.Pane,0,1.07f,.54f,.95f,.76f,.08f,"8aa4a0");
                Piece(Form.Lens,0,1.59f,0,1.68f,.43f,1.57f,"768c82");
                Disc(0,1.92f,0,.28f,.27f,.28f,"aa9772");
                break;
            case "EM":
                Bevel(0,.79f,0,1.14f,1.37f,.98f,"b29e83");
                Disc(0,1.63f,0,1.38f,.70f,1.30f,"63817b");
                Disc(0,2.02f,0,1.47f,.14f,1.40f,metal);
                break;
            case "AU":
                for(int s=-1;s<=1;s+=2) Box(s*.65f,.83f,0,.12f,1.54f,.16f,Cedar);
                for(int s=-1;s<=1;s+=2) Piece(Form.Block,s*.43f,1.65f,0,.95f,.13f,1.60f,"c7b48b",0,0,s*15);
                break;
            case "NA":
                Box(0,.72f,0,1.59f,1.20f,1.08f,"778e89");
                Box(0,.94f,.56f,1.32f,.56f,.085f,"506d71");
                Bevel(0,1.40f,0,1.85f,.21f,1.35f,metal);
                break;
            default: // East Asian ring leaves these stations open beneath the continuous solar canopy.
                break;
        }
        _frame=origin;
    }
}
