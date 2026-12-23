using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// Display names are local to a window. Save keys, timing planes and record groups stay intact.
internal sealed class CircuitLabels {
    readonly Dictionary<string,string> names=new();
    internal CircuitLabels(){
        var book=FraOffice.Current.Book;
        foreach(var round in book.Seasons.Values.SelectMany(s=>s)){
            string label=FraWindow.RoundName(round);
            names[round.Venue]=label;
            names[round.Venue+"/"+round.Track]=label;
        }
        foreach(var entry in book.FormerCertificates.Values.Concat(book.Circuits.Values))
            names[entry.Id]=entry.Name;
        foreach(var map in Find.Maps)
            foreach(var gate in map.listerBuildings.allBuildingsColonist.OfType<StartGate>())
                if(gate.CourseKey!=null)names[gate.CourseKey]=gate.CourseLabel;
    }
    internal string Resolve(string key){
        if(string.IsNullOrEmpty(key))return null;
        if(names.TryGetValue(key,out var cached))return cached;
        // A venue may include a template revision (@4), then a timing-plane suffix (@...).
        int at=key.LastIndexOf('@');
        string course=at<0?key:key[..at];
        if(!names.TryGetValue(course,out var label)){
            int slash=course.IndexOf('/');
            string track=slash<0?course:course[(slash+1)..];
            if(CircuitTemplates.Find(track) is {} template)label=CircuitLibrary.TemplateLabel(template);
            else if(slash>0)names.TryGetValue(course[..slash],out label);
        }
        return names[key]=string.IsNullOrWhiteSpace(label)?"RR_PastCourse".Translate().ToString():label;
    }
}

