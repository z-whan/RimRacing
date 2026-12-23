using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Presentation;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;
using static RimRacing.Integration.PressText;

namespace RimRacing.Integration;

// The left column is an issue index. The right page always reads the classification as it stood
// on race day. The year-end page alone uses final standings.
internal sealed class PressWindow : PitWallWindow
{
    static readonly Color Paper=TeamRegistry.Tint(0xF2F0E7),Type=TeamRegistry.Tint(0x182731),
        Slate=TeamRegistry.Tint(0x4B5D63),GreenInk=TeamRegistry.Tint(0x08665D),Line=TeamRegistry.Tint(0xC4CCC5),
        Stop=TeamRegistry.Tint(0xAC352A),Graph=TeamRegistry.Tint(0x172934),Amber=TeamRegistry.Tint(0xFFB959),Pick=TeamRegistry.Tint(0xE4E7DC);
    readonly RaceArchive archive=Current.Game.GetComponent<RaceArchive>();
    readonly FraOffice office=FraOffice.Current;
    int[] years;
    int year,revision,annuals,shelfRevision;
    PressEdition issue;
    bool local,book;
    (PressRecord record,string tag,string value,string body)[] records=Array.Empty<(PressRecord,string,string,string)>();
    PressRace[] reports;
    string[] headlines;
    PressRace selected;
    FinishRow[] top;
    List<(string tag,string body)> notes;
    string title,kicker,source;
    Vector2 list,scroll;
    const int IndexHeight=57;

    internal readonly Dictionary<string,Rect> Layout=new();
    internal string Headline=>title;
    internal string SelectedEvent=>selected?.Id;
    internal int Year=>year;
    internal bool IsLocal=>local;
    internal bool IsRecords=>book;
    internal int RecordCount=>records.Length;
    void Mark(string name,Rect r){if(Event.current.type==EventType.Repaint)Layout[name]=r;}

    internal static void Open(int? year=null,string focus=null)
    {
        if(!RacingCareer.Local)return;
        if(year>0 && FraOffice.Current.Championships.GetValueOrDefault(year.Value)?.Final!=null &&
           !Current.Game.GetComponent<RaceArchive>().Annuals.Contains(year.Value)){
            AnnualWindow.Open();return;
        }
        var view=Find.WindowStack.WindowOfType<PressWindow>();
        if(view!=null){
            view.Load(year,focus);
            Find.WindowStack.Notify_ClickedInsideWindow(view);
        }else Find.WindowStack.Add(new PressWindow(year,focus));
    }

