using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed partial class FraWindow {
    static void Columns(Rect row,string[] values,float[] fractions,Color ink,bool header=false){
        float x=row.x;
        for(int i=0;i<values.Length;i++){
            float w=row.width*fractions[i];RaceUI.FitLabel(new(x+7,row.y,w-10,row.height),values[i],ink,header?GameFont.Tiny:GameFont.Small);
            x+=w;
        }
    }
    void Registration(Rect body){
        var people=FraOffice.Candidates();var closed=office.Championships.Where(p=>p.Value.Final!=null).OrderByDescending(p=>p.Key).ToArray();
        var featured=season??office.Championships.LastOrDefault().Value;
        var field=featured?.Teams??rivals;
        float height=tab==0?52+44*people.Length:tab==1?222+30*(field.Length+1):
            208+30*(closed.Length+field.Length+office.Evolution.Drivers.Count);
        float w=RaceUI.ContentWidth(body,height),y=0;
        Rect Row(float h){var box=new Rect(0,y,w,h);y+=h;return box;}
        void Section(string text,string right=null)=>RaceUI.SectionBar(Row(28),text,right);
        void Header(string[] labels,float[] fractions){var r=Row(24);RaceUI.Fill(r,RaceUI.RowB);Columns(r,labels,fractions,RaceUI.Muted,true);}
        void Line(int n,string[] labels,float[] fractions,Action click=null,int? color=null,bool home=false,bool disabled=false){
            var r=Row(30);RaceUI.RowBackground(r,n,home,false);Columns(r,labels,fractions,disabled?RaceUI.Disabled:home?RaceUI.Accent:RaceUI.Ink);
            if(color.HasValue)RaceUI.Fill(new(1,r.y+5,4,20),TeamRegistry.Tint(color.Value));
            if(click!=null && Widgets.ButtonInvisible(r))click();
        }
        RaceUI.BeginScroll(body,ref scroll,height);
        try{
            if(tab==0){
                Section(RaceUI.T("Colonists"),RaceUI.T("NoLicenceHint"));
                float[] parts={.17f,.12f,.16f,.18f,.10f,.27f};
                Header(new[]{RaceUI.T("Driver"),RaceUI.T("Licence"),T("Finishes"),"RR_ProfileRaceKm".Translate().ToString(),T("DriverFitness"),""},parts);
                for(int i=0;i<people.Length;i++){
                    var p=people[i];var r=Row(44);RaceUI.RowBackground(r,i,false,false);var v=office.Check(p);string key=ColonyDrivers.Key(p);
                    bool issued=office.Book.Licences.TryGetValue(key,out var l);
                    int slot=Array.IndexOf(TeamRegistry.Current.Pilots,p.thingIDNumber);
                    float nameWidth=.17f*w-12;
                    if(RaceWindows.Link(new(7,r.y,nameWidth,slot<0?44:25),p.LabelShortCap))RaceWindows.OpenDriver(p);
                    if(slot>=0)RaceUI.Tiny(new(7,r.y+25,nameWidth,17),"RR_RosterSeat".Translate(slot+1),RaceUI.Accent);
                    TextCell(new(.17f*w+7,r.y,.12f*w-12,44),issued?l.Number:RaceUI.T("NoLicence"),issued?RaceUI.Accent:RaceUI.Warn,issued);
                    void Progress(float x,float width,string label,double value){
                        RaceUI.Tiny(new(x+7,r.y+4,width-14,22),label,RaceUI.Ink);RaceUI.Meter(new(x+7,r.y+30,width-18,3),value,value>=1?RaceUI.Good:RaceUI.Warn);
                    }
                    int needFinishes=RacePlaySettings.Finishes;long needMetres=RacePlaySettings.Metres;
                    Progress(w*.29f,w*.16f,v.classified+" / "+needFinishes,needFinishes>0?v.classified/(double)needFinishes:1);
                    Progress(w*.45f,w*.18f,$"{v.metres/1000d:F1} / {needMetres/1000d:0.#} km",needMetres>0?v.metres/(double)needMetres:1);
                    TextCell(new(w*.63f+6,r.y,w*.1f-8,44),RaceUI.T(v.fit?"Fit":"Unfit"),v.fit?RaceUI.Good:RaceUI.Bad);
                    bool open=RacingCareer.Professional,eligible=open && Authority.Eligible(v.classified,v.metres,v.fit,needFinishes,needMetres);
                    string missing=!open?RacingCareer.Locked(CareerStage.Professional):string.Join(" · ",new[]{v.classified<needFinishes?T("Finishes"):null,v.metres<needMetres?"RR_ProfileRaceKm".Translate().ToString():null}.Where(s=>s!=null));
                    float x=w*.73f,bw=w*.135f-4;
                    if(!issued && RaceUI.Button(new(x,r.y+7,bw,30),T("Apply"),eligible?RaceUI.Style.Primary:RaceUI.Style.Disabled,eligible?null:missing+(v.fit || !open?"":" "+RaceUI.T("Unfit"))))office.Book.Apply(key,v.classified,v.metres,v.fit,FraOffice.Year,FraOffice.Day,needFinishes,needMetres);
                    if(RaceUI.Button(new(x+bw+3,r.y+7,bw,30),RaceUI.T("DriverCard")))RaceWindows.OpenDriver(p);
                }
            }else if(tab==1){
                float half=w/2;
                RaceUI.Fill(new(10,11,6,53),ColonyTeam.Paint(0));RaceUI.Label(new(24,7,half-26,32),ColonyTeam.Name,RaceUI.Ink,TextAnchor.MiddleLeft,GameFont.Medium);
                RaceUI.Tiny(new(24,41,half-26,24),ColonyTeam.Code+" · "+T("HomeTeam"),RaceUI.Muted);
                if(office.Book.Teams.Contains(ColonyTeam.Id))RaceUI.Tag(new(24,73,half-36,22),T("Registered"),RaceUI.Good);
                else if(RaceUI.Button(new(24,67,half-42,30),T("Register"),RaceUI.Style.Primary))office.Book.Teams.Add(ColonyTeam.Id);
                var current=office.Championships.GetValueOrDefault(FraOffice.Year);var app=current?.Admission?.Application;
                TextCell(new(half+8,7,half-16,27),FraOffice.Year+" · "+T(app==null?"Unentered":"Registered"),RaceUI.Ink);
                TextCell(new(half+8,37,half-16,27),(FraOffice.Year+1)+" · "+T(office.Entries.Applications.ContainsKey(FraOffice.Year+1)?"FiledEntry":"Unentered"),RaceUI.Muted);
                // A1: the seat is bought before the annual entry; a held seat can be sold back.
                if(!office.Entries.Holds){
                    var target=office.SeatTeam(office.SeatTarget());string blocked=office.BuyBlocked();
                    if(RaceUI.Button(new(half+8,68,half-22,31),"RR_SeatBuy".Translate(target?.Code??"—",EntryOffice.SeatPrice),blocked==null?RaceUI.Style.Primary:RaceUI.Style.Disabled,blocked) && blocked==null)
                        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("RR_SeatBuyConfirm".Translate(target.Name,EntryOffice.SeatPrice,RacePlaySettings.Current?.ImmediateSeat==true?"RR_SeatFromNow".Translate():"RR_SeatFromNext".Translate()),()=>office.BuySeat()));
                }else{
                    float entryWidth=(half-22)*.62f;
                    if(RaceUI.Button(new(half+8,68,entryWidth,31),T("ChampionshipEntry"),RacingCareer.Team?RaceUI.Style.Primary:RaceUI.Style.Disabled,RacingCareer.Team?null:RacingCareer.Locked(CareerStage.Team)) && RacingCareer.Team)OpenEntry();
                    if(RaceUI.Button(new(half+12+entryWidth,68,half-26-entryWidth,31),"RR_SeatSell".Translate(EntryOffice.SeatRefund)))
                        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("RR_SeatSellConfirm".Translate(EntryOffice.SeatRefund),()=>office.SellSeat(),true));
                }
                var home=Find.CurrentMap?.IsPlayerHome==true?Find.CurrentMap:Find.AnyPlayerHomeMap;
                if(RaceUI.Button(new(24,103,half-42,28),RaceUI.T("TeamOffice"),home!=null && RacingCareer.Local?RaceUI.Style.Primary:RaceUI.Style.Disabled))
                    Find.WindowStack.Add(new TeamOffice(home.GetComponent<RaceManager>()));
                if(RaceUI.Button(new(half+8,103,half-22,28),"RR9_Operations".Translate(),RaceUI.Style.Primary))
                    Find.WindowStack.Add(new MotorsportWindow(1));
                y=139;Section(T("Teams"),T("Slots"));float[] parts={.12f,.31f,.34f,.23f};
                Header(new[]{RaceUI.T("TeamCode"),RaceUI.T("Team"),RaceUI.T("Driver"),RaceUI.T("State")},parts);
                int n=0;
                if(office.Book.Teams.Contains(ColonyTeam.Id))Line(n++,new[]{ColonyTeam.Code,ColonyTeam.Name,string.Join(" / ",TeamRegistry.Current.Pilots.Select(id=>people.FirstOrDefault(p=>p.thingIDNumber==id)?.LabelShort??FraOffice.DriverName(office.Contract(id,FraOffice.Year))??"—")),T("Registered")},parts,()=>Find.WindowStack.Add(new HistoryWindow(team:ColonyTeam.Id)),TeamRegistry.Current.Color,true);
                foreach(var t in (current?.Teams??rivals).OrderBy(t=>t.Id==current?.Admission?.Replaced)){
                    bool replaced=t.Id==current?.Admission?.Replaced;
                    Line(n++,new[]{t.Code,t.Name,string.Join(" / ",t.Drivers.Select(d=>DriverText.Show(d))),replaced?"RR_FraReplaced".Translate(app.Code).ToString():T("Registered")},parts,()=>Find.WindowStack.Add(new HistoryWindow(team:t.Id)),t.Color,false,replaced);
                }
            }else{
                Section(T("Champions"));float[] parts={.14f,.32f,.32f,.22f};
                Header(new[]{T("Season"),T("DriverChampion"),T("TeamChampion"),T("Note")},parts);
                int n=0;
                foreach(var pair in closed){
                    var f=pair.Value.Final;var row=Row(30);RaceUI.RowBackground(row,n++,false,false);
                    string Winners(ChampionshipSeason.Standing[] ranks)=>string.Join(" / ",AnnualResult.Champions(ranks).Select(s=>DriverText.Show(s.Id,s.Name)));
                    Columns(row,new[]{"",Winners(f.Drivers),Winners(f.Teams),""},parts,RaceUI.Ink);
                    TextCell(new(6,row.y,w*.14f-9,30),pair.Key.ToString(),RaceUI.Ink,true);
                    if(f.Partial)TextCell(new(w*.78f+6,row.y,w*.22f-9,30),T("Partial"),RaceUI.Warn);
                    var champion=AnnualResult.Champions(f.Teams).FirstOrDefault();var pilot=AnnualResult.Champions(f.Drivers).FirstOrDefault();
                    int teamColor=pair.Value.Teams.FirstOrDefault(t=>t.Id==champion?.Id)?.Color??TeamRegistry.Current.Color;
                    int driverColor=pair.Value.Teams.FirstOrDefault(t=>t.Drivers.Any(d=>"rr-driver-"+d.Talent.Id==pilot?.Id))?.Color??TeamRegistry.Current.Color;
                    RaceUI.Fill(new(w*.14f,row.y+6,3,17),TeamRegistry.Tint(driverColor));RaceUI.Fill(new(w*.46f,row.y+6,3,17),TeamRegistry.Tint(teamColor));
                    if(Widgets.ButtonInvisible(row)){year=pair.Key;Page(4);}
                }
                int Titles(string id,bool team)=>closed.Count(p=>AnnualResult.Champions(team?p.Value.Final.Teams:p.Value.Final.Drivers).Any(s=>s.Id==id));
                Section((featured==null?year:office.Championships.First(p=>p.Value==featured).Key)+" · "+T("Roster"));
                parts=new[]{.30f,.32f,.28f,.10f};Header(new[]{RaceUI.T("Team"),RaceUI.T("Driver"),T("Config"),"WCC"},parts);
                for(int i=0;i<field.Length;i++){
                    var t=field[i];var a=featured?.Admission;bool local=t.Id==a?.Replaced;
                    var k=featured?.Packages?.ElementAtOrDefault(i);
                    string spec=DefDatabase<RacingCarDef>.GetNamed(t.Specification.Id).LabelCap+(k?.Power==true?" +P":"")+(k?.Aero==true?" +A":"")+(k==null?"":" · "+RaceUI.T(((WingSetup)k.Wing).ToString()));
                    string id=local?a.Application.Team:t.Id;
                    Line(i,new[]{local?a.Application.Name+" / "+t.Code:t.Name,local?string.Join(" / ",a.Application.Regulars.Select(s=>DriverText.Show(s.Driver,s.Name))):string.Join(" / ",t.Drivers.Select(s=>DriverText.Show(s))),local?T("OwnCars"):spec,Titles(id,true).ToString()},parts,()=>Find.WindowStack.Add(new HistoryWindow(team:id)),local?TeamRegistry.Current.Color:t.Color,local);
                }
                RaceUI.Tiny(Row(25),T("Kits"),RaceUI.Muted);Section(T("Professionals"));
                parts=new[]{.31f,.10f,.23f,.14f,.14f,.08f};Header(new[]{RaceUI.T("Driver"),T("Age"),RaceUI.T("State"),T("QualifyingKm"),"RR_ProfileRaceKm".Translate().ToString(),T("TitleCount")},parts);
                var free=(office.CurrentSeason?.Applicants??[]).Select(a=>a.Pilot.Talent.Id).ToHashSet();
                foreach(var p in office.Evolution.Drivers.Values.OrderBy(d=>d.Retired.HasValue || d.Departed.HasValue || d.Inactive.HasValue).ThenBy(d=>d.Name)){
                    string id="rr-driver-"+p.Innate.Id;
                    bool legend=p.Innate.Id==DriverMarket.Legend;
                    string name=legend?"RR9_Legend".Translate().ToString():DriverText.Show(p);
                    int age=legend?DriverMarket.CalendarAge(FraOffice.Year,FraOffice.Day):(p.Died??FraOffice.Year)-p.Born;
                    Line(n++,new[]{name,age.ToString(),office.Market.Protected(p.Innate.Id,FraOffice.Year)?ColonyTeam.Name:p.Died.HasValue?"RR_FraDeceased".Translate(p.Died.Value).ToString():p.Departed.HasValue?"RR_FraJoinedColony".Translate(p.Departed.Value).ToString():p.Retired.HasValue?"RR_FraRetiredYear".Translate(p.Retired.Value).ToString():p.Inactive.HasValue?"RR9_Out".Translate(p.Inactive.Value).ToString():free.Contains(p.Innate.Id)?"RR9_OnMarket".Translate().ToString():T("Active"),(p.Experience.PracticeMetres/1000d).ToString("F1"),(p.Experience.RaceMetres/1000d).ToString("F1"),Titles(id,false).ToString()},parts,()=>RaceWindows.Career(id),disabled:p.Retired.HasValue || p.Departed.HasValue || p.Inactive.HasValue);
                }
            }
        }finally{RaceUI.EndScroll(ref scroll);}
    }
    void Circuits(Rect r){
        float right=Math.Min(320,r.width*.37f),left=r.width-right,x=12,w=left-24,y=r.y+36;
        RaceUI.SectionBar(new(0,r.y,left,27),T("Circuits"));RaceUI.SectionBar(new(left,r.y,right,27),T("Registered"));
        var map=gate?.Map??Find.CurrentMap;
        if(map!=null && map.IsPlayerHome && RaceUI.Button(new(x,y,w,27),gate?.CircuitName??T("Circuits"))){
            var options=map.listerBuildings.allBuildingsColonist.OfType<StartGate>()
                .Select(g=>new FloatMenuOption(g.CircuitName+" "+g.Position,()=>{
                    gate=g;name=g.Registration()?.Name??g.CircuitName;
                })).ToList();
            if(options.Count>0)Find.WindowStack.Add(new FloatMenu(options));
        }
        y+=31;
        if(gate?.Spawned==true){
            gate.Refresh();
            void Check(string label,string value,bool ok){
                RaceUI.Label(new(x,y,20,26),ok?"✓":"×",ok?RaceUI.Good:RaceUI.Bad);
                TextCell(new(x+23,y,w*.49f,26),label,RaceUI.Ink);RaceUI.FitLabel(new(x+w*.50f,y,w*.50f,26),value,RaceUI.Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);y+=28;
            }
            Check(T("Grid"),(gate.Traffic?.Slots.Count??0)+" / 20",gate.Traffic?.Slots.Count>=20);
            Check(T("Timing"),gate.FraTimingReady?"✓":"—",gate.FraTimingReady);
            Check(T("PitLane"),gate.PitStatus,gate.Traffic?.Pit!=null);
            var local=gate.Registration();bool certified=gate.CurrentRegistration;
            Check("FRA Grade 1",gate.Track==null?"—":gate.Track.Length.ToString("F1")+" m",gate.GradeOne);
            Check(T("Version"),T(certified?"Registered":"Review"),certified);
            name=Widgets.TextField(new Rect(x,y,w,30),name,48);y+=36;
            bool valid=gate.Map.IsPlayerHome && !gate.Dirty && office.Book.SlotAvailable(gate.Map.uniqueID,gate.FraId) && gate.GradeOne && gate.FraVersion!=null && !string.IsNullOrWhiteSpace(name);
            if(RaceUI.Button(new(x,y,w/2-3,30),T("Register"),valid?RaceUI.Style.Primary:RaceUI.Style.Disabled,"RR_GradeRequirements".Translate()))Register();
            if(RaceUI.Button(new(x+w/2+3,y,w/2-3,30),T("Analysis"),gate.Track!=null?RaceUI.Style.Default:RaceUI.Style.Disabled)){Close();gate.AnalyseFra();}
            y+=35;
            if(!office.Book.SlotAvailable(gate.Map.uniqueID,gate.FraId)){
                RaceUI.FitLabel(new(x,y,w,24),"RR_MapRegistered".Translate(),RaceUI.Warn);
                y+=28;
            }
            y+=6;RaceUI.SectionBar(new(0,y,left,26),T("HostingFinale"));y+=32;
            var finale=office.Calendar(FraOffice.Year+1).LastOrDefault();
            RaceUI.FitLabel(new(x,y,w,24),T("Requires"),RaceUI.Muted,GameFont.Tiny);y+=27;
            if(RaceUI.Button(new(x,y,w,30),finale?.Home==true?"RR_FraHosting".Translate(FraOffice.Year+1).ToString():T("Host"),certified && finale?.Home==false?RaceUI.Style.Primary:RaceUI.Style.Disabled))office.AwardFinale(FraOffice.Year,local);
        }else Widgets.Label(new Rect(x,y,w,80),T("GateHint"));
        var all=office.Book.Circuits.Values.ToArray();var box=new Rect(left,r.y+30,right,r.height-30);
        RaceUI.BeginScroll(box,ref scroll,all.Length*84);
        try{for(int i=0;i<all.Length;i++){
            var c=all[i];var g=Find.Maps.FirstOrDefault(m=>m.uniqueID==c.Map)?.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault(a=>a.FraId==c.Id);
            g?.Refresh();bool valid=g?.CurrentRegistration==true;
            TextCell(new(7,i*84,right-124,27),c.Name,RaceUI.Ink,true);RaceUI.Tag(new(right-117,i*84+4,96,20),T(valid?"Registered":"Review"),valid?RaceUI.Good:RaceUI.Warn);
            RaceUI.Tiny(new(8,i*84+28,right-28,23),c.Laps+" "+T("Laps")+" · "+"RR9_Renown".Translate(g==null?Math.Min(100,office.Sport.Track(c.Id).GrandsPrix.Count*20):office.Reputation(g)),RaceUI.Muted);
            bool release=office.CanRelease(c.Id);
            if(RaceUI.Button(new(7,i*84+51,right-30,26),"RR_Unregister".Translate(),release?RaceUI.Style.Default:RaceUI.Style.Disabled,"RR_HostLocked".Translate()))
                office.Release(c.Id);
        }}finally{RaceUI.EndScroll(ref scroll);}
    }
}