internal sealed class HistoryWindow : PitWallWindow {
    sealed class Meeting(FinishRow[] rows,CircuitLabels labels){
        internal readonly FinishRow[] Rows=rows;
        internal FinishRow First=>Rows[0];
        internal readonly string Circuit=labels.Resolve(rows[0].Circuit)??TypeName(rows[0].Meeting);
        internal readonly double? Best=rows.Min(r=>r.Best);
        internal readonly FinishRow Home=rows.FirstOrDefault(r=>r.TeamId==ColonyTeam.Id);
        internal readonly string Winner=rows.All(r=>r.Status==EntryStatus.DNS)?R("HistDNS"):
            rows.All(r=>r.Status==EntryStatus.Aborted)?R("HistAborted"):
            DriverText.Show(rows.FirstOrDefault(r=>r.Rank==1))??"—";
    }
    readonly FinishRow[] all;
    readonly Meeting[] meetings;
    readonly Dictionary<string,FinishRow> records;
    readonly Dictionary<string,GarageCar> garage;
    readonly Dictionary<Meeting,FinishRow> matches=new();
    static readonly MeetingType?[] types={null,MeetingType.FraGrandPrix,MeetingType.Open,MeetingType.Club,MeetingType.TimeTrial};
    string driver,team,car;
    Pawn person; // F2: the world pawn bound to a professional driver
    MeetingType? type;
    bool own;
    Meeting[] visible;
    Meeting selected;
    CareerTotals totals;
    FinishRow identity;
    internal Rect LineageButton {get;private set;}
    Vector2 listScroll,resultScroll;
    bool Filtered=>driver!=null || team!=null || car!=null;
    static string R(string key)=>("RR_"+key).Translate();
    internal static string TypeName(MeetingType type)=>R("Meeting"+type);
    static string Clock(double? t)=>t?.ToString("F3")??"—";
    string Vehicle(string id)=>id!=null && garage.TryGetValue(id,out var c)?c.LabelCap.ToString():id??"—";
    static Color TypeColor(MeetingType m)=>m==MeetingType.FraGrandPrix?Accent:m==MeetingType.Open?TeamInk:Muted;
    static Color TeamColor(FinishRow r)=>r?.TeamColor is int c?TeamRegistry.Tint(c):Muted;
    string driverLabel,initialKey,initialLabel;
    internal HistoryWindow(string driver=null,string team=null,string car=null,string eventId=null,string displayName=null){
        initialKey=driver;initialLabel=displayName;
        draggable=true;forcePause=false;doCloseX=false;absorbInputAroundWindow=false;preventCameraMotion=false;
        closeOnClickedOutside=false;layer=Find.WindowStack.Windows.Any(w=>w.layer==WindowLayer.Dialog)?WindowLayer.Dialog:WindowLayer.GameUI;
        all=Current.Game.GetComponent<RaceArchive>().History().ToArray();
        var labels=new CircuitLabels();
        meetings=all.GroupBy(r=>r.EventId).Reverse().Select(g=>new Meeting(g.OrderBy(r=>r.Rank??int.MaxValue).ToArray(),labels)).ToArray();
        records=all.Where(r=>r.Circuit!=null && (r.Best.HasValue || r.QualifyingBest.HasValue)).GroupBy(r=>r.Circuit)
            .ToDictionary(g=>g.Key,g=>g.OrderBy(RecordTime).First());
        garage=FraOffice.Assets().ToDictionary(c=>c.VehicleId);
        selected=meetings.FirstOrDefault(m=>m.First.EventId==eventId);
        Filter(driver,team,car);
    }
    static double? RecordTime(FinishRow r)=>r.Best.HasValue && r.QualifyingBest.HasValue?Math.Min(r.Best.Value,r.QualifyingBest.Value):r.Best??r.QualifyingBest;
    bool Match(FinishRow r)=>(driver==null || r.CompetitorKey==driver) && (team==null || r.TeamId==team) && (car==null || r.VehicleId==car);
    void Filter(string driver=null,string team=null,string car=null){
        this.driver=driver;this.team=team;this.car=car;
        var office=Verse.Current.Game.GetComponent<FraOffice>();var pro=office?.ProfessionalOf(driver);person=office?.PawnOf(pro);
        driverLabel=driver==initialKey && initialLabel!=null?DriverText.Show(driver,initialLabel):DriverText.Show(pro);
        var entries=all.Where(Match).ToArray();identity=entries.LastOrDefault();
        totals=Filtered?CareerTotals.Calculate(all,entries):null;Refresh();
    }
    void Refresh(){
        matches.Clear();
        foreach(var m in meetings){
            if(type.HasValue && m.First.Meeting!=type || own && m.Home==null)continue;
            var hit=m.Rows.FirstOrDefault(Match);if(hit!=null)matches.Add(m,hit);
        }
        visible=meetings.Where(matches.ContainsKey).ToArray();
        if(selected==null || !matches.ContainsKey(selected))selected=visible.FirstOrDefault();
        listScroll.y=Math.Max(0,Array.IndexOf(visible,selected))*50;resultScroll=default;
    }
    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-30,900),Math.Min(UI.screenHeight-40,620));
    public override void DoWindowContents(Rect r){
        Fill(r,Surface);
        float x=WindowHeader(new(0,0,r.width,40),null,fixedLogoSlot:true);
        string title=R("History");
        var titleRect=new Rect(x,0,Math.Min(146,r.width*.22f),40);
        Label(titleRect,title,Ink,TextAnchor.MiddleLeft,GameFont.Medium);
        if(Widgets.ButtonInvisible(titleRect))Reset();
        if(Filtered){
            x=titleRect.xMax;Tiny(new(x,0,12,40),"/",Muted);x+=14;
            var viewed=selected!=null?matches.GetValueOrDefault(selected)??identity:identity;
            string name=driver!=null?driverLabel??DriverText.Show(viewed)??driver:team!=null?viewed?.TeamName??team:Vehicle(car);
            float w=Math.Min(Math.Max(64,Text.CalcSize(name).x+34),r.width*.26f);
            var chip=new Rect(x,8,w,24);Fill(chip,Home);Border(chip,TeamRegistry.Tint(0x2F6A63));Fill(new(x,8,3,24),TeamColor(viewed));
            FitLabel(new(x+7,8,w-26,24),name,Ink);Label(new(x+w-19,8,18,24),"×",Ink);
            float space=Math.Max(0,r.width-chip.xMax-(person==null?144:234));
            if(team!=null && team!=ColonyTeam.Id && viewed?.Meeting==MeetingType.FraGrandPrix){
                LineageButton=new(chip.xMax+8,6,Math.Min(164,space),28);
                if(Button(LineageButton,PressText.L("Lineage"),Style.Primary))Find.WindowStack.Add(new LineageWindow(team,all,layer));
            }else{
                string kind=driver!=null?"RR_HistKindDriver".Translate(viewed?.TeamName??"—").ToString():R(team!=null?"HistKindTeam":"HistKindCar");
                FitLabel(new(chip.xMax+6,0,space,40),kind,Muted,GameFont.Tiny);
            }
            if(person!=null && Button(new(r.width-226,8,88,24),R("HistPerson"),false))Find.WindowStack.Add(new Dialog_InfoCard(person));
            if(Widgets.ButtonInvisible(chip))Reset();
        }
        Tiny(new(r.width-134,0,101,40),visible.Length==1?R("HistOneEvent"):"RR_HistEvents".Translate(visible.Length).ToString(),Muted,TextAnchor.MiddleRight);
        if(Widgets.CloseButtonFor(r)){Close();return;}
        float y=40;
        if(Filtered){
            int[] values={totals.Starts,totals.Wins,totals.Poles,totals.Podiums,totals.Fastest,totals.Retired};
            string[] labels={"Starts","Wins","Poles","Podiums","Fastest","Retired"};
            for(int i=0;i<6;i++){
                var box=new Rect(i*r.width/6,y,r.width/6,58);Fill(box,Panel);
                if(i>0)Fill(new(box.x,y+5,1,48),Rule);
                BigNumber(new(box.x,y,box.width,36),"<b>"+values[i]+"</b>",Ink,20);
                Tiny(new(box.x,y+34,box.width,20),R("Profile"+labels[i]),Muted,TextAnchor.MiddleCenter);
            }
            y+=58;
        }
        float buttons=r.width-147;
        float[] weights={.11f,.30f,.24f,.19f,.16f};x=0;
        for(int i=0;i<types.Length;i++){
            var choice=types[i];var b=new Rect(x+1,y+3,buttons*weights[i]-2,30);x+=buttons*weights[i];
            if(Button(b,choice.HasValue?TypeName(choice.Value):R("HistAll"),type==choice)){type=choice;Refresh();}
        }
        bool before=own;Widgets.CheckboxLabeled(new(buttons+3,y+4,139,28),"RR_HistOwnOnly".Translate(ColonyTeam.Code),ref own);
        if(before!=own)Refresh();
        y+=36;float h=r.height-y-28;
        if(all.Length==0)Label(new(0,y,r.width,h),R("NoHistory"),Muted,TextAnchor.MiddleCenter);
        else{
            float left=Math.Min(330,r.width*.38f);
            DrawList(new(0,y,left,h));Fill(new(left,y,1,h),Rule);
            if(selected!=null)DrawResult(new(left+1,y,r.width-left-1,h));
        }
        FitLabel(new(7,r.height-28,r.width-14,28),R("HistFooter"),Muted,GameFont.Tiny);
    }
    void DriverResult(FinishRow row){
        if(row.CompetitorKey==null)return;
        if(RaceWindows.Driver(row.CompetitorKey)!=null)RaceWindows.Career(row.CompetitorKey);
        else Filter(driver:row.CompetitorKey);
    }
    void CarResult(FinishRow row){
        if(row.VehicleId==null)return;
        if(garage.TryGetValue(row.VehicleId,out var vehicle) && vehicle.Spawned)RaceWindows.OpenCar(vehicle);
        else Filter(car:row.VehicleId);
    }
    void Reset(){own=false;type=null;Filter();}
    void DrawList(Rect area){
        if(visible.Length==0){Label(area,R("HistNoMatch"),Muted,TextAnchor.MiddleCenter);return;}
        var view=new Rect(0,0,RaceUI.ContentWidth(area,visible.Length*50),visible.Length*50);
        RaceUI.BeginScroll(area,ref listScroll,view.height);
        try{for(int i=Math.Max(0,(int)listScroll.y/50);i<visible.Length && i*50<listScroll.y+area.height;i++){
            var m=visible[i];var f=m.First;var row=new Rect(0,i*50,view.width,49);RowBackground(row,i,false,m==selected);
            float split=row.width*.58f,y=row.y;
            string day=f.Day.HasValue?FraWindow.DayLabel(f.Day.Value):f.EventId;
            float dayWidth=Math.Min(Text.CalcSize(day).x+4,split*.52f);
            FitLabel(new(6,y,dayWidth,22),day,Muted,GameFont.Tiny);
            Tag(new(7+dayWidth,y+2,split-dayWidth-8,18),TypeName(f.Meeting),TypeColor(f.Meeting));
            FitLabel(new(6,y+22,split-8,25),m.Circuit,Ink);
            var hit=matches[m];string upper,lower;Color upperInk=Ink,lowerInk=Muted;
            if(Filtered){
                upper=hit.Status==EntryStatus.DNS?R("HistDNS"):hit.Rank.HasValue?"P"+hit.Rank:"DNF";
                lower=(hit.Grid>0?R("ProfileGrid")+" P"+hit.Grid:"—")+" · "+Clock(hit.Best);
                if(hit.Rank==1)upperInk=Accent;if(hit.Best.HasValue && hit.Best==m.Best)lowerInk=Purple;
            }else{
                upper=f.Meeting==MeetingType.TimeTrial && m.Best.HasValue?Clock(m.Best)+" s":m.Winner;
                lower=m.Home==null?"RR_HistNoOwn".Translate(ColonyTeam.Code).ToString():m.Home.Status!=EntryStatus.DNS && m.Home.Rank.HasValue?"RR_HistOwnBest".Translate(m.Home.Rank.Value,ColonyTeam.Code).ToString():R("Hist"+m.Home.Status);
                if(m.Home?.Rank<=3)lowerInk=Accent;
            }
            FitLabel(new(split,y,row.width-split-6,24),upper,upperInk,GameFont.Small,Filtered,TextAnchor.MiddleRight);
            FitLabel(new(split,y+24,row.width-split-6,22),lower,lowerInk,GameFont.Tiny,false,TextAnchor.MiddleRight);
            if(Widgets.ButtonInvisible(row)){selected=m;resultScroll=default;}
        }}finally{RaceUI.EndScroll(ref listScroll);}
    }
    void DrawResult(Rect area){
        var m=selected;var f=m.First;float x=area.x+6,w=area.width-12,y=area.y;
        string circuit=m.Circuit;
        FitLabel(new(x,y+3,w*.47f,32),circuit,Ink,GameFont.Medium,true);
        Tag(new(x+w*.48f,y+8,w*.32f,20),TypeName(f.Meeting),TypeColor(f.Meeting));
        FitLabel(new(x+w*.80f,y,w*.2f,35),f.EventId,Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
        string day=f.Day.HasValue?RDay(f.Day.Value)+" · ":"";
        var archive=Current.Game.GetComponent<RaceArchive>();
        if(archive.Replay(f.EventId) is {} key){
            // The newest races go when others follow, so what holds on to one is right beside it.
            bool kept=archive.ReplayKept;var hold=new Rect(x+w-300,y+38,112,30);
            if(Button(hold,R(kept?"ReplayIsKept":"ReplayKeep"),kept?Style.Disabled:Style.Default) && !kept && !RaceArchive.KeepFilm(f.EventId,key))ReplayWindow.Refused();
            TooltipHandler.TipRegion(hold,R(kept?"ReplayIsKeptTip":"ReplayNote"));
            if(Button(new(x+w-180,y+38,180,30),R("Replay")))ReplayWindow.Open(f.EventId,key,circuit+(f.Day.HasValue?" · "+FraWindow.DayLabel(f.Day.Value):""),layer);
            w-=308;
        }
        FitLabel(new(x,y+33,w,20),day+"RR_MeetingInfo".Translate(circuit,m.Rows.Length,m.Rows.Max(v=>v.CompletedLaps)?.ToString()??"—"),Muted,GameFont.Tiny);
        if(f.Circuit!=null && records.TryGetValue(f.Circuit,out var record))FitLabel(new(x,y+53,w,20),"RR_CircuitRecord".Translate(DriverText.Show(record)??"—",Clock(RecordTime(record))),Purple,GameFont.Tiny);
        var body=new Rect(area.x,y+100,area.width,area.height-100);
        float width=RaceUI.ContentWidth(body,m.Rows.Length*28);
        float scale=Math.Min(1,width/550);float flexible=width-380*scale;
        float[] widths={40*scale,58*scale,flexible*1.5f/2.75f,48*scale,flexible*1.25f/2.75f,36*scale,64*scale,64*scale,70*scale};
        string[] keys={"ProfilePos","ProfileGrid","HistDriver","ProfileTeam","ProfileCar","FraLaps","ProfileBest","HistTyreShort","ProfileState"};
        x=area.x;Fill(new(x,y+74,area.width,26),Stripe);
        for(int i=0;i<keys.Length;i++){
            FitLabel(new(x+2,y+74,widths[i]-4,26),R(keys[i]),Muted,GameFont.Tiny,false,i is 5 or 6?TextAnchor.MiddleRight:TextAnchor.MiddleLeft);x+=widths[i];
        }
        RaceUI.BeginScroll(body,ref resultScroll,m.Rows.Length*28);
        try{for(int i=Math.Max(0,(int)resultScroll.y/28);i<m.Rows.Length && i*28<resultScroll.y+body.height;i++){
            var row=m.Rows[i];var line=new Rect(0,i*28,width,27);bool home=row.TeamId==ColonyTeam.Id;
            RowBackground(line,i,home,Filtered && Match(row));x=0;int col=0;
            Rect Cell(){float v=widths[col++];var b=new Rect(x+2,line.y,v-4,27);x+=v;return b;}
            FitLabel(Cell(),row.Status!=EntryStatus.DNS && row.Rank.HasValue?"P"+row.Rank:"—",Ink,GameFont.Small,true);
            var grid=Cell();int change=row.Grid-(row.Rank??row.Grid);
            Tiny(grid,row.Grid>0?"P"+row.Grid:"—",Muted);
            if(row.Started && change!=0)Tiny(grid,(change>0?"▲":"▼")+Math.Abs(change),change>0?Good:Bad,TextAnchor.MiddleRight);
            void Link(Rect b,string name,Action action,bool enabled,Color color,bool bold=false,GameFont font=GameFont.Tiny){
                FitLabel(b,name,color,font,bold);
                if(enabled && Widgets.ButtonInvisible(b))action();
            }
            var driverCell=Cell();Fill(new(driverCell.x,driverCell.y+5,3,17),TeamColor(row));driverCell.xMin+=5;
            Link(driverCell,DriverText.Show(row)??"#"+row.DriverId,()=>DriverResult(row),row.CompetitorKey!=null,home?Accent:Ink,home,GameFont.Small);
            Link(Cell(),row.TeamCode??row.TeamId??"—",()=>Filter(team:row.TeamId),row.TeamId!=null,Muted);
            Link(Cell(),Vehicle(row.VehicleId),()=>CarResult(row),row.VehicleId!=null,Ink);
            Tiny(Cell(),row.CompletedLaps?.ToString()??"—",Muted,TextAnchor.MiddleRight);
            bool fastest=row.Best.HasValue && row.Best==m.Best;
            FitLabel(Cell(),Clock(row.Best),fastest?Purple:Ink,GameFont.Small,fastest,TextAnchor.MiddleRight);
            var tyres=Cell();var stints=row.Stints;
            int n=stints is {Length:>0}?stints.Length:row.StartingTyre.HasValue?1:0;
            var stopText="RR_HistStopCount".Translate(row.Stops).ToString();
            float ringSpace=Math.Max(11,tyres.width-24);
            float step=n<=1?0:Math.Min(11,(ringSpace-11)/(n-1));
            for(int j=0;j<n;j++)TyreRing(new(tyres.x+j*step,tyres.y+8,11,11),stints is {Length:>0}?stints[j]:row.StartingTyre.Value,11);
            Tiny(tyres,stopText,Muted,TextAnchor.MiddleRight);
            if(n>1 && step<11)TooltipHandler.TipRegion(tyres,string.Join(" → ",stints.Select(t=>R(t.ToString()))));
            FitLabel(Cell(),R("Hist"+row.Status),row.Status is EntryStatus.Retired or EntryStatus.Timeout?Bad:Muted,GameFont.Tiny);
        }}finally{RaceUI.EndScroll(ref resultScroll);}
    }
    static string RDay(int day)=>"RR_HistDay".Translate(day);
}
