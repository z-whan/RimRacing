using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using RimRacing.Core;

namespace RimRacing.Integration;
public sealed class RaceOrganizer : PitWallWindow
{
    private readonly RaceManager manager;
    private readonly StartGate gate;
    private int count,laps;
    private readonly Pawn[] drivers=new Pawn[2];
    private readonly List<Pawn> viewers=new();
    private Area_Allowed Area=>gate.SpectatorArea;
    private readonly bool[] automatic=new bool[2];
    internal void ToggleStrategy(int slot)=>automatic[slot]=!automatic[slot];
    private readonly Compound[] compounds={Compound.Medium,Compound.Medium};
    internal void CycleTyre(int slot)=>compounds[slot]=compounds[slot] switch {
        Compound.Medium=>Compound.Soft,Compound.Soft=>Compound.Hard,_=>Compound.Medium};
    private Vector2 scroll;
    private readonly GarageCar[] nominated=new GarageCar[2];
    public override Vector2 InitialSize=>new(System.Math.Min(800,UI.screenWidth-16),System.Math.Min(UI.screenHeight-38,640));
    Vector2 rulesScroll;
    // Team: the classic paired team weekend. Club/Open: an individual field from the local driver pool.
    internal enum Mode {Team,Club,Open}
    static readonly Mode[] StandardModes={Mode.Club,Mode.Open},DebugModes={Mode.Team,Mode.Club,Mode.Open};
    static bool TeamAvailable=>Prefs.DevMode && DebugSettings.godMode;
    internal Mode mode;
    bool promote;
    int Prestige=>FraOffice.Current.Reputation(gate);
    private readonly LocalMeetSite site;
    bool Local=>mode!=Mode.Team;
    MeetingType Tier=>mode==Mode.Open?MeetingType.Open:mode==Mode.Club?MeetingType.Club:count==2?MeetingType.Club:MeetingType.Open;
    int LocalMax=>System.Math.Min(LocalRacing.Rules(Tier).MaxCars,gate.Traffic?.Slots.Count??2);
    internal void SetMode(Mode value){
        if(site!=null || value==Mode.Team && !TeamAvailable)return;
        mode=value;
        if(Local)count=System.Math.Clamp(count,2,LocalMax);
        else count=System.Math.Max(2,System.Math.Min(count,gate.Traffic?.Slots.Count??2)&~1);
    }
    static IEnumerable<GarageCar> HomeCars=>Find.Maps.Where(m=>m.IsPlayerHome).SelectMany(m=>m.GetComponent<RaceManager>().Entries()).Where(RaceManager.LocalCarReady);
    // At a local venue: tier, field and distance are fixed; colonists here race cars parked at home.
    public RaceOrganizer(StartGate gate,LocalMeetSite site){
        this.gate=gate;this.site=site;manager=gate.Map.GetComponent<RaceManager>();
        mode=site.Tier==MeetingType.Open?Mode.Open:Mode.Club;
        count=System.Math.Min(site.Cars,gate.Traffic?.Slots.Count??2);laps=site.Laps;
        var cars=HomeCars.ToArray();var team=TeamRegistry.Current;
        var people=gate.Map.mapPawns.FreeColonistsSpawned.Where(p=>manager.Eligible(p) && ColonyDrivers.CanDrive(p)).ToList();
        for(int i=0;i<2;i++){
            automatic[i]=RacePlaySettings.Current?.AutomaticLocalStrategy??true;
            nominated[i]=(team.DefaultsSet?cars.FirstOrDefault(c=>c.thingIDNumber==team.Vehicles[i]):null)??cars.Except(nominated).FirstOrDefault();
            drivers[i]=people.Except(drivers).FirstOrDefault(p=>p.thingIDNumber==team.Pilots[i])??people.Except(drivers).FirstOrDefault();
        }
        forcePause=true;draggable=true;
    }
    public RaceOrganizer(StartGate gate,int count,int laps){
        this.gate=gate;manager=gate.Map.GetComponent<RaceManager>();this.count=count;this.laps=laps;
        SetMode(Mode.Club);
        var defaults=manager.Entries().Where(RaceManager.OnBay).ToArray();var team=TeamRegistry.Current;
        for(int i=0;i<2;i++){
            automatic[i]=RacePlaySettings.Current?.AutomaticLocalStrategy??true;
            nominated[i]=team.DefaultsSet?defaults.FirstOrDefault(c=>c.thingIDNumber==team.Vehicles[i]):defaults.ElementAtOrDefault(i);
            drivers[i]=gate.Map.mapPawns.FreeColonistsSpawned.Except(drivers).FirstOrDefault(p=>p.thingIDNumber==team.Pilots[i] && manager.Eligible(p) && ColonyDrivers.CanDrive(p));
        }
        forcePause=true;draggable=true;
    }
    internal void Select(Pawn p,bool driver){
        int slot=System.Array.IndexOf(drivers,p);
        if(driver && slot>=0){drivers[slot]=null;return;}
        if(!driver && viewers.Remove(p))return;
        if(!manager.Eligible(p))return;
        if(driver){
            if(!ColonyDrivers.CanDrive(p))return;
            slot=System.Array.IndexOf(drivers,null);if(slot<0)return;
            viewers.Remove(p);drivers[slot]=p;
        }else if(viewers.Count<9){
            if(slot>=0)drivers[slot]=null;
            viewers.Add(p);
        }
    }
    bool SlotsReady=>gate.Spawned && gate.Track!=null && gate.Traffic?.Slots.Count>=count;
    bool TrackFree=>!manager.ActivityBusy;
    bool CarsReady=>site!=null?nominated.All(c=>c==null || RaceManager.LocalCarReady(c)) && Pairs.Length>0:
        nominated.All(c=>c==null || c.Spawned && c.Map==gate.Map && c.Faction==Faction.OfPlayer && (!Local || RaceManager.OnBay(c)));
    // Away entries: one per slot with both a driver and a car.
    int[] Pairs=>Enumerable.Range(0,2).Where(i=>drivers[i]!=null && nominated[i]!=null).ToArray();
    int Fee=>site!=null && !site.FeePaid?LocalRacing.Rules(site.Tier).EntryFee:0;
    bool FeeReady=>Fee==0 || VenueSilver.Count(gate.Map)>=Fee;
    bool PeopleReady=>drivers.Where(p=>p!=null).All(p=>manager.Eligible(p) && ColonyDrivers.CanDrive(p));
    bool AreaReady=>viewers.Count==0 || ViewingArea.Usable(gate.Map,Area);
    bool Ready=>(Local || TeamAvailable) && SlotsReady && TrackFree && CarsReady && PeopleReady && AreaReady && FeeReady && (site==null || site.CanEnter);
    internal bool Submit(){
        if(!Ready){
            Messages.Message("RR_CheckRoster".Translate(),MessageTypeDefOf.RejectInput,false);return false;
        }
        if(viewers.Count>0)ViewingArea.Warn(gate,Area);
        var slots=site!=null?Pairs:new[]{0,1};
        if(site!=null)manager.PrepareLocal(gate,site.Plan,count,laps,slots.Select(i=>nominated[i]).ToArray(),true,site.EventId);
        else if(Local)manager.PrepareLocal(gate,LocalMeetPlan.Home(Tier,count,Rand.Int,promote?Prestige:0,promote),count,laps,nominated,false);
        else manager.PrepareWeekend(gate,count,laps,Rand.Int,nominated);
        if(!manager.OwnsPack(gate) || manager.Weekend==null)return false;
        if(Fee>0){
            if(!VenueSilver.Pay(gate.Map,Fee)){manager.AbortWeekend();return false;}
            site.FeePaid=true;
        }
        var pair=manager.Weekend.Data.Seats.OrderBy(s=>s.TeamOrder).ThenBy(s=>s.Driver.Id).Take(slots.Length).ToArray();
        for(int i=0;i<pair.Length;i++){pair[i].StartingTyre=compounds[slots[i]];pair[i].Automatic=automatic[slots[i]];}
        manager.Bind(slots.Select(i=>drivers[i]),viewers,Area);Close(false);return true;
    }
    enum Role {Driver,Viewer,None}
    void SetRole(Pawn p,Role role){
        if(role==Role.None){int i=System.Array.IndexOf(drivers,p);if(i>=0)drivers[i]=null;viewers.Remove(p);return;}
        bool driver=role==Role.Driver;
        if(driver?System.Array.IndexOf(drivers,p)>=0:viewers.Contains(p))return;
        if(driver?drivers.All(v=>v!=null):viewers.Count>=9){
            Messages.Message((driver?"RR_DriverFull":"RR_ViewerFull").Translate(),MessageTypeDefOf.RejectInput,false);return;
        }
        Select(p,driver);
    }
    void PickDriver(int slot){
        int other=1-slot;
        var menu=new List<FloatMenuOption>();
        foreach(var p in gate.Map.mapPawns.FreeColonistsSpawned.Where(manager.Eligible).Where(ColonyDrivers.CanDrive).OrderBy(p=>p.LabelShort)){
            if(p==drivers[slot])continue;
            string label=p.LabelShortCap;
            if(p==drivers[other])label+=" · "+"RR9_SwapDriver".Translate(other+1);
            menu.Add(new FloatMenuOption(label,()=>{
                if(!manager.Eligible(p) || !ColonyDrivers.CanDrive(p))return;
                if(p==drivers[other])drivers[other]=drivers[slot];
                viewers.Remove(p);
                drivers[slot]=p;
            }));
        }
        string empty=site==null?RaceUI.T("LoanDriver"):"RR_LocalNoDriver".Translate().ToString();
        menu.Add(new FloatMenuOption(empty,drivers[slot]==null?null:()=>drivers[slot]=null));
        Find.WindowStack.Add(new FloatMenu(menu));
    }
    void PickCar(int slot){
        var source=site!=null?HomeCars:Local?manager.Entries().Where(RaceManager.OnBay):manager.Entries();
        var menu=source.Where(c=>c!=nominated[1-slot]).Select(c=>new FloatMenuOption(c.VehicleName,()=>nominated[slot]=c)).ToList();
        menu.Add(new FloatMenuOption((site!=null?"RR_LocalNoEntry":"RR_Loan").Translate(),()=>nominated[slot]=null));Find.WindowStack.Add(new FloatMenu(menu));
    }
    void Rules(Rect outer){
        int capacity=gate.Traffic.Slots.Count,choices=capacity/2;
        float o=site!=null?72:32;
        float height=434+o+(Local && site==null?(mode==Mode.Open?78:58):0);
        float w=RaceUI.BeginScroll(outer,ref rulesScroll,height);
        try{
            RaceUI.SectionBar(new(0,0,w,28),RaceUI.T("Rules"));
            if(site!=null){
                var r=LocalRacing.Rules(site.Tier);
                RaceUI.Tiny(new(8,30,w-16,36),"RR_LocalFacts".Translate(count,r.Distance,r.EntryFee,string.Join(" / ",r.Prizes)),RaceUI.Ink);
                RaceUI.Tiny(new(8,67,w-16,36),"RR_LocalFixed".Translate(laps,Fee>0?"RR_LocalFeeDue".Translate(Fee,VenueSilver.Count(gate.Map)):"RR_LocalFeeNone".Translate()),RaceUI.Muted);
            }else{
                var formats=TeamAvailable?DebugModes:StandardModes;
                var labels=formats.Select(format=>("RR_OrganizerMode"+format).Translate().ToString()).ToArray();
                var modeFont=Text.Font;float[] need;
                try{Text.Font=GameFont.Small;need=labels.Select(s=>Text.CalcSize(s).x+16).ToArray();}finally{Text.Font=modeFont;}
                float spare=(w-12-need.Sum())/formats.Length,bx=6;
                for(int n=0;n<formats.Length;n++){
                    float bw=spare>=0?need[n]+spare:(w-12)*need[n]/need.Sum();
                    if(RaceUI.Button(new(bx,31,bw-3,26),labels[n],mode==formats[n]))SetMode(formats[n]);bx+=bw;
                }
            }
            RaceUI.Tiny(new(8,31+o,w-16,20),"RR_Field".Translate(),RaceUI.Muted);
            RaceUI.Tiny(new(8,31+o,w-16,20),"RR_Capacity".Translate(capacity),RaceUI.Muted,TextAnchor.MiddleRight);
            float step=Mathf.Min(32,(w-12)/Mathf.Max(1,choices));
            int recommended=gate.Traffic.Recommended&~1;
            if(site!=null)RaceUI.Label(new(8,54+o,w-16,26),count.ToString(),RaceUI.Ink,TextAnchor.MiddleCenter);
            else if(Local){
                float x=w/2-64;
                if(RaceUI.Button(new(x,54+o,30,26),"◀",count>2?RaceUI.Style.Default:RaceUI.Style.Disabled))count--;
                RaceUI.Label(new(x+30,54+o,68,26),count.ToString(),RaceUI.Ink,TextAnchor.MiddleCenter);
                if(RaceUI.Button(new(x+98,54+o,30,26),"▶",count<LocalMax?RaceUI.Style.Default:RaceUI.Style.Disabled))count++;
            }else if(step>=28){
                for(int i=0;i<choices;i++){
                    int n=(i+1)*2;
                    if(RaceUI.Button(new(6+i*step,54+o,step-2,26),n+(recommended==n?"★":""),n==count))count=n;
                }
            }else{
                float x=w/2-64;
                if(RaceUI.Button(new(x,54+o,30,26),"◀",count>2?RaceUI.Style.Default:RaceUI.Style.Disabled))count-=2;
                RaceUI.Label(new(x+30,54+o,68,26),count+(count==recommended?"★":""),RaceUI.Ink,TextAnchor.MiddleCenter);
                if(RaceUI.Button(new(x+98,54+o,30,26),"▶",count<choices*2?RaceUI.Style.Default:RaceUI.Style.Disabled))count+=2;
            }
            float y=83+o;
            if(Local && site==null){
                if(RaceUI.Button(new(6,y,w-12,26),"RR9_Promote".Translate(Prestige,(promote?"RR9_Yes":"RR9_No").Translate()),promote))promote=!promote;
                var schedule=LocalCircuit.Current?.Schedule;
                var plan=LocalMeetPlan.Home(Tier,count,0,promote?Prestige:0,promote);
                int award=schedule?.HomeBonus(FraOffice.Year,Tier,plan.Promotion,count,plan.Advertised)??0;
                RaceUI.TinyFit(new(8,y+27,w-16,24),"RR9_Publicity".Translate(plan.Pros,award),RaceUI.Muted);
                y+=58;
                if(mode==Mode.Open){
                    bool paid=schedule?.OpenPrizeYear>=FraOffice.Year;
                    string prize=paid?"RR9_PodiumPaid".Translate():"RR9_PodiumYear".Translate(LocalRacing.Open.PrizeField);
                    RaceUI.TinyFit(new(8,y-7,w-16,22),prize,paid?RaceUI.Yellow:RaceUI.Muted);
                    y+=20;
                }
            }
            RaceUI.Tiny(new(8,y,w-16,20),"RR_WeekendDistance".Translate(),RaceUI.Muted);y+=22;
            int[] distances={3,8,10,12,24};step=(w-12)/distances.Length;
            if(site!=null)RaceUI.Label(new(8,y,w-16,26),laps.ToString(),RaceUI.Ink,TextAnchor.MiddleCenter);
            else for(int i=0;i<distances.Length;i++)if(RaceUI.Button(new(6+i*step,y,step-3,26),distances[i].ToString(),laps==distances[i]))laps=distances[i];
            y+=34;RaceUI.SectionBar(new(0,y,w,28),RaceUI.T("OurEntries"));y+=32;
            for(int i=0;i<2;i++){
                RaceUI.Label(new(8,y,24,28),(i+1).ToString(),RaceUI.Accent,TextAnchor.MiddleLeft,GameFont.Medium);
                var driverBox=new Rect(34,y,w-214,26);
                bool loan=drivers[i]==null && site==null;
                string driver=drivers[i]?.LabelShortCap.ToString()??(loan?RaceUI.T("LoanDriver"):"RR_LocalNoDriver".Translate().ToString());
                Widgets.DrawHighlightIfMouseover(driverBox);
                RaceUI.Label(driverBox,driver.Truncate(driverBox.width),loan?RaceUI.Yellow:drivers[i]==null?RaceUI.Muted:RaceUI.Ink);
                TooltipHandler.TipRegion(driverBox,loan?"RR9_TemporaryHelp".Translate().ToString():driver+" · "+"RR9_ChooseDriver".Translate());
                if(Widgets.ButtonInvisible(driverBox) || RaceUI.Button(new(driverBox.xMax+3,y,31,26),"▾",RaceUI.Style.Default,"RR9_ChooseDriver".Translate()))PickDriver(i);
                var car=nominated[i];string title=car?.VehicleName??(site!=null?"RR_LocalNoEntry".Translate().ToString():RaceUI.T("LoanCar"));
                if(car!=null && RaceWindows.Link(new(w-138,y,99,26),title))RaceWindows.OpenCar(car);
                if(RaceUI.Button(car==null?new(w-138,y,130,26):new(w-39,y,31,26),car==null?title+" ▾":"▾"))PickCar(i);
                if(RaceUI.Button(new(32,y+31,102,24),RaceUI.T(automatic[i]?"Auto":"Manual"),automatic[i]))ToggleStrategy(i);
                for(int index=0;index<3;index++){
                    Compound tyre=index==0?Compound.Soft:index==1?Compound.Medium:Compound.Hard;var b=new Rect(139+index*27,y+31,23,23);
                    bool selected=!automatic[i] && compounds[i]==tyre;
                    RaceUI.TyreRing(b.ContractedBy(2),tyre,opacity:automatic[i]?.38f:selected?1f:.68f);
                    if(selected)RaceUI.Border(b,RaceUI.Ink);
                    if(!automatic[i] && Widgets.ButtonInvisible(b))compounds[i]=tyre;
                }
                RaceUI.Label(new(222,y+26,w-227,36),automatic[i]?RaceUI.T("AutoTyre"):("RR_"+compounds[i]).Translate().ToString(),RaceUI.Muted,TextAnchor.MiddleLeft,GameFont.Tiny,true);
                y+=67;
            }
            RaceUI.SectionBar(new(0,y,w,28),RaceUI.T("Audience"),viewers.Count+" / 9");y+=33;
            RaceUI.Tiny(new(8,y,w-16,20),RaceUI.T("AreaLabel"),RaceUI.Muted);y+=22;
            ViewingArea.Picker(new(6,y,w-12,28),gate,Area,a=>gate.SpectatorArea=a,viewers.Count>0,this);
        }finally{RaceUI.EndScroll(ref rulesScroll);}
    }
    void DriverScores(Pawn p,Rect name,float w){
        float y=name.y;
        bool licensed=FraOffice.Current.Book.Licences.TryGetValue(ColonyDrivers.Key(p),out var licence);
        RaceUI.Tag(new(name.xMax,y+4,85,19),licensed?licence.Number:RaceUI.T("NoLicence"),licensed?RaceUI.Accent:RaceUI.Muted);
        var effective=ColonyDrivers.Current(p,out var body,gate.CourseKey,gate.FraId);
        var innate=Current.Game.GetComponent<ColonyDrivers>().Talent(p);
        string Scores(DriverProfile d)=>$"{d.Pace:P0} / {d.Consistency:P0} / {d.Racecraft:P0} / {d.Aggression:P0} / {d.TyreManagement:P0}";
        TooltipHandler.TipRegion(new(6,y,w-182,56),RaceUI.T("Innate")+" "+Scores(innate)+"\n"+body+"\n"+RaceUI.T("AtEntry")+" "+Scores(effective));
        // V1.1: share the row by label length so long names (轮胎管理, Consistency) stay whole.
        string[] skillKeys={"Pace","Consistency","Racecraft","Aggression","TyreManagement"};
        var spans=new float[5];
        var font=Text.Font;try{Text.Font=GameFont.Tiny;for(int k=0;k<5;k++)spans[k]=Text.CalcSize(RaceUI.T(skillKeys[k])).x+24;}finally{Text.Font=font;}
        float spanSum=spans.Sum(),skillX=8;
        // Too narrow for full names (high UI scale): equal columns so every short form fits.
        if(w-186<spanSum){for(int k=0;k<5;k++)spans[k]=1;spanSum=5;}
        void Skill(int n,string key,double value){
            float width=(w-186)*spans[n]/spanSum;float x=skillX;skillX+=width;
            string number=$"{value*100:F0}";
            float nw;var nf=Text.Font;try{Text.Font=GameFont.Tiny;nw=Text.CalcSize(number).x;}finally{Text.Font=nf;}
            RaceUI.SkillLabel(new(x,y+27,width-nw-7,18),key);
            RaceUI.Tiny(new(x,y+27,width-3,18),number,RaceUI.Ink,TextAnchor.MiddleRight);
            RaceUI.Meter(new(x,y+48,width-5,3),value,RaceUI.Accent);
        }
        Skill(0,"Pace",effective.Pace);Skill(1,"Consistency",effective.Consistency);Skill(2,"Racecraft",effective.Racecraft);Skill(3,"Aggression",effective.Aggression);Skill(4,"TyreManagement",effective.TyreManagement);
    }
    void Roster(Rect r){
        var all=gate.Map.mapPawns.FreeColonistsSpawned;
        var people=all.Where(manager.Eligible).OrderBy(p=>p.LabelShort).ToArray();
        RaceUI.SectionBar(new(r.x,r.y,r.width,28),RaceUI.T("People"),"RR_RosterCounts".Translate(drivers.Count(p=>p!=null),viewers.Count));
        RaceUI.Tiny(new(r.x+8,r.y+29,r.width-16,21),RaceUI.T("Driver"),RaceUI.Muted);
        var outer=new Rect(r.x,r.y+50,r.width,r.height-78);
        float w=RaceUI.BeginScroll(outer,ref scroll,people.Length*58);
        try{for(int i=0;i<people.Length;i++){
            Pawn p=people[i];float y=i*58;Role role=System.Array.IndexOf(drivers,p)>=0?Role.Driver:viewers.Contains(p)?Role.Viewer:Role.None;
            RaceUI.RowBackground(new(0,y,w,57),i,role==Role.Driver,false);
            var name=new Rect(8,y,w-272,27);
            RaceUI.Label(name,"<b>"+p.LabelShortCap.ToString().Truncate(name.width)+"</b>",RaceUI.Ink);
            if(Widgets.ButtonInvisible(name))RaceWindows.OpenDriver(p);
            bool adult=ColonyDrivers.OfAge(p);
            if(adult)DriverScores(p,name,w);
            else RaceUI.TinyFit(new(8,y+26,w-190,27),ColonyDrivers.MinimumAge,RaceUI.Muted);
            for(int n=0;n<3;n++){
                var choice=(Role)n;var b=new Rect(w-174+(n==0?0:n==1?47:145),y+14,n==1?96:n==0?45:26,26);
                RaceUI.Fill(b,choice==role?(role==Role.Driver?RaceUI.Selected:RaceUI.Control):RaceUI.Surface);
                if(n==0 && !adult){TooltipHandler.TipRegion(b,ColonyDrivers.AgeNotice);}
                if(n==1)TooltipHandler.TipRegion(b,"RR_InviteWatchHelp".Translate());
                RaceUI.Tiny(b,n==2?"—":(n==0?"RR_Driver":"RR_Viewer").Translate().ToString(),choice==role?RaceUI.Ink:RaceUI.Disabled,TextAnchor.MiddleCenter);
                if((n!=0 || adult) && Widgets.ButtonInvisible(b))SetRole(p,choice);
            }
        }}finally{RaceUI.EndScroll(ref scroll);}
        RaceUI.Tiny(new(r.x+6,r.yMax-26,r.width-10,24),"RR_RosterHidden".Translate(all.Count-people.Length),RaceUI.Muted);
    }
    public override void DoWindowContents(Rect r){
        if(!gate.Spawned || gate.Traffic==null){Close(false);return;}
        if(!Local && !TeamAvailable)SetMode(Mode.Club);
        RaceUI.Fill(r,RaceUI.Panel);RaceUI.WindowHeader(new(0,0,r.width,40),"RR_Weekend".Translate());
        RaceUI.Tag(new(r.width-248,9,213,22),HistoryWindow.TypeName(Tier)+(Local?" · "+"RR_LocalField".Translate():""),RaceUI.Accent);
        float left=Mathf.Min(330,r.width*.42f),body=r.height-92;
        Rules(new(0,40,left,body));RaceUI.Fill(new(left,40,1,body),RaceUI.Rule);Roster(new(left+1,40,r.width-left-1,body));
        RaceUI.Fill(new(0,r.height-52,r.width,52),RaceUI.TitleBar);
        float x=8;
        void Check(bool ok,string label){
            string value=(ok?"✓ ":"! ")+label;
            var font=Text.Font;float w;try{Text.Font=GameFont.Tiny;w=Text.CalcSize(value).x+10;}finally{Text.Font=font;}
            RaceUI.Tiny(new(x,r.height-44,w,35),value,ok?RaceUI.Muted:RaceUI.Warn);x+=w;
        }
        Check(SlotsReady,"RR_GridSlots".Translate(gate.Traffic.Slots.Count,count));Check(TrackFree,RaceUI.T("TrackFree"));
        Check(CarsReady,RaceUI.T("CarsReady"));Check(PeopleReady,RaceUI.T("DriversFit"));if(site!=null)Check(FeeReady,"RR_LocalFee".Translate(Fee));Check(AreaReady,RaceUI.T(viewers.Count==0?"NoViewers":AreaReady?"AreaSet":"AreaMissing"));
        if(RaceUI.Button(new(r.width-150,r.height-42,142,32),"RR_ConfirmRoster".Translate(),Ready?RaceUI.Style.Primary:RaceUI.Style.Disabled,Ready?null:"RR_CheckRoster".Translate().ToString()))Submit();
        if(Widgets.CloseButtonFor(r))Close();
    }
}