    PressWindow(int? requested,string focus)
    {
        draggable=true;forcePause=false;doCloseX=false;absorbInputAroundWindow=false;
        preventCameraMotion=false;closeOnClickedOutside=false;
        Load(requested,focus);
    }

    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-24,1080),Math.Min(UI.screenHeight-38,708));

    void Load(int? requested,string focus)
    {
        bool keep=book && focus==RecordBook;
        revision=archive.EventCount;annuals=office.Championships.Count;
        shelfRevision=archive.Annuals.Revision;
        years=archive.Annuals.Years.Where(y=>y<=FraOffice.Year).Append(FraOffice.Year).Distinct().OrderBy(y=>y).ToArray();
        local=requested==0;
        year=requested>0 && years.Contains(requested.Value)?requested.Value:years[^1];
        issue=local?null:archive.Edition(year);
        reports=local?archive.LocalReports().ToArray():issue.Races.Reverse().ToArray();
        headlines=reports.Select(RaceTitle).ToArray();
        var target=reports.FirstOrDefault(r=>r.Id==focus);
        if(target==null && (local || !issue.Closed && focus!="summary"))target=reports.FirstOrDefault();
        list=default;
        if(keep)ReadRecords();else Read(target);
    }

    // All years at once. The numbers follow the archive, see PressLedger.Records.
    const string RecordBook="records";
    void ReadRecords()
    {
        scroll=default;Layout.Clear();selected=null;book=true;
        var careers=archive.Careers();
        records=(careers?.Records()??Array.Empty<PressRecord>()).Select(r=>{var e=Entry(r);return (r,e.tag,e.value,e.body);}).ToArray();
        title=L("Records");notes=new();top=Array.Empty<FinishRow>();
        kicker=careers?.RecordsSince>0?L("RecordsSpan",careers.RecordsSince,FraOffice.Year):"";
        source=careers?.RecordsComplete==false?L("RecordsGap"):L("Source");
    }

    void Read(PressRace race)
    {
        book=false;scroll=default;Layout.Clear();selected=race;
        title=race==null?local?L("Waiting"):SeasonTitle(issue):RaceTitle(race);
        top=race?.Rows.Where(PressRace.Classified).Take(4).ToArray()??Array.Empty<FinishRow>();
        if(race==null){
            kicker=local?L("Club"):L("Issue",year)+"   /   "+L(issue.Closed?"Annual":"Update");
            source=local?"":L("ArchiveNote",issue.Races.Length,issue.Scheduled);
            notes=local?new():SeasonNotes(issue);
        }else{
            kicker=local?Venue(race)+(race.Winner.Day is int day?"   /   "+L("Day",day):""):
                year+"   /   "+L("Round",race.Number)+"   /   "+Venue(race);
            source=L(local?"LocalSource":"Source");
            notes=RaceNotes(race,issue,archive);
        }
    }

    public override void DoWindowContents(Rect r)
    {
        if(!RacingCareer.Local){Close(false);return;}
        if(revision!=archive.EventCount || shelfRevision!=archive.Annuals.Revision || annuals!=office.Championships.Count || years[^1]!=FraOffice.Year ||
            !local && issue.Closed!=(office.Championships.GetValueOrDefault(year)?.Final!=null))
            Load(local?0:year,book?RecordBook:selected?.Id??"summary");
        Fill(r,Surface);
        float x=WindowHeader(new(0,0,r.width,44),null,true,fixedLogoSlot:true);
        FitLabel(new(x,0,r.width-x-369,44),L("Name"),Ink,GameFont.Medium,true);
        var shelf=new Rect(r.width-339,8,145,28);
        Mark("shelf",shelf);
        if(Button(shelf,L("Shelf"),Style.Primary))AnnualWindow.Open();
        var history=new Rect(r.width-187,8,143,28);
        if(Button(history,L("Results")))FormulaRimHub.OpenHistory();
        if(Widgets.CloseButtonFor(r)){Close();return;}

        float side=Math.Clamp(r.width*.257f,170,271);
        if(Tab(new(6,45,side/2-6,32),L("GrandPrix"),!local) && local)Load(year,null);
        var nearby=new Rect(side/2,45,side/2-6,32);
        Mark("local",nearby);
        if(Tab(nearby,L("Club"),local) && !local)Load(0,null);
        float y=83;
        if(!local){
            int k=Array.IndexOf(years,year);
            var prev=new Rect(9,y,32,30);var next=new Rect(side-41,y,32,30);
            Mark("prev",prev);Mark("next",next);
            if(Button(prev,"◀",k>0?Style.Default:Style.Disabled)){Load(years[k-1],null);return;}
            if(Button(next,"▶",k<years.Length-1?Style.Default:Style.Disabled)){Load(years[k+1],null);return;}
            if(Button(new(44,y,side-88,30),year+"  ▾"))
                Find.WindowStack.Add(new FloatMenu(years.Reverse().Select(yr=>new FloatMenuOption(yr.ToString(),()=>Load(yr,null))).ToList()));
            y+=38;
            var cover=new Rect(9,y,side-18,48);
            Mark("annual",cover);
            bool open=selected==null && !book;
            Fill(cover,open?Selected:Mouse.IsOver(cover)?Hover:Control);
            Fill(new(9,y,4,48),Accent);
            FitLabel(new(21,y+2,side-38,24),L(issue.Closed?"Annual":"Update"),Accent,GameFont.Small,true);
            TinyFit(new(21,y+24,side-38,20),L("ArchiveNote",issue.Races.Length,issue.Scheduled),Muted);
            if(Widgets.ButtonInvisible(cover))Read(null);
            y+=52;
            var volume=new Rect(9,y,side-18,30);
            Mark("records",volume);
            Fill(volume,book?Selected:Mouse.IsOver(volume)?Hover:Control);
            Fill(new(9,y,4,30),Accent);
            FitLabel(new(21,y,side-38,30),L("Records"),Accent,GameFont.Small,true);
            if(Widgets.ButtonInvisible(volume))ReadRecords();
            y+=37;
        }
        SectionBar(new(0,y,side,24),L("News"),reports.Length.ToString());
        y+=24;
        var box=new Rect(0,y,side,r.height-y-4);
        float width=BeginScroll(box,ref list,IndexHeight*reports.Length);
        try{
            for(int i=0;i<reports.Length;i++){
                float rowY=i*IndexHeight;
                if(rowY+IndexHeight<list.y || rowY>list.y+box.height)continue;
                var race=reports[i];
                var row=new Rect(0,rowY,width,IndexHeight);
                bool current=race==selected;
                RowBackground(row,i,false,current);
                Fill(new(9,rowY+10,4,36),race.Winner.TeamColor is int c?TeamRegistry.Tint(c):Accent);
                string line=local?Venue(race)+(race.Winner.Day is int day?"  ·  "+L("Day",day):""):
                    race.Number.ToString("00")+"   "+Venue(race);
                TinyFit(new(21,rowY+5,width-27,21),line,current?Accent:Muted);
                FitLabel(new(21,rowY+24,width-27,26),headlines[i],Ink,GameFont.Small,current);
                Mark("item"+i,row);
                if(Widgets.ButtonInvisible(row))Read(race);
            }
        }finally{EndScroll(ref list);}
        DrawPaper(new Rect(side,44,r.width-side,r.height-44));
    }

    void DrawPaper(Rect area)
    {
        Fill(area,Paper);
        float margin=area.width<540?13:22;
        float width=Math.Max(120,area.width-margin*2-ScrollGutter);
        float titleHeight=Math.Max(35,WrappedHeight(title,width,GameFont.Medium))+5;
        float tagWidth=Math.Min(width*.22f,134);
        float lineWidth=width-tagWidth-12;
        float NoteHeight(string note)=>Math.Max(32,WrappedHeight(note,lineWidth,GameFont.Small)+14);
        float RecordHeight(string body)=>34+WrappedHeight(body,width-12,GameFont.Small)+13;
        bool empty=book?records.Length==0:selected==null && (local || issue.Drivers.Length==0 && notes.Count==0);
        float graphHeight=book?0:selected!=null?58+top.Length*28:issue?.Duel==true?180:0;
        float desired=68+titleHeight+graphHeight+(empty?118:book?records.Sum(n=>RecordHeight(n.body)):notes.Sum(n=>NoteHeight(n.body)))+24;
        BeginScroll(new Rect(area.x,area.y,area.width,area.height-47),ref scroll,desired);
        try{
            float x=margin,y=13;
            var stamp=new Rect(x,y,Math.Min(154,width*.42f),23);
            Fill(stamp,selected!=null?Stop:GreenInk);
            FitLabel(stamp.ContractedBy(2),L(book?"RecordsStamp":selected!=null?"News":issue?.Closed==true?"Annual":"Summary"),Color.white,GameFont.Tiny,true,TextAnchor.MiddleCenter);
            FitLabel(new(stamp.xMax+9,y,width-stamp.width-9,23),kicker,Slate,GameFont.Small,true,TextAnchor.MiddleRight);
            y+=29;
            Label(new(x,y,width,titleHeight),title,Type,TextAnchor.MiddleLeft,GameFont.Medium,true);
            y+=titleHeight+3;Fill(new(x,y,width,2),Type);y+=9;
            if(empty){
                Label(new(x,y,width,100),L("Empty"),Slate,TextAnchor.MiddleLeft,GameFont.Small,true);
                return;
            }
            if(book)foreach(var (record,tag,value,body) in records){
                var row=new Rect(x,y,width,RecordHeight(body));
                if(Mouse.IsOver(row))Fill(row,Pick);
                FitLabel(new(x+6,y+5,width*.44f-10,27),tag,GreenInk,GameFont.Small,true);
                FitLabel(new(x+width*.44f,y+5,width*.56f-6,27),value,Type,GameFont.Small,true,TextAnchor.MiddleRight);
                Label(new(x+6,y+34,width-12,row.height-42),body,Type,TextAnchor.UpperLeft,GameFont.Small,true);
                Fill(new(x,row.yMax-1,width,1),Line);
                Mark("record"+record.Kind,row);
                TooltipHandler.TipRegion(row,L(record.Last!=null && record.Row!=null || record.Kind==RecordKind.Comeback?"RecordOpenRace":"RecordOpenDriver"));
                if(Widgets.ButtonInvisible(row))Follow(record);
                y+=row.height;
            }
            void Note(int i){
                var note=notes[i];
                float height=NoteHeight(note.body);
                FitLabel(new(x+1,y+6,tagWidth-4,23),note.tag,GreenInk,GameFont.Small,true);
                Label(new(x+tagWidth+8,y+4,lineWidth,height-8),note.body,Type,TextAnchor.MiddleLeft,GameFont.Small,true);
                Fill(new(x,y+height-1,width,1),Line);
                y+=height;
            }
            if(notes.Count>0)Note(0);
            if(graphHeight>0){
                var graph=new Rect(x,y+7,width,graphHeight-9);
                if(selected!=null)Grid(graph);else Timeline(graph);
                y+=graphHeight+6;
            }
            for(int i=1;i<notes.Count;i++)Note(i);
            FitLabel(new(x,y+5,width,20),source,Slate,GameFont.Tiny,false,TextAnchor.MiddleRight);
        }finally{EndScroll(ref scroll);}
        Actions(new Rect(area.x,area.yMax-47,area.width,47));
    }

    static void Follow(PressRecord record)
    {
        if(record.Last!=null && record.Row!=null || record.Kind==RecordKind.Comeback)Find.WindowStack.Add(new HistoryWindow(eventId:record.Last.Id));
        else RaceWindows.Career(record.Holder.Id,record.Holder.Name);
    }

    void Actions(Rect r)
    {
        Fill(r,TitleBar);
        if(book){
            FitLabel(new(r.x+12,r.y,r.width-24,r.height),L("RecordsHelp"),Muted,GameFont.Small,false,TextAnchor.MiddleCenter);
            return;
        }
        var race=selected;
        var driver=race?.Winner.CompetitorKey??issue?.Drivers.FirstOrDefault()?.Id;
        var team=race?.Winner.TeamId??issue?.Teams.FirstOrDefault()?.Id;
        var target=race??issue?.Closest;
        float w=(r.width-24)/3;
        Rect At(int n)=>new(r.x+6+n*(w+6),r.y+7,w,32);
        Mark("driver",At(0));Mark("team",At(1));Mark("results",At(2));
        if(Button(At(0),L("ViewDriver"),driver==null?Style.Disabled:Style.Default))
            RaceWindows.Career(driver,race?.Winner.DriverName??issue?.Drivers.FirstOrDefault()?.Name);
        if(Button(At(1),L("ViewTeam"),team==null?Style.Disabled:Style.Default))
            Find.WindowStack.Add(new HistoryWindow(team:team,eventId:race?.Id??
                issue?.Races.LastOrDefault(r=>r.Rows.Any(x=>x.TeamId==team))?.Id));
        if(Button(At(2),L(race==null?"Closest":"ViewResult"),target==null?Style.Disabled:Style.Primary)){
            if(race==null)Read(target);else Find.WindowStack.Add(new HistoryWindow(eventId:target.Id));
        }
    }

    void Grid(Rect r)
    {
        Fill(r,Graph);
        float nameWidth=Math.Min(r.width*.31f,192),start=r.x+14+nameWidth,end=r.xMax-50;
        FitLabel(new(r.x+12,r.y+4,r.width-24,23),L("GridFinish"),Ink,GameFont.Small,true);
        float rowY=r.y+29;
        for(int i=0;i<top.Length;i++){
            var f=top[i];var row=new Rect(r.x+6,rowY,r.width-12,27);
            var color=f.TeamColor is int rgb?TeamRegistry.Tint(rgb):Muted;
            if(Mouse.IsOver(row))Fill(row,Hover);
            Fill(new(r.x+12,rowY+5,4,17),color);
            FitLabel(new(r.x+21,rowY,nameWidth-15,27),Driver(f),Ink);
            int gain=PressRace.Gain(f);
            FitLabel(new(start,rowY,36,27),f.Grid>0?"P"+f.Grid:"—",Muted);
            float left=start+39,right=Math.Max(left+8,end-50);
            Fill(new(left,rowY+13,right-left,1),Frame);
            if(f.Grid is >=1 and <=20 && right-left>48){
                // One shared scale, P1 at the right. A hollow start and a filled finish are
                // two recorded positions, with no implication about in-race timing or overtakes.
                float Place(int rank)=>right-(right-left)*(rank-1)/Math.Max(1,selected.Rows.Length-1);
                float from=Math.Clamp(Place(f.Grid),left,right),to=Math.Clamp(Place(f.Rank.Value),left,right);
                var tint=gain>0?Accent:gain<0?Amber:Muted;
                Fill(new(Math.Min(from,to),rowY+12,Math.Abs(to-from),3),tint);
                Fill(new(from-4,rowY+9,8,9),tint);
                Fill(new(from-2,rowY+11,4,5),Graph);
                Fill(new(to-4,rowY+9,8,9),tint);
            }
            string net=gain>0?"+"+gain:gain<0?gain.ToString():"—";
            FitLabel(new(end-43,rowY,40,27),net,gain>0?Accent:gain<0?Amber:Muted,GameFont.Small,true,TextAnchor.MiddleCenter);
            FitLabel(new(end,rowY,42,27),"P"+f.Rank,Ink,GameFont.Small,true,TextAnchor.MiddleCenter);
            if(f.CompetitorKey!=null && Widgets.ButtonInvisible(row))RaceWindows.Career(f.CompetitorKey,f.DriverName);
            rowY+=28;
        }
        TinyFit(new(r.x+12,r.yMax-22,r.width-24,20),L("NoPath"),Muted);
    }

    void Timeline(Rect r)
    {
        Fill(r,Graph);
        float x=r.x+14,w=r.width-28,y=r.y+11;
        var chart=issue.Chart;
        int max=Math.Max(1,chart[^1].Leader);
        float step=w/chart.Length;
        for(int j=0;j<2;j++){
            var driver=issue.Drivers[j];
            Color color=j==0?Accent:Amber;
            float ox=x+j*w*.5f;
            Fill(new(ox,y+6,9,9),color);
            FitLabel(new(ox+14,y-3,w*.5f-20,26),Driver(driver)+"    "+L("Pts",driver.Points),color,GameFont.Small,true);
        }
        float baseline=r.yMax-46;
        for(int k=0;k<3;k++)Fill(new(x,baseline-k*41,w,1),FrameHud);
        Vector2 Dot(int i,int series)=>new(x+step*(i+.5f),baseline-82f*(series==0?chart[i].Leader:chart[i].Challenger)/max);
        for(int line=1;line>=0;line--){
            var color=line==0?Accent:Amber;
            for(int i=0;i<chart.Length;i++){
                var point=Dot(i,line);
                if(i>0)Widgets.DrawLine(Dot(i-1,line),point,color,2);
                Fill(new(point.x-3,point.y-3,6,6),color);
            }
        }
        for(int i=0;i<chart.Length;i++){
            var p=chart[i];var area=new Rect(x+i*step,y+24,step,117);
            var strip=new Rect(area.x,baseline+2,step,22);
            if(Mouse.IsOver(area)){
                Fill(new(area.center.x-1,area.y,2,91),Muted);
                TooltipHandler.TipRegion(area,Venue(p.Race)+"\n"+Driver(issue.Drivers[0])+"   "+p.Leader+"\n"+Driver(issue.Drivers[1])+"   "+p.Challenger);
            }
            Tiny(strip,p.Race.Number.ToString("00"),Mouse.IsOver(area)?Ink:Muted,TextAnchor.MiddleCenter);
            Mark("round"+p.Race.Number,area);
            if(Widgets.ButtonInvisible(area)){Read(p.Race);return;}
        }
        TinyFit(new(x,r.yMax-22,w,20),L("Curve")+"   /   "+L("ChartHelp"),Muted);
    }
}
