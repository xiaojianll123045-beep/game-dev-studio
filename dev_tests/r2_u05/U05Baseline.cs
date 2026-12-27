using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;

// Runs the real panel methods from a separately built candidate assembly.
public partial class U05Baseline : Node
{
    public override async void _Ready()
    {
        var tree = GetTree();
        tree.CreateTimer(90).Timeout += () => tree.Quit(2);
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (!System.IO.Path.GetFullPath(OS.GetUserDataDir()).StartsWith(System.IO.Path.GetFullPath(".r2-test") + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new Exception("Expected isolated user directory");
            var context = AssemblyLoadContext.GetLoadContext(GetType().Assembly);
            string folder = System.IO.Path.GetDirectoryName(args[3]);
            context.Resolving += (ctx,name) => System.IO.File.Exists(System.IO.Path.Combine(folder,name.Name+".dll")) ? ctx.LoadFromAssemblyPath(System.IO.Path.Combine(folder,name.Name+".dll")) : null;
            var ass = context.LoadFromAssemblyPath(args[3]);
            Type T(string name) => ass.GetType(name,true);
            const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
            object Call(object obj,string name,params object[] values) => (obj as Type??obj.GetType()).GetMethods(flags).First(m=>m.Name==name && m.GetParameters().Length==values.Length).Invoke(obj is Type?null:obj,values);
            object Get(object obj,string name)=>(obj as Type??obj.GetType()).GetProperty(name,flags).GetValue(obj is Type?null:obj);
            void Set(object obj,string name,object value){var type=obj as Type??obj.GetType();var prop=type.GetProperty(name,flags);if(prop!=null)prop.SetValue(obj is Type?null:obj,value);else type.GetField(name,flags).SetValue(obj,value);}
            object New(string type,params object[] values)=>Activator.CreateInstance(T(type),values);
            Call(T("GlobalSettings"),"EnsureLoaded");Call(T("Loc"),"Init");Set(T("Loc"),"CurrentLang",Array.IndexOf((string[])T("Loc").GetField("LangNames").GetValue(null),args[0]));GetWindow().Mode=Window.ModeEnum.Windowed;GetWindow().Size=new Vector2I(1280,720);Call(T("UiTheme"),"Attach",GetWindow());
            var game=New("GameManager");Set(game,"_calendar",New("StudioCalendar",0,0,2020,Enum.Parse(T("StudioScenarioKind"),"Industry")));
            foreach(var (field,type) in new[]{("_res","ResourceManager"),("_empMgr","EmployeeManager"),("_devMgr","GameDevManager"),("_competitor","CompetitorAI")})Set(game,field,New(type));
            var os=New("OsProduct");Set(os,"Id","u05-os");Set(os,"CompanyId","player");Set(os,"Name","Helios");Set(os,"License",New("OsLicenseTerms",Enum.Parse(T("OsLicensePolicy"),"Retail"),60d));var v=New("OsVersion");Set(v,"Major",1);Set(v,"Quality",New("OsQuality",72d,75d,70d,73d,78d));((System.Collections.IList)Get(os,"Versions")).Add(v);((System.Collections.IList)Get(Get(game,"OsProjects"),"Products")).Add(os);
            var plate=new ColorRect{Color=new Color("ece9e1")};AddChild(plate);plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);var scroll=new ScrollContainer{HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};plate.AddChild(scroll);scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);scroll.OffsetLeft=44;scroll.OffsetRight=-44;scroll.OffsetTop=22;scroll.OffsetBottom=-22;var page=new VBoxContainer{SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};scroll.AddChild(page);Call(T("IndustryWorkspaceTheme"),"Apply",page);
            var build=T("GameManager").GetMethod("BuildPlayerOsLifecycle",flags);build.Invoke(game,new object[]{page,(Action<Action>)(a=>a()),Array.CreateInstance(build.GetParameters()[2].ParameterType.GetElementType(),0)});
            async Task Capture(string label){for(int i=0;i<4;i++)await ToSignal(tree,SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);var img=GetViewport().GetTexture().GetImage();if(img.SavePng(System.IO.Path.Combine(args[2],label+"-"+args[0]+".png"))!=Error.Ok||img.GetSize()!=new Vector2I(1280,720))throw new Exception("png");GD.Print($"U05 {label} {img.GetWidth()}x{img.GetHeight()}");}
            await Capture("before");Call(T("WorkspaceUi"),"Clear",page);
            var tech=Get(game,"TechAvailability");Call(tech,"InitializeNewCareer",2020);Call(tech,"PublishLanguage","player","U05_LANG");
            var research=Get(game,"LanguageResearch");var projects=(System.Collections.IDictionary)T("LanguageResearchPortfolio").GetField("_projects",flags).GetValue(research);
            var language=New("LanguageResearchProject");Set(language,"Id","Lumen");Set(language,"CompanyId","player");Set(language,"LanguageId","U05_LANG");Set(language,"RaisedYear",2018);Set(language,"CompletedYear",2019);Set(language,"State",Enum.Parse(T("LanguageResearchState"),"Completed"));Set(language,"RequiredPersonMonths",640m);
            var plan=New("LanguageResearchPlan");Set(plan,"Name","Lumen");Set(plan,"InitialSystemId","DOS");Set(plan,"Tier",Enum.Parse(T("LanguageResearchTier"),"Complete"));Set(plan,"Quality",New("LanguageResearchQuality",75m,72m,68m,73m));Set(language,"Plan",plan);projects["Lumen"]=language;
            var card=Call(T("WorkspaceUi"),"Card",page,null,null);Call(game,"BuildPlayerLanguageToolchain",card,(Action<Action>)(a=>a()));await Capture("language-before");
            tree.Quit();
        }catch(Exception e){GD.PushError(e.ToString());tree.Quit(1);}
    }
}
