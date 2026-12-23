using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class DriverCardProperties:CompProperties {
    public DriverCardProperties(){compClass=typeof(DriverCardCommand);}
}
public sealed class DriverCardCommand:ThingComp {
    public int Helmet=0xedf1f5;
    public override void PostExposeData(){base.PostExposeData();Scribe_Values.Look(ref Helmet,"rrHelmet",0xedf1f5);}
    public override IEnumerable<Gizmo> CompGetGizmosExtra(){
        if(parent is Pawn p && p.RaceProps.Humanlike && RacingCareer.Local)
            yield return RaceUI.Command(RaceUI.T("DriverCard"),RaceUI.FR,()=>RaceWindows.OpenDriver(p));
    }
}
internal sealed class DriverCard:ProfileWindow<Pawn> {
    internal enum Page {Overview,Career}
    internal Page Selected;
    readonly DriverRecord record=new();
    CircuitLabels circuitLabels;
    CircuitLabels Circuits=>circuitLabels??=new();
    Vector2 scroll,overviewScroll;
    Dictionary<string,GarageCar> vehicles;
    int vehiclesTick;
    object lastSelection;
    internal DriverCard(Pawn pawn):base(pawn){lastSelection=Find.Selector.SingleSelectedThing;}
    internal void SelectDriver(Pawn pawn){
        Subject=pawn;lastSelection=Find.Selector.SingleSelectedThing;vehicles=null;scroll=overviewScroll=default;
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        var selection=Find.Selector.SingleSelectedThing;
        if(selection!=lastSelection && selection is Pawn {IsFreeColonist:true} pawn && pawn!=Subject)SelectDriver(pawn);
        lastSelection=selection;
    }
    public override Vector2 InitialSize=>new(Math.Min(780,UI.screenWidth-12),Math.Min(600,UI.screenHeight-16));
    internal static void Badges(Pawn p,Rect r,bool withSeat){
        if(!ColonyDrivers.OfAge(p)){RaceUI.TinyFit(r,ColonyDrivers.AgeNotice,RaceUI.Muted);return;}
        float x=r.x;
        void Badge(string label,Color ink){
            var old=Text.Font;float w;
            try{Text.Font=GameFont.Tiny;w=Text.CalcSize(label).x+12;}finally{Text.Font=old;}
            RaceUI.Tag(new(x,r.y,Mathf.Min(w,r.xMax-x),r.height),label,ink);x+=w+4;
        }
        bool licensed=FraOffice.Current.Book.Licences.TryGetValue(ColonyDrivers.Key(p),out var licence);
        if(licensed)Badge(RaceUI.T("Licence"),RaceUI.Accent);
        bool fit=FraOffice.Current.Check(p).fit;
        Badge(RaceUI.T(fit?"Fit":"Unfit"),fit?RaceUI.Good:RaceUI.Bad);
        if(withSeat){
            int slot=Array.IndexOf(TeamRegistry.Current.Pilots,p.thingIDNumber);
            Badge(slot<0?"RR_NotRegular".Translate():"RR_RegularSeat".Translate(slot+1),slot<0?RaceUI.Muted:RaceUI.Accent);
        }
    }
    internal static void Skills(Pawn p,Rect r,bool compact,out string body){
        if(!ColonyDrivers.OfAge(p)){body=null;RaceUI.FitLabel(r,ColonyDrivers.AgeNotice,RaceUI.Muted);return;}
        var data=Current.Game.GetComponent<ColonyDrivers>();
        var innate=data.Talent(p);var trained=ColonyDrivers.Permanent(p,null);var effective=ColonyDrivers.Current(p,out body);
        void Row(int i,string key,double a,double b,double c){
            float h=r.height/5,y=r.y+i*h,w=r.width-(compact?130:217);
            var bar=new Rect(r.x+88,y+(h-(compact?8:14))/2,w,compact?8:14);
            RaceUI.Label(new(r.x,y,85,h),RaceUI.T(key),RaceUI.Muted,TextAnchor.MiddleLeft,compact?GameFont.Tiny:GameFont.Small);
            TooltipHandler.TipRegion(new Rect(r.x,y,85,h),DriverAbilityGuide.Tip(key));
            RaceUI.Fill(bar,RaceUI.Track);
            Rect Part(double v){var q=bar;q.width*=Mathf.Clamp01((float)v);return q;}
            RaceUI.Fill(Part(a),TeamRegistry.Tint(0x3A4148));RaceUI.Border(Part(b),TeamRegistry.Tint(0x6B747C));
            var front=Part(c);front.yMin+=compact?2:3;front.yMax-=compact?2:3;
            double delta=(c-b)*100;var ink=delta<-.0001?RaceUI.Warn:RaceUI.Accent;
            RaceUI.Fill(front,ink);
            float x=bar.xMax+4;
            if(!compact){RaceUI.Tiny(new(x,y,67,h),$"{a*100:F0} / {b*100:F0} →",RaceUI.Muted,TextAnchor.MiddleRight);x+=69;}
            RaceUI.Label(new(x,y,29,h),$"<b>{c*100:F0}</b>",ink,TextAnchor.MiddleCenter);
            if(!compact && Math.Abs(delta)>=.5)RaceUI.Tiny(new(x+30,y,29,h),delta.ToString("+0;-0"),delta<0?RaceUI.Warn:RaceUI.Good);
        }
        Row(0,"Pace",innate.Pace,trained.Pace,effective.Pace);Row(1,"Consistency",innate.Consistency,trained.Consistency,effective.Consistency);
        Row(2,"Racecraft",innate.Racecraft,trained.Racecraft,effective.Racecraft);Row(3,"Aggression",innate.Aggression,trained.Aggression,effective.Aggression);
        Row(4,"TyreManagement",innate.TyreManagement,trained.TyreManagement,effective.TyreManagement);
    }
    public override void DoWindowContents(Rect r){
        if(Subject.Destroyed || Subject.Dead){Close(false);return;}
        RaceUI.Fill(r,RaceUI.Panel);RaceUI.WindowHeader(new(0,0,r.width,40),RaceUI.T("DriverCard"));
        if(!ColonyDrivers.OfAge(Subject)){
            RaceUI.FitWindowHeight(this,172+Margin*2);
            var portrait=new Rect(12,61,82,82);
            GUI.DrawTexture(portrait,PortraitsCache.Get(Subject,portrait.size,Rot4.South));
            RaceUI.FitLabel(new(112,55,r.width-142,35),Subject.LabelShortCap,RaceUI.Ink,GameFont.Medium);
            RaceUI.Label(new(112,93,r.width-142,68),ColonyDrivers.AgeNotice,RaceUI.Muted,TextAnchor.UpperLeft,GameFont.Small,true);
            if(Widgets.CloseButtonFor(r))Close();
            return;
        }
        record.Refresh(Subject);
        float tabX=Mathf.Max(260,r.width/2-70);
        if(RaceUI.Tab(new(tabX,0,90,40),"RR_PageOverview".Translate(),Selected==Page.Overview))Selected=Page.Overview;
        if(RaceUI.Tab(new(tabX+90,0,95,40),"RR_PageCareer".Translate(),Selected==Page.Career))Selected=Page.Career;
        var pic=new Rect(12,52,72,72);GUI.DrawTexture(pic,PortraitsCache.Get(Subject,pic.size,Rot4.South));
        RaceUI.Border(pic,Mouse.IsOver(pic)?RaceUI.Ink:RaceUI.Accent);RaceUI.Fill(new(pic.x,pic.yMax-3,72,3),ColonyTeam.Paint(0));
        if(Subject.IsColonist){
            TooltipHandler.TipRegion(pic,Subject.Spawned?"RR_DriverLocate".Translate():RaceWindows.DriverAway(Subject));
            if(Widgets.ButtonInvisible(pic))RaceWindows.LocateDriver(Subject);
        }
        float right=r.width-208;
        RaceUI.Label(new(98,50,right-103,38),Subject.LabelShortCap,RaceUI.Ink,TextAnchor.MiddleLeft,GameFont.Medium);
        Badges(Subject,new(98,94,right-103,23),true);
        if(Selected==Page.Overview){
            Stat(new(right,53,68,68),"Starts",record.Totals.Starts);Stat(new(right+68,53,68,68),"Wins",record.Totals.Wins);Stat(new(right+136,53,68,68),"Podiums",record.Totals.Podiums);
        }
        // V1.1: a footer bar owns the window actions, so no button sits on top of page content.
        bool footer=Subject.IsColonistPlayerControlled || Prefs.DevMode && DebugSettings.godMode;
        float footerH=footer?44:0;
        RaceUI.FitWindowHeight(this,136+OverviewHeight+footerH+Margin*2);
        var content=new Rect(0,136,r.width,r.height-136-footerH);
        if(Selected==Page.Career)Career(content);else Overview(content);
        if(footer){RaceUI.Fill(new(0,r.height-footerH,r.width,footerH),RaceUI.TitleBar);RaceUI.Fill(new(0,r.height-footerH,r.width,1),RaceUI.Rule);}
        if(Subject.IsColonistPlayerControlled && Subject.TryGetComp<DriverCardCommand>() is {} helmet && HelmetButton(new(10,r.height-36,136,28),helmet.Helmet))
            Find.WindowStack.Add(new HelmetPalette(helmet,new Vector2(windowRect.x+10,windowRect.y+r.height-36)));
        if(Prefs.DevMode && DebugSettings.godMode && Widgets.ButtonText(new(156,r.height-36,160,28),"RR_DebugEditTalent".Translate()))
            Find.WindowStack.Add(new TestTalentWindow(Subject));
        if(Widgets.CloseButtonFor(r))Close();
    }
    // V1.1: the helmet entry shows the colour itself; the palette opens above it.
    static bool HelmetButton(Rect r,int color){
        bool open=Find.WindowStack.IsOpen<HelmetPalette>();
        RaceUI.Fill(r,open?RaceUI.Selected:Mouse.IsOver(r)?RaceUI.Hover:RaceUI.Control);
        if(open)RaceUI.Fill(new(r.x,r.yMax-2,r.width,2),RaceUI.Accent);
        var chip=new Rect(r.x+6,r.y+6,r.height-12,r.height-12);
        RaceUI.ColorSwatch(chip,TeamRegistry.Tint(color),false,false);
        RaceUI.FitLabel(new(chip.xMax+6,r.y,r.xMax-chip.xMax-10,r.height),"RR_StudioDriverColor".Translate(),open?RaceUI.Accent:RaceUI.Ink);
        return Widgets.ButtonInvisible(r);
    }
    static void Stat(Rect r,string key,int value,bool medium=false){
        var number=new Rect(r.x,r.y,r.width,r.height-20);
        var ink=key=="Fastest" && value>0?RaceUI.Purple:RaceUI.Ink;
        if(medium)RaceUI.Label(number,value.ToString(),ink,TextAnchor.MiddleCenter,GameFont.Medium);
        else RaceUI.BigNumber(number,value.ToString(),ink,26);
        RaceUI.Tiny(new(r.x,r.yMax-21,r.width,20),("RR_Profile"+key).Translate(),RaceUI.Muted,TextAnchor.MiddleCenter);
    }
    const float OverviewHeight=530;
    // V3: "Driving skills" heading with the ability guide entry next to the title; the legend keeps the
    // right side and moves into the tooltip only when the bar is too narrow for both.
    void SkillsHeading(Rect bar){
        string title="RR_ProfileSkills".Translate(),legend="RR_SkillLegend".Translate();
        float titleW,legendW;var font=Text.Font;
        try{Text.Font=GameFont.Tiny;titleW=Text.CalcSize(title).x;legendW=Text.CalcSize(legend).x;}finally{Text.Font=font;}
        float entryW=DriverAbilityGuide.EntryWidth();
        bool roomForLegend=8+titleW+8+entryW+12+legendW+8<=bar.width;
        RaceUI.SectionBar(bar,title,roomForLegend?legend:null);
        var entry=new Rect(bar.x+8+titleW+8,bar.y+3,entryW,bar.height-6);
        if(!roomForLegend)TooltipHandler.TipRegion(new Rect(bar.x,bar.y,entry.x-bar.x,bar.height),legend);
        if(DriverAbilityGuide.Entry(entry))DriverAbilityGuide.Toggle(this);
    }
    void Overview(Rect r){
        float w=RaceUI.BeginScroll(r,ref overviewScroll,OverviewHeight);
        try{
            float left=Mathf.Min(440,w*.57f),rw=w-left-24,x=left+12;
            SkillsHeading(new(0,0,left,26));
            Skills(Subject,new(10,30,left-20,136),false,out var body);
            RaceUI.SectionBar(new(0,171,left,26),RaceUI.T("Body"));
            var caps=Subject.health.capacities;
            void BodyCell(int index,string label,float value){
                float width=(left-24)/2,x=10+(index%2)*(width+4),y=201+(index/2)*31;
                RaceUI.FitLabel(new(x,y,width-51,26),label,RaceUI.Muted);
                RaceUI.Label(new(x+width-51,y,46,26),value.ToString("P0"),RaceUI.Ink,TextAnchor.MiddleRight);
            }
            BodyCell(0,PawnCapacityDefOf.Consciousness.LabelCap,caps.GetLevel(PawnCapacityDefOf.Consciousness));
            BodyCell(1,PawnCapacityDefOf.Manipulation.LabelCap,caps.GetLevel(PawnCapacityDefOf.Manipulation));
            BodyCell(2,PawnCapacityDefOf.Sight.LabelCap,caps.GetLevel(PawnCapacityDefOf.Sight));
            BodyCell(3,NeedDefOf.Rest.LabelCap,Subject.needs.rest?.CurLevelPercentage??1);
            TooltipHandler.TipRegion(new Rect(10,201,left-20,60),body);
            RaceUI.SectionBar(new(0,270,left,26),"RR_ProfileExperience".Translate(),
                "RR_DriverGrowth".Translate((RacePlaySettings.Current.GrowthTenths/10f).ToString("0.0")));
            var data=Current.Game.GetComponent<ColonyDrivers>();var xp=data.Experience(data.Talent(Subject).Id);
            void Experience(int y,string key,long metres){
                RaceUI.Tiny(new(10,y,left-20,21),("RR_Profile"+key).Translate(),RaceUI.Muted);
                RaceUI.Label(new(10,y,left-20,21),$"{metres/1000d:F2} km",RaceUI.Ink,TextAnchor.MiddleRight);
            }
            Experience(297,"Practice",xp.PracticeMetres);Experience(319,"RaceKm",xp.RaceMetres);
            var bg=RacingBackground.History(Subject);
            var gates=Subject.Map?.listerBuildings.allBuildingsColonist.OfType<StartGate>().Take(2).ToArray();
            var gate=Find.Selector.SingleSelectedThing as StartGate ?? (gates?.Length==1?gates[0]:null);
            var key=gate?.CourseKey;
            RaceUI.Tiny(new(10,342,left-20,36),Subject.story.Childhood?.TitleCapFor(Subject.gender)+" / "+Subject.story.Adulthood?.TitleCapFor(Subject.gender),RaceUI.Ink);
            RaceUI.Tiny(new(10,376,left-20,24),"RR_BackgroundKm".Translate(bg.Practice/1000d,bg.Race/1000d),RaceUI.Muted);
            RaceUI.Tiny(new(10,400,left-20,24),"RR_LearnedKm".Translate(((xp.LearnedPractice??xp.PracticeMetres)/1000).ToString("F2"),((xp.LearnedRace??xp.RaceMetres)/1000).ToString("F2")),RaceUI.Muted);
            var familiarity=new Rect(10,424,left-20,26);
            var nameBox=familiarity;nameBox.width*=.52f;
            RaceUI.TinyFit(nameBox,gate?.CourseLabel??"RR_NoCourse".Translate().ToString(),RaceUI.Muted);
            RaceUI.Tiny(familiarity,"RR_FamiliarKm".Translate((xp.Known(key,gate?.FraId)/1000d).ToString("F2")),RaceUI.Muted,TextAnchor.MiddleRight);
            if(xp.Courses.Count>0 && Mouse.IsOver(familiarity))
                TooltipHandler.TipRegion(familiarity,string.Join("\n",xp.Courses.OrderByDescending(e=>e.Value)
                    .Select(e=>$"{Circuits.Resolve(e.Key)}  {e.Value/1000d:F2} km")));
            var start=data.Talent(Subject);
            var baseCareer=new DriverExperience().Apply(start,null,bg.Practice,bg.Race);
            var career=ColonyDrivers.Permanent(Subject,null);
            RaceUI.Label(new(10,454,left-20,48),"RR_TrainingGain".Translate(
                ((career.Pace-baseCareer.Pace)*100).ToString("F1"),((career.Consistency-baseCareer.Consistency)*100).ToString("F1"),
                ((career.Racecraft-baseCareer.Racecraft)*100).ToString("F1"),((career.TyreManagement-baseCareer.TyreManagement)*100).ToString("F1")),RaceUI.Muted,TextAnchor.UpperLeft,GameFont.Tiny,true);
            RaceUI.Fill(new(left,0,1,Mathf.Max(OverviewHeight,r.height)),RaceUI.Rule);
            RaceUI.SectionBar(new(left+1,0,w-left-1,26),"RR_ProfileLicence".Translate());
            var o=FraOffice.Current;string id=ColonyDrivers.Key(Subject);
            if(o.Book.Licences.TryGetValue(id,out var licence)){
                var box=new Rect(x,41,rw,94);RaceUI.Border(box,RaceUI.Rule);RaceUI.Fill(new(x,41,3,94),RaceUI.Accent);
                RaceUI.Label(new(x+11,47,rw-24,35),licence.Number,RaceUI.Accent,TextAnchor.MiddleLeft,GameFont.Medium);
                RaceUI.Tiny(new(x+11,87,rw-90,25),"RR_LicenceIssued".Translate(licence.Year,licence.Day),RaceUI.Muted);
                RaceUI.Tag(new(x+rw-74,88,67,20),"RR_ProfileValid".Translate(),RaceUI.Accent);
            }else{
                var v=o.Check(Subject);var missing=new List<string>();
                void Requirement(int i,string label,string value,double ratio){
                    int y=38+i*51;var ink=ratio>=1?RaceUI.Good:RaceUI.Warn;
                    if(ratio<1)missing.Add(label+" "+value);
                    RaceUI.Label(new(x,y,rw,25),label,RaceUI.Muted);
                    RaceUI.Label(new(x,y,rw,25),value,ink,TextAnchor.MiddleRight);RaceUI.Meter(new(x,y+28,rw,4),ratio,ink);
                }
                int needFinishes=RacePlaySettings.Finishes;long needMetres=RacePlaySettings.Metres;
                Requirement(0,"RR_ProfileFinishes".Translate(),$"{v.classified} / {needFinishes}",needFinishes>0?v.classified/(double)needFinishes:1);
                Requirement(1,"RR_ProfileRaceKm".Translate(),$"{v.metres/1000d:F1} / {needMetres/1000d:0.#} km",needMetres>0?v.metres/(double)needMetres:1);
                if(!RacingCareer.Professional)missing.Insert(0,RacingCareer.Locked(CareerStage.Professional));
                Requirement(2,RaceUI.T("Body"),RaceUI.T(v.fit?"Fit":"Unfit"),v.fit?1:0);
                if(RaceUI.Button(new(x,198,rw,30),"RR_ApplyLicence".Translate(),Subject.IsColonistPlayerControlled && RacingCareer.Professional && Authority.Eligible(v.classified,v.metres,v.fit,needFinishes,needMetres)?RaceUI.Style.Primary:RaceUI.Style.Disabled,string.Join("\n",missing)))
                    o.Book.Apply(id,v.classified,v.metres,v.fit,FraOffice.Year,FraOffice.Day,needFinishes,needMetres);
            }
            if(RaceUI.Button(new(x,o.Book.Licences.ContainsKey(id)?147:238,rw,30),FraWindow.T("Authority")))RacingMainButton.OpenAuthority();
        }finally{RaceUI.EndScroll(ref overviewScroll);}
    }
    void Career(Rect r){
        int ticks=Find.TickManager.TicksGame;
        if(vehicles==null || ticks<vehiclesTick || ticks-vehiclesTick>=120){
            vehicles=FraOffice.Assets().ToDictionary(c=>c.VehicleId);
            vehiclesTick=ticks;
        }
        var t=record.Totals;int[] values={t.Starts,t.Wins,t.Poles,t.Podiums,t.Fastest,t.Retired};
        string[] stats={"Starts","Wins","Poles","Podiums","Fastest","Retired"};
        for(int i=0;i<6;i++)Stat(new(i*r.width/6,r.y,r.width/6,55),stats[i],values[i],true);
        float y=r.y+56;
        var outer=new Rect(0,y+26,r.width,r.yMax-y-54);
        float w=RaceUI.ContentWidth(outer,record.Rows.Length*28);
        float[] widths={96,w-553,51,144,46,48,80,88};string[] headers={"Date","Event","Team","Car","Grid","Pos","Best","State"};
        RaceUI.Fill(new(0,y,r.width,26),RaceUI.Stripe);
        float x=0;
        for(int i=0;i<8;i++){RaceUI.Tiny(new(x+4,y,widths[i]-6,26),("RR_Profile"+headers[i]).Translate(),RaceUI.Muted);x+=widths[i];}
        if(record.Rows.Length==0)RaceUI.Label(outer,"RR_NoHistory".Translate(),RaceUI.Muted,TextAnchor.MiddleCenter);
        RaceUI.BeginScroll(outer,ref scroll,record.Rows.Length*28);
        try{for(int i=0;i<record.Rows.Length;i++){
            var row=record.Rows[i];var box=new Rect(0,i*28,w,27);RaceUI.RowBackground(box,i,false,false);x=0;int col=0;
            void Cell(string label,Color ink,TextAnchor align=TextAnchor.MiddleLeft,bool bold=false){
                float width=widths[col++];var cell=new Rect(x+4,box.y,width-7,27);string value=(label??"—").Truncate(cell.width);
                RaceUI.Label(cell,bold?"<b>"+value+"</b>":value,ink,align);if(label!=null)TooltipHandler.TipRegion(cell,label);x+=width;
            }
            Cell(row.Day.HasValue?"RR_HistDay".Translate(row.Day.Value).ToString():"—",RaceUI.Muted);
            string circuit=Circuits.Resolve(row.Circuit);
            Cell(HistoryWindow.TypeName(row.Meeting)+(string.IsNullOrEmpty(circuit)?"":" · "+circuit),row.Meeting==MeetingType.FraGrandPrix?RaceUI.Accent:RaceUI.Ink);
            Cell(row.TeamCode??row.TeamId,RaceUI.Muted);Cell(row.VehicleId!=null && vehicles.TryGetValue(row.VehicleId,out var car) && car.Spawned?car.VehicleName:"—",RaceUI.Muted);Cell(row.Grid>0?"P"+row.Grid:"—",RaceUI.Ink);
            Cell(row.Status!=EntryStatus.DNS && row.Rank.HasValue?"P"+row.Rank:"—",row.Rank==1?RaceUI.Yellow:row.Rank<=3?RaceUI.Ink:RaceUI.TeamInk,TextAnchor.MiddleRight,true);
            Cell(row.Best.HasValue?TimeSpan.FromSeconds(row.Best.Value).ToString(@"m\:ss\.fff"):"—",row.Best.HasValue && record.Best[row.EventId]==row.Best?RaceUI.Purple:RaceUI.Ink);
            Cell(("RR_Hist"+row.Status).Translate(),row.Status is EntryStatus.Finished or EntryStatus.Lapped?RaceUI.Muted:RaceUI.Bad);
            if(Widgets.ButtonInvisible(box))Find.WindowStack.Add(new HistoryWindow(eventId:row.EventId));
        }}finally{RaceUI.EndScroll(ref scroll);}
        RaceUI.Tiny(new(8,r.yMax-27,r.width-16,26),"RR_CareerRowHint".Translate(),RaceUI.Muted);
    }
}
