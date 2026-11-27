using Godot;

/// <summary>An axonometric print of a game developer's desk. All geometry stays sharp at window scale.</summary>
public partial class StudioMenuWorkbench : Control
{
	private static readonly Color Night = new("203642"), Outline = new("192f38"), Grid = new("35505a");
	private static readonly Color Deep = new("31595c"), Green = new("4c887c"), Jade = new("91c1a8"), Mint = new("c0d6b7");
	private static readonly Color Cream = new("f1e5c8"), Putty = new("cbbfa2"), Shade = new("88998d"), Gold = new("e5ac55");
	private static readonly Vector2 PrintSize = new(560, 470);

	public override void _Ready() => Resized += QueueRedraw;

	public override void _Draw()
	{
		if (Size.X <= 0 || Size.Y <= 0) return;
		DrawRect(new Rect2(Vector2.Zero, Size), Night);
		float scale = Mathf.Min(Size.X / PrintSize.X, Size.Y / PrintSize.Y);
		DrawSetTransform((Size - PrintSize * scale) / 2, 0, Vector2.One * scale);
		DrawBackdrop();
		DrawDesk();
		DrawLamp();
		DrawComputer();
		DrawKeyboard();
		DrawDisk();
		DrawMug();
		DrawSetTransform(Vector2.Zero, 0, Vector2.One);
		// Registration marks frame the print even in very wide/very tall viewports.
		foreach (int x in new[] { -1, 1 }) foreach (int y in new[] { -1, 1 })
		{
			var corner = new Vector2(x < 0 ? 14 : Size.X-14, y < 0 ? 14 : Size.Y-14);
			DrawLine(corner, corner - new Vector2(x*10, 0), Shade, 1);
			DrawLine(corner, corner - new Vector2(0, y*10), Shade, 1);
		}
	}

	private void Face(Color fill, params Vector2[] points)
	{
		DrawColoredPolygon(points, fill);
		DrawPolyline(points, Outline, 1.7f, true);
		DrawLine(points[^1], points[0], Outline, 1.7f, true);
	}

	// Desk coordinates: x along the front edge, y towards the back, z up from the tabletop.
	private static Vector2 P(float x, float y, float z) => new(50 + x + .72f*y, 318 + .25f*x - .52f*y - z);

	private void Block(float x, float y, float z, float w, float d, float h, Color front, Color side, Color top)
	{
		var a = P(x,y,z+h); var b = P(x+w,y,z+h); var c = P(x+w,y+d,z+h); var e = P(x,y+d,z+h);
		Face(front, a,b,P(x+w,y,z),P(x,y,z));
		Face(side, b,c,P(x+w,y+d,z),P(x+w,y,z));
		Face(top, a,e,c,b);
	}

	private void Top(float x, float y, float z, float w, float d, Color color) =>
		DrawColoredPolygon(new[] { P(x,y,z), P(x+w,y,z), P(x+w,y+d,z), P(x,y+d,z) }, color);

	private void Front(float x, float y, float z, float w, float h, Color color) =>
		DrawColoredPolygon(new[] { P(x,y,z), P(x+w,y,z), P(x+w,y,z+h), P(x,y,z+h) }, color);

	private void DrawBackdrop()
	{
		for (int row=0; row<23; row++) for (int col=0; col<26; col++)
			DrawRect(new Rect2(18+col*21, 14+row*20, 1.4f, 1.4f), Grid);
		var halo = new Vector2(252,178);
		DrawCircle(halo, 126, new Color("2b494f"), true, -1, true);
		DrawArc(halo, 133, -2.55f, -.18f, 96, Green, 1, true);
		for (int i=0; i<17; i++)
		{
			var direction = Vector2.Right.Rotated(-2.55f + i*.145f);
			DrawLine(halo + direction*133, halo + direction*(i%4 == 0 ? 139 : 136), Green, 1, true);
		}
		// A pinned sprite study with three animation frames and its ink swatches.
		Face(Mint, new(382,66),new(486,78),new(480,139),new(376,127));
		DrawColoredPolygon(new Vector2[] { new(421,64),new(449,67),new(447,76),new(419,73) }, Gold);
		for (int i=0; i<3; i++)
		{
			var pos = new Vector2(392+i*28, 82+i*3);
			DrawRect(new Rect2(pos+new Vector2(4,1),new Vector2(9,7)), Deep);
			DrawRect(new Rect2(pos+new Vector2(2,8),new Vector2(11,6)), Green);
			DrawRect(new Rect2(pos+new Vector2(i,14),new Vector2(5,4)), Deep);
			DrawRect(new Rect2(pos+new Vector2(10,12+i*2),new Vector2(5,4)), Deep);
			DrawRect(new Rect2(pos+new Vector2(10,3),new Vector2(2,2)), Cream);
		}
		for (int i=0;i<4;i++) DrawLine(new(389+i*16,115+i*1.9f),new(400+i*16,116.3f+i*1.9f), new[]{Deep,Green,Shade,Gold}[i], 4);
	}

