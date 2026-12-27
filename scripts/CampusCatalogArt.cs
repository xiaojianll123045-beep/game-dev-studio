using Godot;

internal partial class CampusView
{
    private void Cabinet(bool books)
    {
        Bevel(0,.93f,0,.92f,1.60f,.51f,books?Cedar:Iron);
        for(int row=0;row<4;row++){
            float y=.36f+row*.34f;Box(0,y,.27f,.78f,.28f,.075f,books?"4c4e41":"6f8480");
            if(books)for(int i=0;i<5;i++)Box(-.30f+i*.15f,y,.34f,.10f,.21f-(i%2)*.04f,.105f,(i+row)%2==0?"ae805d":"a0b6a3");
            else {Box(0,y+.07f,.32f,.30f,.042f,.035f,Cream);Box(.32f,y,.325f,.049f,.046f,.035f,"b6c48b");}
        }
    }
    private void FloorLamp(string kind)
    {
        M10CatalogPiece(kind);
    }
    private void CatalogObject(string kind)
    {
        if (M10CatalogPiece(kind)) return;
        Bevel(0,.50f,0,.63f,.65f,.54f,Cedar);
        Box(0,.85f,0,.69f,.075f,.58f,Cream);
        Piece(Form.Crown,0,1.15f,0,.43f,.53f,.36f,Brass,24);
    }
}
