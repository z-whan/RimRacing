using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class TeamOffice : PitWallWindow
{
    private readonly RaceManager manager;
    private readonly TeamRegistry team;
    private string name,code;
    private int color;
    private readonly int[] pilots,cars;
    private Vector2 scroll,identityScroll;
    private static readonly int[] palette={0x19c2ba,0xc6484e,0xec943c,0xe1bf37,0x60a84b,0x327ac3,0xa780d6,0xb7bcc2};
    internal TeamOffice(RaceManager manager){
        this.manager=manager;team=TeamRegistry.Current;
        name=team.Name;code=team.Code;color=team.Color;
        pilots=(int[])team.Pilots.Clone();cars=(int[])team.Vehicles.Clone();
        if(!team.DefaultsSet){
            var local=manager.Entries();
            for(int i=0;i<2;i++)cars[i]=local.ElementAtOrDefault(i)?.thingIDNumber??-1;
        }
        doCloseX=false;draggable=true;forcePause=true;
    }
    bool showCars;
    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-16,820),Math.Min(UI.screenHeight-20,600));
    bool Changed=>name!=team.Name || code!=team.Code || color!=team.Color || !pilots.SequenceEqual(team.Pilots) || !cars.SequenceEqual(team.Vehicles);
    void Revert(){
        name=team.Name;code=team.Code;color=team.Color;team.Pilots.CopyTo(pilots,0);team.Vehicles.CopyTo(cars,0);
    }
    static string T(string key)=>RaceUI.T(key);
    static string Licence(Pawn p)=>FraOffice.Current.Book.Licences.TryGetValue(ColonyDrivers.Key(p),out var l)?l.Number:null;
    // R2 (C3 follow-up): progress against this save's licence thresholds.
    static string Progress(Pawn p){var v=FraOffice.Current.Check(p);return $"{v.classified}/{RacePlaySettings.Finishes} · {v.metres/1000d:F1}/{RacePlaySettings.Metres/1000d:0.###} km";}
    static string CarState(GarageCar c)=>!c.Locked?"Available":AwayVenue.Claim(c)!=null?"AwayRace":"InService";
    string Option(Thing t){
        if(t is Pawn p)return $"{p.LabelShortCap} — {Licence(p)??T("NoLicence")} · {T("Pace")} {ColonyDrivers.Current(p,out _).Pace*100:F0}"+(manager.Eligible(p)?"":" · "+T("Unfit"));
        var c=(GarageCar)t;return $"{c.VehicleName} — {c.Condition:P0}"+(c.Locked?" · "+T(CarState(c)):"");
    }
    void Picker(Rect r,int[] ids,int slot,IEnumerable<Thing> items){
        if(Mouse.IsOver(r))RaceUI.Border(r,RaceUI.Disabled);
        if(!Widgets.ButtonInvisible(r))return;
        var menu=items.Where(t=>t.thingIDNumber!=ids[1-slot] && (t is not Pawn p || ColonyDrivers.OfAge(p)))
            .Select(t=>new FloatMenuOption(Option(t),()=>{
                if(t is not Pawn p || ColonyDrivers.OfAge(p))ids[slot]=t.thingIDNumber;
            })).ToList();
        if(ids==pilots)foreach(var d in FraOffice.Current.Market.Contracts.Where(c=>!c.Released && c.Year>=FraOffice.Year &&
            c.Driver.Token!=ids[1-slot]).OrderBy(c=>c.Year).DistinctBy(c=>c.Driver.Token)){
            menu.Add(new FloatMenuOption(FraOffice.DriverName(d.Driver)+" · FR "+d.Year,()=>ids[slot]=d.Driver.Token));
        }
        menu.Add(new FloatMenuOption(T("Unassigned"),()=>ids[slot]=-1));Find.WindowStack.Add(new FloatMenu(menu));
    }
    string Missing(int id)=>id<0?T("Unassigned"):T("Away");

    internal void Save(){
        if(string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(code))return;
        _=team.DefaultPaint;team.Name=name.Trim();team.Code=code.Trim();team.Color=color;
        Array.Copy(pilots,team.Pilots,2);Array.Copy(cars,team.Vehicles,2);team.DefaultsSet=true;
        foreach(var map in Find.Maps)foreach(var car in map.GetComponent<RaceManager>().Entries())car.Notify_ColorChanged();
        Close(false);
    }
    public override void DoWindowContents(Rect r){
        var people=manager.map.mapPawns.FreeColonistsSpawned.OrderBy(p=>p.LabelShort).ToArray();
        var assets=manager.Entries();
        var seats=pilots.Select(id=>people.FirstOrDefault(p=>p.thingIDNumber==id)).ToArray();
        var vehicles=cars.Select(id=>assets.FirstOrDefault(c=>c.thingIDNumber==id)).ToArray();
        var readiness=seats.Select((p,i)=>FraOffice.Current.Readiness(p,vehicles[i],pilots[i])).ToArray();
        RaceUI.Fill(r,RaceUI.Panel);
        float side=Math.Min(236,r.width*.29f);float main=r.width-side;
        float titleX=RaceUI.WindowHeader(new(0,0,r.width,40),null);
        string title=T("TeamOffice");
        var headerFont=Text.Font;
        Text.Font=GameFont.Medium;
        float titleWidth=Math.Min(Text.CalcSize(title).x+4,r.width*.36f);
        Text.Font=headerFont;
        RaceUI.FitLabel(new(titleX,0,titleWidth,40),title,RaceUI.Ink,GameFont.Medium);
        float swatchX=Math.Max(side,titleX+titleWidth+12);
        RaceUI.Fill(new(swatchX,15,10,10),TeamRegistry.Tint(color));
        RaceUI.FitLabel(new(swatchX+18,0,r.width-swatchX-198,40),name+" · "+code,RaceUI.Ink);
        if(Changed)RaceUI.Tiny(new(r.width-175,0,141,40),"● "+T("Unsaved"),RaceUI.Warn,TextAnchor.MiddleRight);
        DrawIdentity(new(0,40,side,r.height-88),vehicles[0]);
        RaceUI.SectionBar(new(side,40,main,28),T("Regulars"),"RR_UIReadyCount".Translate(readiness.Count(v=>v=="Ready")));
        for(int i=0;i<2;i++){
            float y=68+i*119;float col=(main-144)/2;
            RaceUI.Fill(new(side,y,40,118),RaceUI.Sidebar);RaceUI.Tiny(new(side+3,y+4,37,21),T("Seat"),RaceUI.Muted);
            RaceUI.Label(new(side,y+26,40,45),(i+1).ToString(),RaceUI.Ink,TextAnchor.MiddleCenter,GameFont.Medium);
            var driver=new Rect(side+40,y,col,118);var car=new Rect(driver.xMax,y,col,118);
            DrawDriver(driver,seats[i],pilots[i]);DrawCar(car,vehicles[i],cars[i]);
            void SeatAction(Rect area,Thing subject,int[] ids,IEnumerable<Thing> items){
                if(subject==null){Picker(area,ids,i,items);return;}
                Picker(new(area.xMax-82,y,82,23),ids,i,items);
                if(Widgets.ButtonInvisible(new Rect(area.x,y+23,area.width,area.height-23))){
                    if(subject is Pawn pawn)RaceWindows.OpenDriver(pawn);else RaceWindows.OpenCar((GarageCar)subject);
                }
            }
            SeatAction(driver,seats[i],pilots,people);SeatAction(car,vehicles[i],cars,assets);
            RaceUI.Fill(new(car.x,y,1,118),RaceUI.Rule);RaceUI.Fill(new(car.xMax,y,1,118),RaceUI.Rule);
            var state=readiness[i];var ink=state=="Ready"?RaceUI.Good:state=="Unfit"?RaceUI.Bad:state=="NoDriver"?RaceUI.Muted:RaceUI.Warn;
            RaceUI.Tag(new(car.xMax+6,y+24,93,21),T(state+"Tag"),ink);
            var hint=new Rect(car.xMax+6,y+50,92,56);
            var font=Text.Font;var clr=GUI.color;
            try{Text.Font=GameFont.Tiny;GUI.color=RaceUI.Muted;Widgets.Label(hint,T(state+"Hint"));}finally{Text.Font=font;GUI.color=clr;}
            RaceUI.Fill(new(side,y+118,main,1),RaceUI.Rule);
        }
        RaceUI.SectionBar(new(side,306,main,30),T("OnSite"));
        if(RaceUI.Tab(new(side+100,306,118,30),T("Colonists")+" "+people.Length,!showCars) && showCars){showCars=false;scroll=default;}
        if(RaceUI.Tab(new(side+222,306,100,30),T("RaceCars")+" "+assets.Length,showCars) && !showCars){showCars=true;scroll=default;}
        DrawInventory(new(side,336,main,r.height-384),people,assets);
        RaceUI.Fill(new(0,r.height-48,r.width,48),RaceUI.TitleBar);RaceUI.Fill(new(0,r.height-48,r.width,1),RaceUI.Rule);
        var hintBox=new Rect(173,r.height-46,r.width-427,44);
        var repaintHint=T("RepaintHint");
        if(RaceUI.Button(new(hintBox.x,r.height-39,Math.Min(190,hintBox.width),30),"RR9_Operations".Translate(),RaceUI.Style.Primary))
            Find.WindowStack.Add(new MotorsportWindow());
        TooltipHandler.TipRegion(new(8,r.height-39,155,30),repaintHint);
        if(RaceUI.Button(new(r.width-244,r.height-39,80,30),T("Revert")))Revert();
        bool valid=!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(code);
        if(RaceUI.Button(new(r.width-158,r.height-39,146,30),T("SaveTeam"),Changed && valid?RaceUI.Style.Primary:RaceUI.Style.Disabled,Changed && valid?null:T(valid?"NoChanges":"RequiredName")))Save();
        if(CarStudio.Button(new(8,r.height-39,155,30),CarStudio.T("TeamTitle")))Find.WindowStack.Add(new CarStudio());
        if(Widgets.CloseButtonFor(r))Close();
    }
    void DrawIdentity(Rect r,GarageCar primary){
        const float height=422;
        RaceUI.Fill(r,RaceUI.Sidebar);RaceUI.Fill(new(r.xMax-1,r.y,1,r.height),RaceUI.Rule);
        float width=RaceUI.BeginScroll(r,ref identityScroll,height),sw=width-24;
        try{
            RaceUI.Tiny(new(12,5,sw,23),T("Identity"),RaceUI.Accent);
            var preview=new Rect(12,32,sw,118);RaceUI.Fill(preview,RaceUI.Field);RaceUI.Border(preview,RaceUI.Rule);
            var old=GUI.color;
            try{GUI.color=TeamRegistry.Tint(color);GUI.DrawTexture(preview.ContractedBy(7),primary?.def.uiIcon??ContentFinder<Texture2D>.Get("RimRacing/Sprint"),ScaleMode.ScaleToFit);}finally{GUI.color=old;}
            RaceUI.Tiny(new(12,157,sw,20),T("TeamName"),RaceUI.Muted);name=Widgets.TextField(new Rect(12,179,sw,28),name,32);
            RaceUI.Tiny(new(12,214,sw,20),T("TeamCode"),RaceUI.Muted);code=Widgets.TextField(new Rect(12,236,96,28),code,5).ToUpperInvariant();
            RaceUI.Tiny(new(12,273,sw,20),T("TeamColour"),RaceUI.Muted);
            for(int i=0;i<palette.Length;i++){
                var cell=new Rect(12+i*(sw+3)/8,296,(sw+3)/8-3,22);RaceUI.Fill(cell,TeamRegistry.Tint(palette[i]));
                if(color==palette[i])RaceUI.Border(cell,RaceUI.Ink,2);if(Widgets.ButtonInvisible(cell))color=palette[i];
            }
            RaceUI.Tiny(new(12,327,sw,22),T("Records"),RaceUI.Accent);
            if(RaceUI.Button(new(12,354,sw,28),"RR_History".Translate()))Find.WindowStack.Add(new HistoryWindow(team:ColonyTeam.Id));
            if(RaceUI.Button(new(12,388,sw,28),T("FraEntry")))Find.WindowStack.Add(new FraWindow(teamPage:true));
        }finally{RaceUI.EndScroll(ref identityScroll);}
    }
    static void PickHeading(Rect r,string key){
        RaceUI.Tiny(new(r.x+6,r.y+3,r.width-12,19),T(key),RaceUI.Muted);
        RaceUI.Tiny(new(r.x+6,r.y+3,r.width-12,19),T("Replace")+" ▾",RaceUI.Muted,TextAnchor.MiddleRight);
    }
    void DrawDriver(Rect r,Pawn p,int id){
        PickHeading(r,"Driver");r.xMin+=6;r.xMax-=6;
        RaceUI.Label(new(r.x,r.y+21,r.width,26),p==null?(FraOffice.DriverName(FraOffice.Current.Contract(id,FraOffice.Year)??FraOffice.Current.Contract(id,FraOffice.Year+1))??Missing(id)).Truncate(r.width):p.LabelShortCap.ToString().Truncate(r.width),RaceUI.Ink);
        var pro=FraOffice.Current.Contract(id,FraOffice.Year)??FraOffice.Current.Contract(id,FraOffice.Year+1);
        if(p==null && pro==null)return;
        if(p!=null && !ColonyDrivers.OfAge(p)){
            RaceUI.Label(new(r.x,r.y+49,r.width,61),ColonyDrivers.AgeNotice,RaceUI.Muted,TextAnchor.UpperLeft,GameFont.Tiny,true);
            return;
        }
        var licence=pro!=null?"FR · "+(FraOffice.Current.Contract(id,FraOffice.Year)!=null?FraOffice.Year:FraOffice.Year+1):Licence(p);RaceUI.Tag(new(r.x,r.y+48,r.width,18),licence??T("NoLicence")+" · "+Progress(p),licence==null?RaceUI.Warn:RaceUI.Accent);
        var trained=pro?.Pilot.Talent??ColonyDrivers.Permanent(p,null);var current=pro?.Pilot.Talent??ColonyDrivers.Current(p,out _);
        void Skill(int i,string key,double value,double limit){
            float x=r.x+(i%3)*r.width/3,y=r.y+67+(i/3)*24,w=r.width/3-6;
            string number=$"{value*100:F0}";float nw;
            var font=Text.Font;try{Text.Font=GameFont.Tiny;nw=Text.CalcSize(number).x;}finally{Text.Font=font;}
            RaceUI.SkillLabel(new(x,y,w-nw-4,18),key);
            RaceUI.Tiny(new(x,y,w,18),number,RaceUI.Ink,TextAnchor.MiddleRight);
            RaceUI.Meter(new(x,y+18,w,4),value,value+1e-6<limit?RaceUI.Warn:RaceUI.TeamInk,limit);
        }
        Skill(0,"Pace",current.Pace,trained.Pace);Skill(1,"Consistency",current.Consistency,trained.Consistency);
        Skill(2,"Racecraft",current.Racecraft,trained.Racecraft);Skill(3,"Aggression",current.Aggression,trained.Aggression);
        Skill(4,"TyreManagement",current.TyreManagement,trained.TyreManagement);
    }
    void DrawCar(Rect r,GarageCar c,int id){
        PickHeading(r,"Car");r.xMin+=6;r.xMax-=6;
        RaceUI.FitLabel(new(r.x,r.y+21,r.width,25),c?.VehicleName??Missing(id),RaceUI.Ink);
        if(c==null)return;
        var ink=c.Condition<.8?RaceUI.Warn:RaceUI.Accent;
        RaceUI.Tiny(new(r.x,r.y+46,r.width,18),T("Condition"),RaceUI.Muted);
        RaceUI.Tiny(new(r.x,r.y+46,r.width,18),c.Condition.ToString("P1"),ink,TextAnchor.MiddleRight);
        RaceUI.Meter(new(r.x,r.y+66,r.width,4),c.Condition,ink);
        RaceUI.FitLabel(new(r.x,r.y+76,r.width,18),"RR_UnitLevel".Translate(c.PowerLevel),RaceUI.Accent,GameFont.Tiny);
        RaceUI.Tiny(new(r.x,r.y+95,r.width,20),c.SetupLabel+$" · {c.Metres/1000:F1} km",RaceUI.Muted);
    }
    void DrawInventory(Rect r,Pawn[] people,GarageCar[] assets){
        int count=showCars?assets.Length:people.Length;
        var view=new Rect(r.x,r.y+22,r.width,r.height-22);float w=RaceUI.ContentWidth(view,count*26);
        float[] parts=showCars?new[]{.29f,.15f,.22f,.17f,.17f}:new[]{.34f,.20f,.28f,.18f};
        void Cells(float x,float y,string[] values,Color[] colors){
            for(int i=0;i<parts.Length;i++){
                float span=w*parts[i];var cell=new Rect(x+4,y,span-6,22);
                // Header stays Tiny; data rows use Small so names and states stay readable.
                RaceUI.FitLabel(cell,values[i],colors?[i]??RaceUI.Muted,colors==null?GameFont.Tiny:GameFont.Small);x+=span;
            }
        }
        RaceUI.Fill(new(r.x,r.y,r.width,22),RaceUI.Stripe);
        Cells(r.x,r.y,(showCars?new[]{"Car","Condition","Upgrades","Distance","State"}:new[]{"Driver","Licence","LicenceProgress","State"}).Select(T).ToArray(),null);
        RaceUI.BeginScroll(view,ref scroll,count*26);
        try{for(int i=0;i<count;i++){
            int slot=Array.IndexOf(showCars?cars:pilots,showCars?assets[i].thingIDNumber:people[i].thingIDNumber);
            var colors=new[]{slot>=0?RaceUI.Accent:RaceUI.Ink,RaceUI.Muted,RaceUI.Muted,RaceUI.Muted,RaceUI.Muted};
            string[] values;
            if(showCars){
                var c=assets[i];values=new[]{c.VehicleName,c.Condition.ToString("P1"),"Lv."+c.PowerLevel+" · "+c.SetupLabel,$"{c.Metres/1000:F1} km",T(CarState(c))};
                if(c.Condition<.8)colors[1]=RaceUI.Warn;if(c.Locked)colors[4]=RaceUI.Warn;
            }else{
                var p=people[i];
                if(!ColonyDrivers.OfAge(p)){
                    RaceUI.RowBackground(new(0,i*26,w,25),i,slot>=0,false);
                    RaceUI.TinyFit(new(6,i*26,w-12,25),p.LabelShortCap+" · "+ColonyDrivers.MinimumAge,RaceUI.Muted);
                    continue;
                }
                var lic=Licence(p);var v=FraOffice.Current.Check(p);
                values=new[]{p.LabelShortCap.ToString(),lic??"—",lic==null?Progress(p):T("Licensed"),T(v.fit?"Fit":"Unfit")};
                if(lic==null)colors[2]=RaceUI.Warn;if(!v.fit)colors[3]=RaceUI.Bad;
            }
            if(slot>=0)values[0]+=" · "+T("Seat")+" "+(slot+1);
            RaceUI.RowBackground(new(0,i*26,w,25),i,slot>=0,false);Cells(0,i*26,values,colors);
        }}finally{RaceUI.EndScroll(ref scroll);}
    }
}