	private void DrawDesk()
	{
		DrawColoredPolygon(new[] { P(-13,-6,-62),P(336,-6,-62),P(360,139,-62),P(18,169,-62) }, new Color("172d38"));
		Block(12,142,-57,13,13,53,Deep,Outline,Shade);
		Block(13,10,-62,14,13,58,Shade,Deep,Mint);
		Block(269,15,-59,62,121,55,Green,Deep,Jade);
		for (int i=0;i<2;i++)
		{
			Front(273,14,-31-i*22,54,18, Jade);
			Front(291,13,-21-i*22,16,3, Deep);
		}
		Block(0,0,-9,342,162,9,Putty,Shade,Cream);
		DrawLine(P(6,1,-4),P(335,1,-4), Cream, 1,true);
		// Paper layout pad and crop marks under the keyboard.
		Top(32,8,.1f,204,56,Shade);
		Top(29,12,.2f,204,56,Mint);
		for (int i=0;i<15;i++) DrawLine(P(32+13*i,13,.3f),P(32+13*i,65,.3f),new Color("a7bfa4"),.6f,true);
		for (int i=0;i<5;i++) DrawLine(P(30,15+12*i,.3f),P(232,15+12*i,.3f),new Color("a7bfa4"),.6f,true);
	}

	private void DrawLamp()
	{
		var basePoint = P(272,132,2);
		var elbow = basePoint + new Vector2(17,-75);
		var head = elbow + new Vector2(-39,-28);
		Block(249,119,0,45,31,5,Deep,Outline,Green);
		DrawPolyline(new[]{basePoint,elbow,head},Outline,8,true);
		DrawPolyline(new[]{basePoint,elbow,head},Jade,3,true);
		DrawCircle(elbow,6,Outline,true,-1,true); DrawCircle(elbow,3,Gold,true,-1,true);
		Face(Green, head+new Vector2(-4,-3),head+new Vector2(5,0),head+new Vector2(10,18),head+new Vector2(-23,8));
		DrawLine(head+new Vector2(-22,9),head+new Vector2(9,19),Gold,3,true);
	}

	private void DrawComputer()
	{
		// Disk-drive base, stand, and the deep vented case of a CRT.
		Block(54,59,0,184,85,20,Putty,Shade,Cream);
		Front(64,58,8,34,5,Deep); Front(70,58,9,20,2,Gold);
		Front(128,58,8,63,4,Outline); Front(192,58,7,8,7,Green);
		for (int i=0;i<4;i++) Front(213+i*4,58,7,2,6,Shade);
		Block(88,79,20,115,44,10,Shade,Deep,Putty);
		Block(60,75,30,162,76,125,Putty,Shade,Cream);
		// A second lip wraps around the face and houses the glass.
		Block(56,70,28,169,10,129,Cream,Putty,Cream);
		Front(64,69.8f,45,152,103,Shade);
		Front(68,69.6f,49,144,95,Outline);
		Front(71,69.4f,52,138,88,Deep);
		DrawScreen();
		Front(66,69,34,18,3,Shade); Front(193,69,34,8,3,Green); Front(204,69,34,5,3,Gold);
		for (int i=0;i<11;i++)
		{
			Top(85+i*10,126,155.1f,4,15,Shade);
			DrawLine(P(222.2f,88+i*4.6f,124),P(222.2f,88+i*4.6f,146),Deep,1.6f,true);
		}
	}

