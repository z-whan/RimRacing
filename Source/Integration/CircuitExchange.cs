using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// Player circuit files: the clipboard and one folder under the game's save-data
// directory. Files never name other paths; only *.json directly in that folder is read.
internal static class CircuitExchange {
    internal static string Folder=>Path.Combine(GenFilePaths.SaveDataFolderPath,"RimRacing","Circuits");
    internal static bool Zh=>"RR_PlannerLanguage".Translate().ToString()=="zh-CN";
    internal sealed class Entry {
        internal string File,Text,Error;
        internal CircuitFileResult Result;
        internal string Name=>Result?.Name??Path.GetFileNameWithoutExtension(File);
        CircuitPlan plan;CircuitSet set;bool planned;
        internal CircuitPlan Plan{get{Ensure();return plan;}}
        internal CircuitSet Set{get{Ensure();return set;}}
        void Ensure(){
            if(planned || Result?.Ok!=true)return;
            planned=true;
            try{plan=CircuitPlanner.Plan(DesignSolver.Solve(Result.Design));set=CircuitSet.From(plan,Name);}
            catch(Exception e){Error=e.Message;}
        }
    }
    internal static void Copy(string text){
        GUIUtility.systemCopyBuffer=text;
        Messages.Message("RR_PlannerCopied".Translate(),MessageTypeDefOf.SilentInput,false);
    }
    internal static List<Entry> List(){
        var list=new List<Entry>();
        try{
            if(!Directory.Exists(Folder))return list;
            foreach(var file in Directory.GetFiles(Folder,"*.json",SearchOption.TopDirectoryOnly).OrderBy(f=>f)){
                var entry=new Entry{File=file};
                try{
                    var info=new FileInfo(file);
                    if(info.Length>CircuitFile.MaxBytes){entry.Error="RR_PlannerTooLargePaste".Translate();list.Add(entry);continue;}
                    entry.Text=System.IO.File.ReadAllText(file,Encoding.UTF8);
                    entry.Result=CircuitFile.Read(entry.Text);
                }catch(IOException){entry.Error="RR_PlannerReadError".Translate();}
                catch(UnauthorizedAccessException){entry.Error="RR_PlannerReadError".Translate();}
                list.Add(entry);
            }
        }catch(Exception e){Log.Warning("[RimRacing] Circuit folder: "+e.Message);}
        return list;
    }
    static string Slug(string name){
        var sb=new StringBuilder();
        foreach(char c in name??"circuit")sb.Append(char.IsLetterOrDigit(c)?c:'-');
        var slug=sb.ToString().Trim('-');
        if(slug.Length==0)slug="circuit";
        return slug.Length>40?slug[..40]:slug;
    }
    internal static string SaveTemplate(string name,string json,bool quiet=false){
        try{
            Directory.CreateDirectory(Folder);
            string baseName=Slug(name),file=Path.Combine(Folder,baseName+".json");
            for(int i=2;System.IO.File.Exists(file);i++)file=Path.Combine(Folder,$"{baseName}-{i}.json");
            System.IO.File.WriteAllText(file,json,new UTF8Encoding(false));
            if(!quiet)Messages.Message("RR_PlannerSaved".Translate(Path.GetFileName(file)),MessageTypeDefOf.TaskCompletion,false);
            return file;
        }catch(Exception e){
            Messages.Message("RR_PlannerSaveFailed".Translate(e.Message),MessageTypeDefOf.RejectInput,false);
            return null;
        }
    }
    static bool Inside(string file)=>file!=null && Path.GetFullPath(Path.GetDirectoryName(file)!)==Path.GetFullPath(Folder);
    internal static string Renamed(string json,string name){
        var node=System.Text.Json.Nodes.JsonNode.Parse(json,documentOptions:new(){CommentHandling=System.Text.Json.JsonCommentHandling.Skip,AllowTrailingCommas=true});
        node["name"]=name.Length>CircuitFile.MaxNameLength?name[..CircuitFile.MaxNameLength]:name;
        return node.ToJsonString(new System.Text.Json.JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    }
    internal static void Rename(Entry e,string name){
        if(!Inside(e.File) || e.Result?.Ok!=true)return;
        System.IO.File.WriteAllText(e.File,Renamed(e.Text,name),new UTF8Encoding(false));
    }
    internal static void Duplicate(Entry e){
        if(e.Result?.Ok!=true)return;
        SaveTemplate(e.Name,Renamed(e.Text,"RR_PlannerCopyName".Translate(e.Name)));
    }
    internal static void Delete(Entry e){
        if(Inside(e.File) && System.IO.File.Exists(e.File))System.IO.File.Delete(e.File);
    }
    // Places a relative design at the camera and opens it in the planner as a new draft.
    internal static void OpenInPlanner(Map map,TrackDesign design,string name,IntVec3? at=null){
        var center=at??Find.CameraDriver.MapPosition;
        // V2: the same centring as quick placement, so the draft opens around the camera, not at the file origin.
        var pivot=Pivot(design);
        var placed=CircuitFile.Place(CircuitFile.Place(design,-pivot.X,-pivot.Z,0,false),center.x,center.z,0,false) with {Id=Guid.NewGuid().ToString("N"),Revision=0,Closed=true};
        var store=map.GetComponent<TrackSketches>();
        var slot=new TrackSketches.DesignSlot{Draft=SketchBrush.Normalize(placed),Name=name};
        store.Select(slot);
        var brush=DefDatabase<DesignationCategoryDef>.AllDefs.SelectMany(c=>c.AllResolvedDesignators).OfType<SketchBrush>().FirstOrDefault()??new SketchBrush();
        Find.DesignatorManager.Select(brush);
        Messages.Message("RR_PlannerOpened".Translate(name),MessageTypeDefOf.SilentInput,false);
    }
    internal static Cell Pivot(TrackDesign design){
        try{
            var plan=CircuitPlanner.Plan(DesignSolver.Solve(design));
            if(CircuitSet.From(plan,"") is {} set)return set.Pivot();
        }catch(Exception){}
        if(design.Points.Length==0)return new(0,0);
        double minX=design.Points.Min(p=>p.X),maxX=design.Points.Max(p=>p.X),minZ=design.Points.Min(p=>p.Z),maxZ=design.Points.Max(p=>p.Z);
        return new((int)Math.Floor((minX+maxX)/2),(int)Math.Floor((minZ+maxZ)/2));
    }
    internal static void Preview(CircuitSet set){
        if(set==null)return;
        var tool=new CircuitLibrary();tool.Choose(set);Find.DesignatorManager.Select(tool);
    }
    internal static CircuitReport.Result Validate(string text,out CircuitFileResult file,out CircuitPlan plan){
        file=CircuitFile.Read(text??"");
        plan=null;SolvedDesign solved=null;
        if(file.Ok){solved=DesignSolver.Solve(file.Design);plan=CircuitPlanner.Plan(solved);}
        return CircuitReport.Build(file,solved,plan,Zh);
    }
    internal static string TemplateJson(CircuitTemplate t,out CircuitPlan plan){
        plan=CircuitPlanner.Plan(DesignSolver.Solve(t.PlannerDesign()));
        return CircuitFile.Write(plan.Design,CircuitLibrary.TemplateLabel(t),null,true,plan);
    }
}

internal sealed class CircuitRenameWindow : Window {
    string name;readonly Action<string> done;
    public override Vector2 InitialSize=>new(380,150);
    internal CircuitRenameWindow(string name,Action<string> done){this.name=name;this.done=done;doCloseX=true;forcePause=false;absorbInputAroundWindow=true;closeOnClickedOutside=true;}
    public override void DoWindowContents(Rect r){
        Widgets.Label(new Rect(0,0,r.width,24),"RR_PlannerRename".Translate());
        name=Widgets.TextField(new Rect(0,30,r.width,28),name,CircuitFile.MaxNameLength);
        if(Widgets.ButtonText(new Rect(r.width-120,r.height-34,120,32),"OK".Translate()) && !string.IsNullOrWhiteSpace(name)){done(name.Trim());Close();}
    }
}

internal sealed class CircuitImportWindow : PitWallWindow {
    readonly Map map;
    string text="",status;
    CircuitReport.Result report;
    CircuitFileResult file;
    CircuitPlan plan;
    Vector2 scrollText,scrollReport;
    List<CircuitExchange.Entry> files;
    public override Vector2 InitialSize=>new(760,620);
    internal CircuitImportWindow(Map map){this.map=map;doCloseX=true;draggable=true;forcePause=false;absorbInputAroundWindow=false;closeOnClickedOutside=false;}
    static string P(string key)=>("RR_Planner"+key).Translate();
    public override void DoWindowContents(Rect inRect){
        float x=WindowHeader(new(0,0,inRect.width,40),P("ImportTitle"));
        if(Widgets.CloseButtonFor(inRect)){Close();return;}
        var r=inRect.ContractedBy(10);r.yMin=48;
        Wrap(new(r.x,r.y,r.width,34),P("ImportHelp"),Muted);
        float y=r.y+38;
        float half=(r.width-10)/2;
        if(RaceUI.Button(new(r.x,y,140,24),P("Paste"))){
            var clip=GUIUtility.systemCopyBuffer??"";
            SetText(clip);if(status==null)Check();
        }
        if(RaceUI.Button(new(r.x+144,y,140,24),P("FromFile"))){
            SetText("");files=CircuitExchange.List();
            var options=files.Select(f=>new FloatMenuOption(Path.GetFileName(f.File),()=>{SetText(f.Text??"",f.Error);if(status==null)Check();})).ToList();
            if(options.Count==0)options.Add(new FloatMenuOption(P("NoFiles"),null){Disabled=true});
            Find.WindowStack.Add(new FloatMenu(options));
        }
        if(RaceUI.Button(new(r.x+288,y,half-288,24),P("Validate")))Check();
        y+=30;
        var textRect=new Rect(r.x,y,half,r.yMax-y-34);
        var inner=new Rect(0,0,textRect.width-16,Mathf.Max(textRect.height,RaceUI.WrappedHeight(text,textRect.width-16,Text.Font)+20));
        Widgets.BeginScrollView(textRect,ref scrollText,inner);
        string edited=Widgets.TextArea(inner,text);
        if(edited!=text)SetText(edited);
        Widgets.EndScrollView();
        var reportRect=new Rect(r.x+half+10,y,half,r.yMax-y-34);
        Fill(reportRect,Panel);
        string shown=status??report?.Text??P("NotValidated");
        var reportArea=reportRect.ContractedBy(4);
        float reportHeight=RaceUI.WrappedHeight(shown,reportArea.width-RaceUI.ScrollGutter,GameFont.Tiny)+8;
        float reportWidth=RaceUI.BeginScroll(reportArea,ref scrollReport,reportHeight);
        RaceUI.Label(new(0,0,reportWidth,reportHeight),shown,report==null?Muted:report.Buildable?Ink:Bad,TextAnchor.UpperLeft,GameFont.Tiny,true);
        RaceUI.EndScroll(ref scrollReport);
        float by=r.yMax-28,bw=(r.width-16)/5;
        bool ok=report?.Buildable==true;
        if(RaceUI.Button(new(r.x,by,bw,26),P("CopyReport"),report!=null?Style.Default:Style.Disabled))CircuitExchange.Copy(report.Text);
        if(RaceUI.Button(new(r.x+(bw+4),by,bw,26),P("LoadPlanner"),file?.Ok==true?Style.Default:Style.Disabled)){CircuitExchange.OpenInPlanner(map,file.Design,file.Name??P("Imported"));Close();}
        if(RaceUI.Button(new(r.x+2*(bw+4),by,bw,26),P("PlacePreview"),ok?Style.Primary:Style.Disabled)){CircuitExchange.Preview(CircuitSet.From(plan,file.Name??P("Imported")));Close();}
        if(RaceUI.Button(new(r.x+3*(bw+4),by,bw,26),P("SaveTemplate"),file?.Ok==true?Style.Default:Style.Disabled))CircuitExchange.SaveTemplate(file.Name??"circuit",text);
        if(RaceUI.Button(new(r.x+4*(bw+4),by,bw,26),P("AiAssist")))Find.WindowStack.Add(new CircuitPromptWindow(map));
    }
    void SetText(string value,string error=null){
        file=null;plan=null;report=null;
        status=Encoding.UTF8.GetByteCount(value)>CircuitFile.MaxBytes?P("TooLargePaste"):error;
        text=status==null?value:"";
        scrollReport=Vector2.zero;
    }
    void Check(){
        if(status!=null && text.Length==0)return;
        status=null;
        report=CircuitExchange.Validate(text,out file,out plan);
    }
    static void Wrap(Rect r,string s,Color c)=>RaceUI.Label(r,s,c,TextAnchor.UpperLeft,GameFont.Tiny,true);
}

// Copies a prompt for an outside chat assistant. Map data is included only when ticked.
internal sealed class CircuitPromptWindow : PitWallWindow {
    readonly Map map;
    string length="360",corners="",reference="";
    int width=7;
    CornerStyle style=CornerStyle.Balanced;
    bool includeMap=true,sketch,viewOnly,gradeOne=true;
    public override Vector2 InitialSize=>new(560,500);
    internal CircuitPromptWindow(Map map){this.map=map;doCloseX=true;draggable=true;forcePause=false;absorbInputAroundWindow=false;closeOnClickedOutside=true;}
    static string P(string key)=>("RR_Planner"+key).Translate();
    public override void DoWindowContents(Rect inRect){
        WindowHeader(new(0,0,inRect.width,40),P("AiTitle"));
        if(Widgets.CloseButtonFor(inRect)){Close();return;}
        var r=inRect.ContractedBy(12);r.yMin=50;
        float y=r.y;
        string help=P("AiHelp");float helpHeight=Mathf.Ceil(RaceUI.WrappedHeight(help,r.width,GameFont.Tiny));
        RaceUI.Label(new(r.x,y,r.width,helpHeight),help,Muted,TextAnchor.UpperLeft,GameFont.Tiny,true);y+=helpHeight+4;
        void Row(string label,Action<Rect> draw){RaceUI.Label(new(r.x,y,150,26),label,Ink);draw(new(r.x+154,y,r.width-154,26));y+=30;}
        Row(P("AiLength"),rr=>length=Widgets.TextField(rr,length,5));
        Row(P("AiWidth"),rr=>{if(RaceUI.Button(rr,width.ToString()))width=width>=13?3:width+2;});
        Row(P("Style"),rr=>{if(RaceUI.Button(rr,P("Style"+style)))style=(CornerStyle)(((int)style+1)%3);});
        Row(P("AiCorners"),rr=>corners=Widgets.TextField(rr,corners,200));
        Row(P("AiReference"),rr=>reference=Widgets.TextField(rr,reference,200));
        Widgets.CheckboxLabeled(new(r.x,y,r.width,26),P("AiGradeOne"),ref gradeOne);y+=28;
        Widgets.CheckboxLabeled(new(r.x,y,r.width,26),P("AiIncludeMap"),ref includeMap);y+=28;
        if(includeMap){
            Widgets.CheckboxLabeled(new(r.x+20,y,r.width-20,26),P("AiViewOnly"),ref viewOnly);y+=28;
            Widgets.CheckboxLabeled(new(r.x+20,y,r.width-20,26),P("AiSketch"),ref sketch);y+=28;
        }
        float bw=(r.width-8)/2;
        if(RaceUI.Button(new(r.x,r.yMax-30,bw,28),P("CopyZh"),Style.Primary))CircuitExchange.Copy(Build(true));
        if(RaceUI.Button(new(r.x+bw+8,r.yMax-30,bw,28),P("CopyEn"),Style.Primary))CircuitExchange.Copy(Build(false));
    }
    CellRect Region(){
        if(!viewOnly)return new CellRect(0,0,map.Size.x,map.Size.z);
        return Find.CameraDriver.CurrentViewRect.ClipInsideMap(map);
    }
    string Build(bool zh){
        double? target=double.TryParse(length,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var l) && l>50 && l<3000?l:null;
        var q=new PromptRequest{Chinese=zh,MapWidth=includeMap?map.Size.x:0,MapHeight=includeMap?map.Size.z:0,TargetLength=target,Width=width,Style=style,
            Corners=corners,Reference=reference,GradeOne=gradeOne};
        if(includeMap){
            var region=Region();
            q=q with {RegionWidth=region.Width,RegionHeight=region.Height};
            if(sketch){
                int scale=Math.Max(1,(int)Math.Ceiling(Math.Max(region.Width,region.Height)/64.0));
                var rows=new List<string>();
                for(int z=region.maxZ;z>=region.minZ;z-=scale){
                    var row=new StringBuilder();
                    for(int x=region.minX;x<=region.maxX;x+=scale)row.Append(Block(x,z-scale+1,scale));
                    rows.Add(row.ToString());
                }
                q=q with {RegionRows=rows.ToArray(),RowScale=scale};
            }
        }else q=q with {MapWidth=0,MapHeight=0};
        return CircuitPrompt.Build(q);
    }
    char Block(int x0,int z0,int scale){
        int water=0,total=0;bool road=false,blocked=false;
        for(int x=x0;x<x0+scale;x++)for(int z=Math.Max(0,z0);z<z0+scale;z++){
            var c=new IntVec3(x,0,z);
            if(!c.InBounds(map))continue;
            total++;
            var terrain=c.GetTerrain(map);
            if(terrain.defName is "RR_Asphalt" or "RR_PitAsphalt")road=true;
            else if(terrain.IsWater)water++;
            if(c.Fogged(map) || c.GetEdifice(map)!=null || !c.Walkable(map) && !terrain.IsWater)blocked=true;
        }
        return road?'R':blocked?'#':total>0 && water*2>=total?'~':'.';
    }
}

// The blueprint library window: built-in templates, official circuits (read-only),
// the player's own templates and circuits on this map.
internal sealed class CircuitLibraryWindow : PitWallWindow {
    enum Page { Templates, Official, Mine, Map }
    readonly Map map;
    Page page;
    Vector2 scroll;
    List<CircuitExchange.Entry> mine;
    static readonly Dictionary<CircuitTemplate,CircuitSet> sets=new();
    public override Vector2 InitialSize=>new(820,Mathf.Min(720,UI.screenHeight-80));
    internal CircuitLibraryWindow(Map map){this.map=map;doCloseX=true;draggable=true;forcePause=false;absorbInputAroundWindow=false;}
    static string P(string key)=>("RR_Planner"+key).Translate();
    static string P(string key,params NamedArgument[] args)=>("RR_Planner"+key).Translate(args);
    static CircuitSet SetOf(CircuitTemplate t){if(!sets.TryGetValue(t,out var s))sets[t]=s=CircuitSet.From(t);return s;}
    public override void DoWindowContents(Rect inRect){
        WindowHeader(new(0,0,inRect.width,40),"RR_Library".Translate());
        if(Widgets.CloseButtonFor(inRect)){Close();return;}
        var r=inRect.ContractedBy(10);r.yMin=46;
        float tab=120;
        foreach(var (p,i) in ((Page[])Enum.GetValues(typeof(Page))).Select((p,i)=>(p,i))){
            if(Tab(new(r.x+i*tab,r.y,tab,26),P("Lib"+p),page==p)){page=p;scroll=Vector2.zero;if(p==Page.Mine)mine=null;if(p==Page.Map)exports.Clear();}
        }
        if(RaceUI.Button(new(r.xMax-264,r.y,128,24),P("Import")))Find.WindowStack.Add(new CircuitImportWindow(map));
        if(RaceUI.Button(new(r.xMax-132,r.y,132,24),P("AiAssist")))Find.WindowStack.Add(new CircuitPromptWindow(map));
        var body=new Rect(r.x,r.y+32,r.width,r.height-32);
        var rows=Rows().ToList();
        const float rowH=108;
        var view=new Rect(0,0,RaceUI.BeginScroll(body,ref scroll,rows.Count*rowH),body.height);
        float y=0;
        if(page==Page.Mine){RaceUI.Label(new(0,0,view.width,22),P("MineFolder",CircuitExchange.Folder),Muted,TextAnchor.MiddleLeft,GameFont.Tiny);y=24;}
        if(rows.Count==0)RaceUI.Label(new(0,y,view.width,40),page==Page.Mine?P("NoFiles"):P("NoCircuits"),Muted);
        int index=0;
        foreach(var row in rows){
            var rr=new Rect(0,y,view.width,rowH-4);
            RowBackground(rr,index++,false,false);
            row(rr);
            y+=rowH;
        }
        RaceUI.EndScroll(ref scroll);
    }
    readonly Dictionary<TrackDesign,(CircuitPlan plan,CircuitSet set,bool exact)> exports=new();
    IEnumerable<Action<Rect>> Rows(){
        switch(page){
            case Page.Templates:
                foreach(var t in CircuitTemplates.Library){
                    var tt=t;
                    yield return r=>Row(r,SetOf(tt),CircuitLibrary.TemplateLabel(tt),("RR_Use_"+tt.Id.Replace('-','_')).Translate(tt.PreviewMetres),new (string,Action,bool)[]{
                        (P("QuickPlace"),()=>{var tool=new CircuitLibrary();tool.Choose(tt);Find.DesignatorManager.Select(tool);Close();},true),
                        (P("LoadPlanner"),()=>{CircuitExchange.OpenInPlanner(map,tt.PlannerDesign(),CircuitLibrary.TemplateLabel(tt));Close();},true),
                        (P("ExportClipboard"),()=>CircuitExchange.Copy(CircuitExchange.TemplateJson(tt,out _)),true),
                    });
                }
                break;
            case Page.Official:
                foreach(var t in CircuitTemplates.Official){
                    var tt=t;
                    yield return r=>Row(r,SetOf(tt),CircuitLibrary.TemplateLabel(tt),("RR_Style_"+tt.Id.Replace('-','_')).Translate()+" · "+tt.PreviewMetres+" m",new (string,Action,bool)[]{
                        (P("LoadPlanner"),()=>{CircuitExchange.OpenInPlanner(map,tt.PlannerDesign(),P("CopyName",CircuitLibrary.TemplateLabel(tt)));Close();},true),
                        (P("ExportClipboard"),()=>CircuitExchange.Copy(CircuitExchange.TemplateJson(tt,out _)),true),
                    });
                }
                break;
            case Page.Mine:
                mine??=CircuitExchange.List();
                foreach(var e in mine){
                    var entry=e;
                    bool ok=entry.Result?.Ok==true;
                    var set=ok?entry.Set:null;
                    string note=!ok?P("InvalidFile"):set==null?P("NotBuildable"):entry.Result.Description??"";
                    yield return r=>Row(r,set,entry.Name+"  ·  "+Path.GetFileName(entry.File),note,new (string,Action,bool)[]{
                        (P("QuickPlace"),()=>{CircuitExchange.Preview(set);Close();},set!=null && entry.Plan.Buildable),
                        (P("LoadPlanner"),()=>{CircuitExchange.OpenInPlanner(map,entry.Result.Design,entry.Name);Close();},ok),
                        (P("ExportClipboard"),()=>CircuitExchange.Copy(entry.Text),entry.Text!=null),
                        (P("Rename"),()=>Find.WindowStack.Add(new CircuitRenameWindow(entry.Name,n=>{CircuitExchange.Rename(entry,n);mine=null;})),ok),
                        (P("Duplicate"),()=>{CircuitExchange.Duplicate(entry);mine=null;},ok),
                        (P("Delete"),()=>Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(P("ConfirmDelete",Path.GetFileName(entry.File)),()=>{CircuitExchange.Delete(entry);mine=null;},true)),true),
                    });
                }
                break;
            default:
                var store=map.GetComponent<TrackSketches>();
                foreach(var slot in store.Designs.Where(s=>s.Layout!=null).ToList()){
                    var s=slot;
                    if(!exports.TryGetValue(s.Layout,out var export)){
                        var candidate=CircuitPlanner.Plan(DesignSolver.Solve(s.Layout));
                        var designSet=CircuitSet.From(candidate,s.Label);
                        bool matches=s.planner && candidate.Buildable && designSet!=null &&
                            CircuitConstruction.Existing(map,s.Layout).SetEquals(designSet.Tiles.Select(t=>t.cell)) &&
                            designSet.Tiles.All(t=>GravelConstruction.Pos(t.cell).InBounds(map) && GravelConstruction.Pos(t.cell).GetTerrain(map)==t.terrain);
                        if(matches){
                            var check=CircuitConstruction.Check(map,store,designSet,Placement.Identity,s);
                            matches=check.Ok && !check.ChangesExisting && check.NewFacilities.Count==0 && check.Waiting.Count==0 &&
                                check.Kept==designSet.Facilities.Length && !s.autoVerify &&
                                (s.BlueprintViewingArea<0?designSet.Viewing.Length==0:ViewingArea.Resolve(map,s.BlueprintViewingArea)?.ActiveCells.Select(c=>new Cell(c.x,c.z)).ToHashSet().SetEquals(designSet.Viewing)==true);
                        }
                        exports[s.Layout]=export=(candidate,designSet,matches);
                    }
                    var (plan,set,exact)=export;
                    yield return r=>Row(r,set,s.Label,exact?P("MapExact"):P("MapNotExact"),new (string,Action,bool)[]{
                        (P("LoadPlanner"),()=>{store.Select(s);var brush=new SketchBrush();Find.DesignatorManager.Select(brush);Close();},true),
                        (P("ExportClipboard"),()=>CircuitExchange.Copy(CircuitFile.Write(s.Layout,s.Label,null,exact,exact?plan:null)),s.Layout.Points.Length>=3),
                        (P("SaveTemplate"),()=>CircuitExchange.SaveTemplate(s.Label,CircuitFile.Write(s.Layout,s.Label,null,exact,exact?plan:null)),s.Layout.Points.Length>=3),
                    });
                }
                int hand=map.listerBuildings.allBuildingsColonist.OfType<StartGate>().Count(g=>g.DesignId==null);
                if(hand>0)yield return r=>RaceUI.Label(r.ContractedBy(8),P("HandPaved",hand),Muted,TextAnchor.UpperLeft,GameFont.Tiny,true);
                break;
        }
    }
    void Row(Rect r,CircuitSet set,string title,string note,(string label,Action action,bool enabled)[] buttons){
        var thumb=new Rect(r.x+4,r.y+4,96,96);
        Fill(thumb,Field);
        if(set!=null)GUI.DrawTexture(thumb,set.Thumbnail());
        float x=thumb.xMax+10,w=r.width-x-150;
        RaceUI.Label(new(x,r.y+4,w,22),title,Ink);
        if(set!=null){
            RaceUI.Label(new(x,r.y+26,w,20),P("RowStats",set.Length.ToString("0"),set.SizeX,set.SizeZ,set.Slots,set.Recommended,set.Bays),Muted,TextAnchor.MiddleLeft,GameFont.Tiny);
            RaceUI.Label(new(x,r.y+44,w,20),P("RowCost",set.Steel,(set.Work/1000f).ToString("0.0"))+"  ·  "+(set.GradeOne?P("GradeOne"):P("Local")),Muted,TextAnchor.MiddleLeft,GameFont.Tiny);
        }
        RaceUI.Label(new(x,r.y+64,w,36),note??"",Muted,TextAnchor.UpperLeft,GameFont.Tiny,true);
        float bx=r.xMax-146,by=r.y+4;
        for(int i=0;i<buttons.Length;i++){
            var b=buttons[i];
            // One column of full-width buttons where they fit, otherwise two narrower columns.
            var br=buttons.Length<=4?new Rect(bx,by+i*24,144,22):new Rect(bx+(i%2)*74,by+(i/2)*24,70,22);
            if(RaceUI.Button(br,b.label,b.enabled?Style.Default:Style.Disabled))b.action();
        }
    }
}
