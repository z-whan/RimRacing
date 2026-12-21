using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using RimWorld;
using Verse;
using RimRacing.Core;

namespace RimRacing.Integration;

internal sealed partial class FraWindow {
    int selectedYear=-1,selection=-1;
    internal Rect PressButton {get;private set;}
    (int year,int revision,int decisions,ChampionshipSeason season,CalendarRound[] rounds) cacheKey;
    FinishRow[] history=Array.Empty<FinishRow>();
    RaceUI.StandingsTable driversTable,teamsTable;
    ChampionshipSeason season;
    CalendarRound[] rounds;
    int next,teamRank;
    Vector2 detailScroll;
    float detailHeight=420;
    internal void Page(int index){tab=index;scroll=detailScroll=default;}
    static void TextCell(Rect r,string s,Color c,bool bold=false)=>RaceUI.FitLabel(r,s,c,GameFont.Small,bold);
    internal static Color StateColor(string state)=>state switch{
        "Ready" or "Registered"=>RaceUI.Good,"Entered" or "Confirmed" or "HomeReserved"=>RaceUI.Accent,
        "Invited" or "Underway" or "NoDriver" or "NoCar"=>RaceUI.Warn,
        "Declined" or "Aborted" or "NotHeld" or "Unfit" or "NoLicence" or "BusyCar"=>RaceUI.Bad,
        "Complete"=>RaceUI.Muted,_=>RaceUI.Disabled
    };
    string State(CalendarRound round){
        if(season?.Decisions.TryGetValue(round.Id,out var result)==true)return result;
        if(season?.OnSite.GetValueOrDefault(round.Id)==true || office.Round?.Id==round.Id)return "Underway";
        if(round.Home)return office.Book.Entries.ContainsKey(round.Id)?"Entered":"HomeReserved";
        if(season!=null && round.Day<season.FirstDay)return "Skipped";
        if(office.Entries.Invitations.TryGetValue(round.Id,out var invite))return invite.Reply.ToString();
        return Days(round)<0?"Elapsed":"Scheduled";
    }
    internal static string RoundName(CalendarRound round)=>!round.Home && CircuitTemplates.Find(round.Track) is {MapSize:175} t
        ?CircuitLibrary.TemplateLabel(t):round.Name;
    internal static string DayLabel(int day)=>"RR_FraDayAt".Translate(day);
    // FRA day N of a year is vanilla day N-1 of that year at longitude 0 (FraOffice.Day/Year); midday avoids the day boundary.
    internal static string VanillaDate(int year,int day)=>GenDate.DateFullStringAt((long)(year-GenDate.DefaultStartingYear)*GenDate.TicksPerYear+
        (long)(day-1)*GenDate.TicksPerDay+GenDate.TicksPerDay/2,Vector2.zero);
    // Display only: while hovered, show the vanilla date in place of the FRA day when it fits; otherwise keep the text and add a tooltip.
    static string HoverDate(Rect r,string normal,string swapped,string vanilla,GameFont font){
        if(!Mouse.IsOver(r))return normal;
        var old=Text.Font;Text.Font=font;bool fits=Text.CalcSize(swapped).x<=r.width;Text.Font=old;
        if(fits)return swapped;
        if(vanilla!=null)TooltipHandler.TipRegion(r,vanilla);
        return normal;
    }
    int Days(CalendarRound round)=>(year-FraOffice.Year)*60+round.Day-FraOffice.Day;
    string When(CalendarRound round)=>Days(round)<0?"RR_FraPassed".Translate(-Days(round)):"RR_FraInDays".Translate(Days(round));
    internal static string Track(CalendarRound round)=>!round.Home && CircuitTemplates.Find(round.Track) is {} t?("RR_Template_"+t.Id.Replace('-','_')).Translate().ToString():T(round.Home?"HomeCircuit":round.Track=="fr-stadium"?"StadiumLayout":"CircuitLayout");
    void RefreshTables(){
        rounds=office.Calendar(year);season=office.Championships.GetValueOrDefault(year);
        var archive=Current.Game.GetComponent<RaceArchive>();var key=(year,archive.EventCount,season?.Decisions.Count??0,season,rounds);
        if(key!=cacheKey){
            var ids=rounds.Select(r=>r.Id).ToHashSet();
            history=archive.History().Where(r=>r.Meeting==MeetingType.FraGrandPrix && ids.Contains(r.EventId)).ToArray();
            driversTable=teamsTable=null;cacheKey=key;teamRank=season?.Admission==null?0:
                Array.FindIndex(season.Final?.Teams??season.Table(history,true),s=>s.Id==ColonyTeam.Id)+1;
        }
        next=Array.FindIndex(rounds,r=>Days(r)>=0 && season?.Decisions.ContainsKey(r.Id)!=true && State(r)!="Skipped");
        if(selectedYear!=year || selection>=rounds.Length || selection<0 && rounds.Length>0){
            selection=next>=0?next:rounds.Length-1;scroll.y=Math.Max(0,selection-2)*34;selectedYear=year;detailScroll=default;
        }
    }
    // A read-only snapshot for the native info card. Never edit the faction
    // definition, which is shared by every world in this game process.
    sealed class ArchiveDef : Def {}
    ArchiveDef archiveCard;
    (int day,int year,bool beacon,bool unlocked) archiveKey;
    Def Archive(){
        var market=office.Market;
        var key=(FraOffice.Day,FraOffice.Year,market.Beacon,market.Unlocked);
        if(archiveCard!=null && key==archiveKey)return archiveCard;
        string L(string name,params NamedArgument[] args)=>("RR9_"+name).Translate(args);
        var text=new List<string>{L("Federation"),L("Founding"),L("Rules"),L("WorldTracks"),L("TrackOrigins")};
        if(market.Beacon){
            int age=DriverMarket.CalendarAge(FraOffice.Year,FraOffice.Day);
            text.Add(L("Beacon"));text.Add(L("Signal",age));
            text.Add(market.Unlocked?L("Found",age,DriverMarket.BiologicalAge(Find.TickManager.TicksGame/60000),DriverMarket.LegendFee):L("QuestGoal"));
        }
        archiveKey=key;
        return archiveCard=new ArchiveDef{defName="RR_FraArchive",label=L("Archives"),description=string.Join("\n\n",text)};
    }
    public override void DoWindowContents(Rect r){
        if(!RacingCareer.Local){Close(false);return;}
        RefreshTables();RaceUI.Fill(r,RaceUI.Panel);
        string title=T(tab is 4 or 5?"WorldTitle":"Authority");
        float start=RaceUI.WindowHeader(new(0,0,r.width,40),title,tab is not (4 or 5));
        var info=new Rect(start+CarStudio.Measure(title,GameFont.Medium)+8,8,24,24);
        Widgets.InfoCardButton(info,Archive());
        float pressX=Math.Max(info.xMax+5,r.width-386);
        PressButton=new Rect(pressX,6,Math.Min(153,Math.Max(65,r.width-pressX-45)),28);
        if(RaceUI.Button(PressButton,PressText.L("Name"),RaceUI.Style.Primary))PressWindow.Open(year);
        var today=new Rect(Math.Max(PressButton.xMax+6,r.width-222),0,Math.Max(0,Math.Min(184,r.width-PressButton.xMax-44)),40);string todayDate=VanillaDate(FraOffice.Year,FraOffice.Day);
        if(today.width>125)RaceUI.Tiny(today,HoverDate(today,FraOffice.Year+" · "+DayLabel(FraOffice.Day),todayDate,todayDate,GameFont.Tiny),RaceUI.Muted,TextAnchor.MiddleRight);
        string[] keys={"Calendar","WDC","WCC","Honours","Drivers","Teams","Circuits"};int[] pages={3,4,5,6,0,1,2};
        float x=5,group=Math.Min(102,r.width*.12f),step=(r.width-2*group-14)/7;
        for(int i=0;i<7;i++){
            if(i==0 || i==4){
                if(i==4)RaceUI.Fill(new(x,45,1,25),RaceUI.Rule);
                RaceUI.Tiny(new(x+3,40,group-5,36),T(i==0?"GroupChampionship":"GroupRegistry"),RaceUI.Disabled,TextAnchor.MiddleCenter);x+=group;
            }
            if(RaceUI.Tab(new(x,40,step-1,36),T(keys[i]),tab==pages[i]))Page(pages[i]);x+=step;
        }
        float top=76;
        if(tab is >=3 and <=5){SeasonStrip(new(0,76,r.width,46));top+=46;}
        var body=new Rect(0,top,r.width,r.height-top);
        if(tab is >=3 and <=5 && rounds.Length==0)RaceUI.Label(body,office.PlanningLabel,RaceUI.Muted,TextAnchor.MiddleCenter);
        else if(tab==3)DrawCalendar(body);
        else if(tab==4 || tab==5){
            if(season!=null){
                var board=tab==4?(driversTable??=new(season,rounds,history,false)):(teamsTable??=new(season,rounds,history,true));
                board.Draw(body,next<0?rounds.Length:next);
            }else RaceUI.Label(body,"RR_NoHistory".Translate(),RaceUI.Muted,TextAnchor.MiddleCenter);
        }else if(tab==2)Circuits(body);else Registration(body);
        if(Widgets.CloseButtonFor(r))Close();
    }
    void SeasonStrip(Rect r){
        RaceUI.Fill(r,RaceUI.RowB);
        int min=office.Book.Seasons.Keys.DefaultIfEmpty(FraOffice.Year).Min();
        if(RaceUI.Button(new(6,r.y+9,24,27),"◀",year>min?RaceUI.Style.Default:RaceUI.Style.Disabled)){year--;RefreshTables();}
        RaceUI.Label(new(31,r.y,65,46),year.ToString(),RaceUI.Ink,TextAnchor.MiddleCenter,GameFont.Medium);
        if(RaceUI.Button(new(96,r.y+9,24,27),"▶",year<FraOffice.Year+1?RaceUI.Style.Default:RaceUI.Style.Disabled)){year++;RefreshTables();}
        float width=Math.Min(250,r.width*.25f),x=135;
        int complete=rounds.Count(q=>State(q) is "Complete" or "Aborted");
        float segment=width/Math.Max(1,rounds.Length);
        if(segment<8)RaceUI.Meter(new(x,r.y+9,width,6),complete/(double)Math.Max(1,rounds.Length),RaceUI.Accent);
        else for(int j=0;j<rounds.Length;j++)RaceUI.Fill(new(x+j*segment,r.y+9,segment-2,6),State(rounds[j]) is "Complete" or "Aborted"?RaceUI.Accent:j==next?RaceUI.Warn:rounds[j].Home?TeamRegistry.Tint(0x2F6A63):RaceUI.Rule);
        RaceUI.Tiny(new(x,r.y+17,width,25),"RR_FraRoundsDone".Translate(complete,rounds.Length),RaceUI.Muted);
        x+=width+16;float right=r.width-192;
        RaceUI.Tiny(new(x,r.y,right-x-8,20),T("NextRound"),RaceUI.Muted);
        var nextBox=new Rect(x,r.y+18,right-x-8,26);
        if(next<0)TextCell(nextBox,"—",RaceUI.Ink,true);
        else{
            var n=rounds[next];string date=VanillaDate(year,n.Day);
            TextCell(nextBox,HoverDate(nextBox,RoundName(n)+" GP · "+DayLabel(n.Day)+" · "+When(n),RoundName(n)+" GP · "+date+" · "+When(n),date,GameFont.Small),RaceUI.Ink,true);
        }
        RaceUI.Fill(new(right,r.y+7,4,32),ColonyTeam.Paint(0));
        TextCell(new(right+9,r.y+2,181,22),ColonyTeam.Name+" · "+ColonyTeam.Code,RaceUI.Ink);
        string entry=season?.Admission!=null?"RR_FraOurSeason".Translate(teamRank):office.Entries.Applications.ContainsKey(year+1)?T("FiledEntry"):T("Unentered");
        RaceUI.FitLabel(new(right+9,r.y+23,181,21),entry,season?.Admission==null?RaceUI.Warn:RaceUI.Accent,GameFont.Tiny);
    }
    static readonly Dictionary<string,Texture2D> silhouettes=new();
    static Texture2D Silhouette(CircuitTemplate template){
        if(template==null || !template.Formula)return null;
        if(!silhouettes.TryGetValue(template.Id,out var texture))
            silhouettes[template.Id]=texture=ContentFinder<Texture2D>.Get("RimRacing/Calendar/"+template.Id,false);
        return texture;
    }
    void DrawCalendar(Rect r){
        float side=Math.Min(290,r.width*.34f),w=r.width-side;
        RaceUI.Fill(new(w,r.y,1,r.height),RaceUI.Rule);
        var view=new Rect(0,r.y+26,w,r.height-55);
        float tableW=RaceUI.ContentWidth(view,rounds.Length*34);
        // V1.1: the day column is sized to the longest day label in this language, so "Day 58" never truncates.
        float dayW;var priorFont=Text.Font;
        try{Text.Font=GameFont.Small;dayW=Mathf.Max(56,Text.CalcSize(DayLabel(60)).x+12);}finally{Text.Font=priorFont;}
        float flex=tableW-34-dayW-44;
        float[] parts={34,dayW,flex*.30f,flex*.27f,44,flex*.21f,flex*.22f};
        void Line(float top,int i){
            bool head=i<0;var q=head?null:rounds[i];float x=0;int col=0;
            void Cell(string value,Color ink,bool bold=false,string tip=null){
                var cell=new Rect(x+3,top,parts[col]-5,head?26:34);
                TooltipHandler.TipRegion(cell,tip??value);
                // V1.1: long circuit and state names truncate at body size instead of dropping to Tiny.
                RaceUI.FitLabel(cell,value,ink,head?GameFont.Tiny:GameFont.Small,bold);
                x+=parts[col++];
            }
            if(head){foreach(var label in new[]{"RD",T("Day"),"RR_ProfileEvent".Translate().ToString(),T("Circuits"),T("Laps"),T("Winner"),RaceUI.T("State")})Cell(label,RaceUI.Muted);return;}
            void Number(string value){RaceUI.FitLabel(new(x+3,top,parts[col]-8,34),value,RaceUI.Muted,GameFont.Small,false,TextAnchor.MiddleRight);x+=parts[col++];}
            RaceUI.RowBackground(new(0,top,tableW,33),i,false,selection==i);
            Cell("R"+(i+1),RaceUI.Muted);string qDate=VanillaDate(year,q.Day);var dayCell=new Rect(x+3,top,parts[col]-5,34);
            var dayText=HoverDate(dayCell,DayLabel(q.Day),qDate,null,GameFont.Small);
            Cell(dayText,i==next?RaceUI.Accent:RaceUI.Muted,i==next,DayLabel(q.Day)+"\n"+qDate);
            if(q.Home){
                float tagW;var tagFont=Text.Font;
                try{Text.Font=GameFont.Tiny;tagW=Mathf.Min(parts[col]*.45f,Text.CalcSize(T("HomeTag")).x+12);}finally{Text.Font=tagFont;}
                RaceUI.FitLabel(new(x+3,top,parts[col]-tagW-5,34),RoundName(q)+" GP",RaceUI.Ink,GameFont.Small,i==next);
                RaceUI.Tag(new(x+parts[col]-tagW,top+7,tagW,19),T("HomeTag"),RaceUI.Accent);x+=parts[col++];
            }else Cell(RoundName(q)+" GP",RaceUI.Ink,i==next);
            Cell(Track(q),RaceUI.Muted);Number(q.Laps.ToString());
            string state=State(q);var winner=state=="Complete"?history.FirstOrDefault(a=>a.EventId==q.Id && a.Rank==1):null;
            if(winner!=null)RaceUI.Fill(new(x,top+8,3,17),TeamRegistry.Tint(winner.TeamColor??0x687177));
            Cell(DriverText.Show(winner)??"—",RaceUI.Ink);Cell(T(state),StateColor(state));
            if(Widgets.ButtonInvisible(new Rect(0,top,tableW,34))){selection=i;detailScroll=default;}
        }
        RaceUI.Fill(new(0,r.y,w,26),RaceUI.Stripe);Line(r.y,-1);
        RaceUI.BeginScroll(view,ref scroll,rounds.Length*34);
        try{for(int i=0;i<rounds.Length;i++)Line(i*34,i);}finally{RaceUI.EndScroll(ref scroll);}
        RaceUI.FitLabel(new(6,r.yMax-28,w-12,27),T("InviteTiming")+" · "+T("SelectRound"),RaceUI.Muted,GameFont.Tiny);
        if(selection<0)return;
        var round=rounds[selection];var state=State(round);
        var sidebar=new Rect(w+1,r.y,side-1,r.height);
        var template=round.Home?null:CircuitTemplates.Find(round.Track);
        var silhouette=Silhouette(template);
        // V1.1: measured from the previous frame, so the details scroll only when they really overflow.
        float left=10,y=7;
        float dw=RaceUI.BeginScroll(sidebar,ref detailScroll,detailHeight)-left*2;
        try{
        Rect Row(float h){var box=new Rect(left,y,dw,h);y+=h+4;return box;}
        var dayRow=Row(20);string roundDate=VanillaDate(year,round.Day);
        RaceUI.Tiny(dayRow,HoverDate(dayRow,round.Id+" · "+DayLabel(round.Day)+" · "+When(round),round.Id+" · "+roundDate+" · "+When(round),roundDate,GameFont.Tiny),RaceUI.Muted);
        var art=Row(56);
        if(silhouette!=null)GUI.DrawTexture(new Rect(art.x,art.y,128,56),silhouette,ScaleMode.ScaleToFit);
        RaceUI.FitLabel(Row(34),RoundName(round)+" GP",RaceUI.Ink,GameFont.Medium,true);
        RaceUI.Tag(Row(20),T(state),StateColor(state));RaceUI.Tiny(Row(21),Track(round)+" · "+round.Laps+" "+T("Laps"),RaceUI.Muted);
        if(template!=null){
            RaceUI.Tiny(Row(21),("RR_Style_"+template.Id.Replace('-','_')).Translate()+" · "+template.PreviewMetres+" m",RaceUI.Muted);
            RaceUI.Tiny(Row(21),"RR_LibraryGrid".Translate(template.RatedGrid,template.Cars)+" · "+("RR_PitStyle"+template.PitStyle).Translate(),RaceUI.Muted);
        }
        var inv=office.Entries.Invitations.GetValueOrDefault(round.Id);
        if(!round.Home && inv?.Reply==RoundReply.Confirmed && year==FraOffice.Year){
            var venue=office.GetVenue(round,false);
            var flight=venue?.Event==round.Id?venue.Flight:FlightPhase.Idle;
            int tick=Find.TickManager.TicksGame;
            string Remaining(int until)=>Math.Max(0,until-tick).ToStringTicksToPeriod();
            if(flight==FlightPhase.Idle && venue?.Flew(round.Id)!=true && tick<FraTimetable.Cutoff(round))
                TextCell(Row(25),"RR_ShipETA".Translate(Remaining(FraTimetable.Arrival(round))),RaceUI.Accent);
            else if(flight==FlightPhase.Outbound)
                TextCell(Row(25),(venue.EarlyDeparture?"RR_EarlyFlight":"RR_FlightETA").Translate(Remaining(venue.Due)),RaceUI.Accent);
            else TextCell(Row(25),("RR_Flight"+flight).Translate(),RaceUI.Accent);
            if(flight is FlightPhase.HomeApproach or FlightPhase.Boarding || flight==FlightPhase.Idle && venue?.Flew(round.Id)!=true && tick<FraTimetable.Cutoff(round))
                TextCell(Row(25),"RR_BoardETA".Translate(Remaining(flight==FlightPhase.Idle?FraTimetable.Cutoff(round):venue.Cutoff)),RaceUI.Muted);
        }
        var classified=history.Where(a=>a.EventId==round.Id).OrderBy(a=>a.Rank??int.MaxValue).ToArray();
        if(state is "Complete" or "Aborted"){
            RaceUI.SectionBar(Row(25),T("Podium"));
            foreach(var a in classified.Where(a=>a.Rank is >=1 and <=3)){
                var line=Row(25);RaceUI.Fill(new(left+29,line.y+5,3,16),TeamRegistry.Tint(a.TeamColor??0x687177));
                RaceUI.Label(line,"P"+a.Rank,a.Rank==1?RaceUI.Yellow:RaceUI.Ink);TextCell(new(left+37,line.y,dw-37,25),DriverText.Show(a)+" · "+a.TeamCode,RaceUI.Ink);
            }
            var best=classified.Where(a=>a.Best.HasValue).OrderBy(a=>a.Best).FirstOrDefault();
            if(best!=null)TextCell(Row(25),RaceUI.T("Fastest")+" · "+DriverText.Show(best)+" "+best.Best.Value.ToString("F3"),RaceUI.Purple);
            RaceUI.SectionBar(Row(25),T("OurResult"));var results=classified.Where(a=>a.TeamId==ColonyTeam.Id).Select(a=>DriverText.Show(a)+" "+(a.Status is EntryStatus.Finished or EntryStatus.Lapped?"P"+a.Rank:a.Status==EntryStatus.DNS?"DNS":"R"));
            TextCell(Row(25),string.Join(" · ",results.DefaultIfEmpty("—")),RaceUI.Ink);
            if(classified.Length>0 && RaceUI.Button(Row(28),T("FullResults")))Find.WindowStack.Add(new HistoryWindow(eventId:round.Id));
        }else{
            RaceUI.SectionBar(Row(25),T("OurEntry"));
            if(inv!=null){
                RaceUI.Tag(Row(21),T(inv.Reply.ToString()),StateColor(inv.Reply.ToString()));
                foreach(var s in inv.Seats??Array.Empty<EntrySeat>()){
                    if(s==null){RaceUI.Tiny(Row(23),T("Vacant"),RaceUI.Disabled);continue;}
                    var p=FraOffice.Candidates().FirstOrDefault(a=>a.thingIDNumber==s.Pawn);var car=FraOffice.Assets().FirstOrDefault(a=>a.thingIDNumber==s.Car);
                    var row=Row(26);string ready=office.Readiness(p,car,s.Pawn);
                    TextCell(new(left,row.y,dw-80,26),s.Name+" · #"+s.Car,RaceUI.Ink);RaceUI.Tag(new(row.xMax-77,row.y+3,77,20),T(ready),StateColor(ready));
                }
            }
            if(round.Home && RaceUI.Button(Row(30),T("OpenHost"),RaceUI.Style.Primary))Find.WindowStack.Add(new HostDesk(year,round.Id));
            if(RacingCareer.Team && inv!=null && year==FraOffice.Year && Days(round)>0 && season?.Decisions.ContainsKey(round.Id)!=true && RaceUI.Button(Row(30),T("ChampionshipEntry"),RaceUI.Style.Primary))Find.WindowStack.Add(new ChampionshipDesk(round.Id));
            string timing=T("InviteTiming");RaceUI.Label(Row(RaceUI.WrappedHeight(timing,dw,GameFont.Small)),timing,RaceUI.Muted,TextAnchor.UpperLeft,GameFont.Small,true);
        }
        }finally{RaceUI.EndScroll(ref detailScroll);detailHeight=y+4;}
    }
}