	private void DrawScreen()
	{
		// Paint the little platform game in the same tilted plane as the monitor glass.
		Vector2 S(float x,float y) => P(71+x,69.2f,140-y);
		void Pixel(float x,float y,float w,float h,Color c) => Front(71+x,69.2f,140-y-h,w,h,c);
		DrawColoredPolygon(new[] { S(0,64),S(25,37),S(37,46),S(55,24),S(77,51),S(95,33),S(111,44),S(129,29),S(138,39),S(138,88),S(0,88) }, Green);
		DrawColoredPolygon(new[] { S(0,69),S(17,53),S(31,66),S(47,48),S(67,67),S(90,46),S(111,64),S(124,52),S(138,63),S(138,88),S(0,88) }, new Color("70a793"));
		Pixel(11,20,19,3,Mint); Pixel(16,16,9,4,Mint); Pixel(85,18,12,2,Mint);
		Pixel(0,73,57,15,Outline); Pixel(0,70,57,5,Mint);
		Pixel(70,63,35,5,Mint); Pixel(70,68,35,6,Deep); Pixel(112,72,26,16,Deep); Pixel(112,68,26,4,Jade);
		for (int i=0;i<3;i++) { Pixel(68+i*11,45-i%2*5,4,7,Gold); Pixel(69+i*11,45-i%2*5,1,5,Cream); }
		Pixel(31,51,9,6,Gold); Pixel(30,56,13,3,Gold); Pixel(32,59,8,7,Cream); Pixel(28,61,5,4,Jade);
		Pixel(31,66,4,4,Outline); Pixel(38,65,5,4,Outline); Pixel(37,53,2,2,Outline);
		for (int i=0;i<3;i++) Pixel(6+i*5,6,3,3,Jade);
	}

	private void DrawKeyboard()
	{
		var cable = new[] { P(178,43,1),P(194,48,1),P(201,56,1),P(200,61,1) };
		DrawPolyline(cable,Deep,2,true);
		Block(62,16,0,151,38,4,Shade,Deep,Putty);
		Top(65,18,4.1f,145,34,Cream);
		for (int row=0;row<4;row++) for (int col=0;col<14;col++)
		{
			if (row==0 && col>=3 && col<=8) continue;
			Top(68+col*9.8f,21+row*7.5f,4.2f,7.2f,5.2f,col==13 && row==1 ? Gold : row==3 ? Shade : Green);
		}
		Top(97,21,4.2f,56,5.2f,Jade);
	}

	private void DrawDisk()
	{
		Block(245,14,0,36,38,2,Outline,Outline,Green);
		Top(249,16,2.2f,26,13,Cream); Top(255,39,2.2f,18,11,Shade); Top(265,42,2.3f,4,8,Deep);
		DrawLine(P(252,22,2.4f),P(267,22,2.4f),Green,1,true);
	}

	private void DrawMug()
	{
		var center = P(299,75,22);
		DrawArc(center+new Vector2(13,7),7,-1.7f,1.9f,20,Outline,5,true);
		DrawArc(center+new Vector2(13,7),7,-1.7f,1.9f,20,Putty,2.6f,true);
		var baseColor = new Color("d69e51");
		Face(baseColor,center+new Vector2(-12,0),center+new Vector2(12,0),center+new Vector2(10,19),center+new Vector2(5,22),center+new Vector2(-6,21),center+new Vector2(-11,18));
		Oval(center,12,5,Cream);
		Oval(center,9,3.5f,Deep);
	}

	private void Oval(Vector2 center, float rx, float ry, Color color)
	{
		var points = new Vector2[24];
		for (int i = 0; i < points.Length; i++)
		{
			float angle = Mathf.Tau * i / points.Length;
			points[i] = center + new Vector2(rx * Mathf.Cos(angle), ry * Mathf.Sin(angle));
		}
		DrawColoredPolygon(points, color);
	}
}
