using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
public partial class UiLayout103 : Node {
 async Task Frames(int n=6){while(n-->0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
 static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
 T Find<T>(string name) where T:Node => GetTree().Root.FindChild(name,true,false) as T;
 async Task<T> Wait<T>(string name) where T:Node {for(int i=0;i<600;i++){if(Find<T>(name) is T t)return t;await Frames(1);}throw new Exception("missing "+name);}
 static void Press(Button b)=>b.EmitSignal(Button.SignalName.Pressed);
 string tag;
 async Task Shot(string name){await Frames();await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var im=GetViewport().GetTexture().GetImage();GD.Print($"IMAGE {name} {im.GetSize()}");Check(im.SavePng("res://agent_logs/task103work/"+tag+name+".png")==Error.Ok,"image");}
 public override async void _Ready(){try{
 ProcessMode=ProcessModeEnum.Always;
 await Frames(2);
 var root=GetTree().Root;
 GD.Print("PROFILE "+OS.GetUserDataDir());Check(OS.GetUserDataDir().Contains("task103work"),"profile");
 var opts=OS.GetCmdlineUserArgs();int width=int.Parse(opts[0]),height=int.Parse(opts[1]),lang=int.Parse(opts[2]);tag=width+"-"+lang+"-";
 GlobalSettings.NewGame=true;GlobalSettings.LoadGame=false;GlobalSettings.TutorialCompleted=true;GlobalSettings.WindowGuidesEnabled=false;GlobalSettings.Language=lang;GlobalSettings.DisplayMode=0;
 Loc.Init();Loc.SetLang(lang);
 var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();root.AddChild(game);GetTree().CurrentScene=game;
 var dialog=await Wait<ConfirmationDialog>("CareerOpening");await Frames();
 root.Mode=Window.ModeEnum.Windowed;root.Borderless=true;root.Size=new(width,height);root.Position=Vector2I.Zero;
 Loc.SetLang(lang);var year=Find<OptionButton>("OpeningYear");year.Select(year.GetItemIndex(1980));year.EmitSignal(OptionButton.SignalName.ItemSelected,year.Selected);await Frames();Press(dialog.GetOkButton());
 var form=await Wait<Control>("FounderCreation");await Frames(25);
 var left=Find<ScrollContainer>("FounderScroll");var right=Find<ScrollContainer>("FounderSkillScroll");var p=Find<Label>("FounderPoints");
 var headings=form.FindChildren("*","Label",true,false).OfType<Label>().Where(x=>x.Text==Loc.Tr("founder.identity")||x.Text==Loc.Tr("founder.skills_heading")).ToArray();
 GD.Print($"FORM {form.Size} focus={root.GuiGetFocusOwner()?.Name} scroll={left.ScrollVertical} {right.ScrollVertical} {p.Text} {p.GetGlobalRect()} headings={string.Join(",",headings.Select(h=>h.Text+h.GetGlobalRect()))}");
 await Shot("start");Check(left.ScrollVertical==0&&headings.Length==2,"initial");
 Find<LineEdit>("FounderNameInput").GrabFocus();await Frames();GD.Print($"NAME_FOCUS {root.GuiGetFocusOwner()?.Name} scroll={left.ScrollVertical}");Check(left.ScrollVertical==0,"focus scroll");
 var pos=headings.Append(p).Select(h=>h.GetGlobalRect()).ToArray();
 var opt=form.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().First();opt.Select(1);opt.EmitSignal(OptionButton.SignalName.ItemSelected,1);await Frames();
 left.ScrollVertical=right.ScrollVertical=9999;await Frames();GD.Print($"SCROLL {left.ScrollVertical} {right.ScrollVertical} top={left.GlobalPosition.Y}");
 await Shot("scroll");Check(headings.Append(p).All(h=>h.IsVisibleInTree()&&h.GetGlobalRect().End.Y<=left.GlobalPosition.Y)&&headings.Append(p).Select(h=>h.GetGlobalRect()).SequenceEqual(pos),"sticky");
 opt.Select(0);opt.EmitSignal(OptionButton.SignalName.ItemSelected,0);
 for(int i=0;i<7;i++){var plus=Find<Button>("FounderPlus"+i);for(int j=0;j<10&&!plus.Disabled;j++)Press(plus);} Press(Find<Button>("FounderStart"));await Frames(10);Check(game.Founder.HasCreated,"career");
 game.ShowWorldDirectoryDesk();await Frames(10);
 foreach(var name in new[]{"WorldCompanies","WorldProducts"}){
 if(name=="WorldProducts"){Press(Find<Control>("WorldDirectoryDesk").FindChildren("*","Button",true,false).OfType<Button>().First(x=>x.Text.StartsWith(Loc.Tr("world_dir.products"))));await Frames();}
 var tree=Find<Tree>(name);Check(tree.IsVisibleInTree(),name);var row=tree.GetRoot().GetFirstChild();GD.Print($"TREE {name} {tree.GetGlobalRect()} first={tree.GetItemAreaRect(row,0)} widths={string.Join(",",Enumerable.Range(0,tree.Columns).Select(i=>tree.GetColumnWidth(i)))}");
 await Shot(name+"up");tree.EmitSignal(Tree.SignalName.ColumnTitleClicked,0,1);await Frames();GD.Print($"DESC {tree.GetColumnTitle(0)} first={tree.GetItemAreaRect(tree.GetRoot().GetFirstChild(),0)}");await Shot(name+"down");
 float y=tree.GetItemAreaRect(tree.GetRoot().GetFirstChild(),0).Position.Y;
 for(int i=1;i<tree.Columns;i++)for(int d=0;d<2;d++){tree.EmitSignal(Tree.SignalName.ColumnTitleClicked,i,1);await Frames(2);Check(tree.GetItemAreaRect(tree.GetRoot().GetFirstChild(),0).Position.Y==y,"wrap "+i);}
 GD.Print($"SORT_OK {tree.Columns} x2 y={y}");foreach(var c in tree.GetChildren(true).OfType<HScrollBar>())if(c.Visible)c.Value=c.MaxValue;
 await Shot(name+"last");}
 GD.Print("PASS "+tag);GetTree().Quit();}catch(Exception e){GD.Print("FAILED "+e);GetTree().Quit(1);}}
}
