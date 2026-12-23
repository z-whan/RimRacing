using System;
using System.Linq;
using System.Collections.Generic;
using RimWorld;
using RimRacing.Core;
using UnityEngine;
using Verse;
namespace RimRacing.Integration;

public sealed partial class FraOffice {
    internal static bool TravelAvailable=>true;
    internal EntryOffice Entries=>Book.ChampionshipEntries;
    internal static IEnumerable<Pawn> Colonists()=>Find.Maps.SelectMany(m=>m.mapPawns.FreeColonistsSpawned).OrderBy(p=>p.thingIDNumber);
    internal static Pawn[] Candidates()=>Colonists().Where(ColonyDrivers.OfAge).ToArray();
    internal static GarageCar[] Assets()=>Find.Maps.SelectMany(m=>m.GetComponent<RaceManager>().Entries()).ToArray();
    internal string Readiness(Pawn p,GarageCar car,int token=-1,int year=0){
        if(Contract(token,year==0?Year:year)!=null)return CarReady(car);
        if(p==null)return "NoDriver";
        if(!ColonyDrivers.OfAge(p))return "Unfit";
        if(!Book.Licences.ContainsKey(ColonyDrivers.Key(p)))return "NoLicence";
        if(!ColonyDrivers.Fit(p) || !p.Spawned || !p.Map.GetComponent<RaceManager>().Eligible(p) || p.Map.GetComponent<RaceManager>().OnDuty(p))return "Unfit";
        return CarReady(car);
    }
    internal static string CarReady(GarageCar car){
        if(car==null || !car.Spawned || car.TeamId!=ColonyTeam.Id)return "NoCar";
        if(!RaceManager.OnBay(car))return "NoBay";
        if(AwayVenue.Claim(car)!=null)return "AwayCar";
        return car.Locked?"BusyCar":"Ready";
    }
    internal EntrySeat Nominate(int pilot,int vehicle,string course=null,string venue=null,SimulationVersion rules=FormulaStandard.Current,int contractYear=0){
        var p=Candidates().FirstOrDefault(v=>v.thingIDNumber==pilot);
        var c=Assets().FirstOrDefault(v=>v.thingIDNumber==vehicle);
        if(Contract(pilot,contractYear==0?Year:contractYear) is {} hired){
            if(CarReady(c)!="Ready")return null;
            return new EntrySeat(hired.Key,hired.Id==DriverMarket.Legend?DriverName(hired):hired.Pilot.Name,pilot,vehicle,c.VehicleId,hired.Pilot.Talent,FrozenCar.From(c.EntryFor(rules)));
        }
        if(Readiness(p,c)!="Ready")return null;
        var permanent=ColonyDrivers.Permanent(p,course,venue);
        return new EntrySeat(ColonyDrivers.Key(p),p.LabelShortCap,pilot,vehicle,c.VehicleId,permanent,FrozenCar.From(c.EntryFor(rules))){Permanent=permanent};
    }
    internal EntrySeat NominateForRound(int pilot,int car,CalendarRound round){
        string course=round.Home?HostGate(round)?.CourseKey??round.Venue:round.Venue;
        return Nominate(pilot,car,course,round.Venue,round.Rules??SimulationVersion.DriverCareers);
    }
    internal bool ApplyNext(bool update=false){
        if(!Entries.Holds)return false; // A1: the annual entry needs a bought seat
        var t=TeamRegistry.Current;
        var seats=Enumerable.Range(0,2).Select(i=>Nominate(t.Pilots[i],t.Vehicles[i],contractYear:Year+1)).ToArray();
        return Entries.Apply(Year,new(ColonyTeam.Id,t.Name,t.Code,seats),Book.Teams.Contains(ColonyTeam.Id),update);
    }
    internal CircuitTraits? RoundTraits(CalendarRound round){
        if(round.Home)return HostGate(round)?.Track is {} home?CircuitTraits.Measure(home):null;
        return CircuitTemplates.Find(round.Track) is {} template && Traits.TryGetValue(template.Id,out var traits)?traits:null;
    }
    internal bool Answer(CalendarRound round,int[] pilots,int[] cars,bool decline){
        if(Championships.GetValueOrDefault(Year)?.Decisions.ContainsKey(round.Id)==true)return false;
        if(GetVenue(round,false)?.Flight is FlightPhase.HomeApproach or FlightPhase.Outbound or FlightPhase.Parked or FlightPhase.Boarding)return false;
        if(!Book.Seasons.TryGetValue(Year,out var calendar) || !calendar.Contains(round) || Day>=round.Day ||
            !Entries.Invitations.TryGetValue(round.Id,out var invite))return false;
        var seats=new EntrySeat[2];
        if(!decline){
            for(int i=0;i<2;i++){
                if(pilots[i]==-1 && cars[i]<0)continue;
                seats[i]=NominateForRound(pilots[i],cars[i],round);
                if(seats[i]==null)return false;
            }
            if(seats.All(s=>s==null))return false;
        }
        var kept=new List<GarageCar>();
        if(!decline)Tune(seats,round,kept);
        if(!invite.Respond(seats))return false;
        foreach(var car in kept)Messages.Message("RR9_TuneSkipped".Translate(car.VehicleName),car,MessageTypeDefOf.CautionInput,false);
        return true;
    }
    // A reply can be given and changed until boarding starts or the round closes.
    internal bool Editable(CalendarRound round,RoundInvitation invite)=>!invite.Closed && invite.Arrived.Length==0 &&
        GetVenue(round,false)?.Flight is not (FlightPhase.HomeApproach or FlightPhase.Outbound or FlightPhase.Parked or FlightPhase.Boarding);
    // The recommended setup goes into the entry alone. The car in the garage keeps the setup the player gave it.
    internal void Tune(EntrySeat[] seats,CalendarRound round,List<GarageCar> kept=null){
        if(round.Rules is not >=SimulationVersion.GrandPrix)return;
        var assets=Assets();
        for(int i=0;i<seats.Length;i++){
            if(seats[i] is not {} seat || assets.FirstOrDefault(v=>v.thingIDNumber==seat.Car) is not {AutoTune:true} car)continue;
            if(!car.CanTune || Crew==0 || RoundTraits(round) is not {} traits){kept?.Add(car);continue;}
            var spec=car.EngineerSpec(car.Chassis.ForVersion(round.Rules.Value),car.PowerLevel,car.Front,car.Rear,car.Aero,car.Recommended(traits,Crew));
            seats[i]=seat with {Spec=FrozenCar.From(spec)};
        }
    }
    // The transport layer supplies stable IDs after the physical journey has finished.
    // Never re-freeze setup or driver ability when confirming arrival.
    internal bool ConfirmArrival(string eventId,string driver,string vehicle){
        var season=Championships.GetValueOrDefault(Year);
        var round=Book.Seasons.GetValueOrDefault(Year)?.FirstOrDefault(r=>r.Id==eventId);
        if(round==null || Day>round.Day || season?.Admission==null || season.OnSite.ContainsKey(eventId) ||
            !Entries.Invitations.TryGetValue(eventId,out var invitation))return false;
        var seat=invitation.Seats?.FirstOrDefault(s=>s?.Driver==driver && s?.Vehicle==vehicle);
        return seat!=null && invitation.Arrive(eventId,season.Admission,driver);
    }
    internal bool ClaimVenue(int year,CalendarRound round,bool spectators=false){
        return Year==year && Day==round.Day && Round?.Id!=round.Id &&
            Book.Seasons.TryGetValue(year,out var calendar) && calendar.Contains(round) &&
            Championships.TryGetValue(year,out var season) &&
            season.Claim(round,Entries.Invitations.GetValueOrDefault(round.Id),true,spectators);
    }
    internal bool SettleVenue(int year,CalendarRound round,RaceWeekend race){
        if(!Championships.TryGetValue(year,out var season) || season.Admission==null ||
            !Entries.Invitations.TryGetValue(round.Id,out var invite) || !season.OnSite.GetValueOrDefault(round.Id))return false;
        var arrivals=race.Data.Seats.Where(s=>s.TeamId==season.Admission.Application.Team).ToArray();
        if(arrivals.Select(s=>s.CompetitorKey).Distinct().Count()!=arrivals.Length || arrivals.Length!=invite.Arrived.Length || arrivals.Any(s=>!invite.Arrived.Contains(s.CompetitorKey) ||
            !invite.Seats.Any(e=>e!=null && e.Driver==s.CompetitorKey && e.Vehicle==s.VehicleId)))return false;
        return season.Confirm(round,race,()=>Verse.Current.Game.GetComponent<RaceArchive>()
            .Store(race,round.Venue+"/"+round.Track,invite.Absences(round.Id,season.Admission)),true);
    }
    internal void InviteToday(){
        if(!RacingCareer.Team || !Entries.Applications.ContainsKey(Year))return;
        foreach(var round in Calendar(Year)){
            if(Championships.GetValueOrDefault(Year)?.Decisions.ContainsKey(round.Id)==true || !Entries.Invite(Year,Day,round))continue;
            var kind=Championships.GetValueOrDefault(Year)?.Admission==null?"PrepOnly":"Invitation";
            var letter=(RoundInvitationLetter)LetterMaker.MakeLetter(FraWindow.T("Invitation"),FraWindow.RoundName(round)+" GP · "+FraWindow.DayLabel(round.Day)+"\n"+FraWindow.T(kind)+"\n"+FraWindow.T("DeskPath"),
                DefDatabase<LetterDef>.GetNamed("RR_RoundInvitation"));
            letter.Year=Year;letter.Round=round.Id;
            Find.LetterStack.ReceiveLetter(letter);
        }
    }
}
// A round's invitation, with a way straight to its entry form.
public sealed class RoundInvitationLetter : ChoiceLetter {
    internal int Year;internal string Round;
    bool Open=>FraOffice.Current is {} office && FraOffice.Year==Year && office.Entries.Invitations.TryGetValue(Round,out var invite) &&
        office.Championships.GetValueOrDefault(Year)?.Decisions.ContainsKey(Round)!=true &&
        office.Calendar(Year).FirstOrDefault(r=>r.Id==Round) is {} round && round.Day>FraOffice.Day && office.Editable(round,invite);
    public override IEnumerable<DiaOption> Choices{
        get{
            var entry=new DiaOption("RR_OpenEntry".Translate()){resolveTree=true,action=()=>{
                Find.LetterStack.RemoveLetter(this);
                Find.WindowStack.WindowOfType<ChampionshipDesk>()?.Close(false);
                Find.WindowStack.Add(new ChampionshipDesk(Round));
            }};
            if(!Open)entry.Disable("RR_EntryClosed".Translate());
            yield return entry;
            yield return Option_Close;
        }
    }
    public override void ExposeData(){
        base.ExposeData();Scribe_Values.Look(ref Year,"rrYear");Scribe_Values.Look(ref Round,"rrRound");
    }
}
internal sealed class ChampionshipDesk : PitWallWindow {
    readonly FraOffice office=FraOffice.Current;
    readonly int[] pilots=new int[2],cars=new int[2];
    string shown;
    static string T(string key)=>FraWindow.T(key);
    // V1.1: narrow state columns show a short tag; the full sentence stays in the tooltip.
    static void StateTag(Rect r,string state){
        string key="RR_Fra"+state+"Short";
        RaceUI.Tag(r,key.CanTranslate()?key.Translate().ToString():T(state),FraWindow.StateColor(state));
        if(key.CanTranslate())TooltipHandler.TipRegion(r,T(state));
    }
    readonly string requestedRound;
    TyreStrategyWindow.Reference forecast;
    Vector2 scroll;
    float measured=300;
    internal ChampionshipDesk(string round=null){
        requestedRound=round;draggable=true;forcePause=true;absorbInputAroundWindow=false;preventCameraMotion=false;closeOnClickedOutside=false;
    }
    public override Vector2 InitialSize=>new(Math.Min(570,UI.screenWidth-16),Math.Min(600,UI.screenHeight-32));
    internal void Manage()=>Find.WindowStack.Add(new TeamOffice(Find.CurrentMap.GetComponent<RaceManager>()));
    public override void DoWindowContents(Rect area){
        if(!RacingCareer.Team){Close(false);return;}
        var team=TeamRegistry.Current;int year=FraOffice.Year;
        RaceUI.Fill(area,RaceUI.Panel);RaceUI.WindowHeader(new(0,0,area.width,40),T("ChampionshipEntry"),true);
        if(Widgets.CloseButtonFor(area)){Close();return;}
        var round=office.Calendar(year).Where(r=>r.Day>FraOffice.Day && office.Championships.GetValueOrDefault(year)?.Decisions.ContainsKey(r.Id)!=true && office.Entries.Invitations.ContainsKey(r.Id)).OrderByDescending(r=>r.Id==requestedRound).FirstOrDefault();
        var inv=round==null?null:office.Entries.Invitations[round.Id];
        float footer=area.height-49;
        RaceUI.Fill(new(0,footer,area.width,49),RaceUI.RowB);RaceUI.Fill(new(0,footer,area.width,1),RaceUI.Rule);
        bool trip=round!=null && !round.Home && office.Championships.GetValueOrDefault(year)?.Admission!=null;
        // R2: the FRA flies the confirmed drivers on a fixed timetable; the footer states it.
        RaceUI.FitLabel(new(7,footer+3,trip?area.width-158:area.width-14,43),trip?office.TripPlan(round):T("InviteTiming"),RaceUI.Muted,GameFont.Tiny);
        if(trip && RaceUI.Button(new(area.width-143,footer+9,136,30),"RR_AwayWatch".Translate()))office.GetVenue(round,true)?.Watch();
        // V1.1: sized to the measured body instead of a fixed estimate.
        RaceUI.FitWindowHeight(this,40+measured+49);
        float y=0,width=RaceUI.BeginScroll(new Rect(0,40,area.width,footer-40),ref scroll,measured);
        Rect Row(float h=30){var row=new Rect(6,y,width-12,h);y+=h+4;return row;}
        try{
        RaceUI.SectionBar(Row(28),(year+1)+" · "+T("RegularLineup"));
        var people=FraOffice.Candidates();var assets=FraOffice.Assets();
        bool regular=true,canNow=true;
        if(assets.Any(v=>team.Vehicles.Contains(v.thingIDNumber) && v.PowerLevel<3))
            RaceUI.TinyFit(Row(24),"RR9_LowPower".Translate(),RaceUI.Warn);
        for(int i=0;i<2;i++){
            var p=people.FirstOrDefault(v=>v.thingIDNumber==team.Pilots[i]);
            var car=assets.FirstOrDefault(v=>v.thingIDNumber==team.Vehicles[i]);var row=Row();
            string state=office.Readiness(p,car,team.Pilots[i],year+1);regular&=state=="Ready";
            canNow&=office.Readiness(p,car,team.Pilots[i])=="Ready";
            RaceUI.Label(new(10,row.y,25,30),(i+1).ToString(),RaceUI.Muted);
            RaceUI.FitLabel(new(40,row.y,width*.30f,30),p?.LabelShortCap.ToString()??FraOffice.DriverName(office.Contract(team.Pilots[i],year+1)??office.Contract(team.Pilots[i],year))??"—",RaceUI.Ink,GameFont.Small,true);
            RaceUI.FitLabel(new(width*.39f,row.y,width*.38f,30),car?.VehicleName??"—",RaceUI.Ink);
            StateTag(new(width*.79f,row.y+5,width*.2f,20),state);
        }
        var buttons=Row();float half=(width-18)/2;
        if(RaceUI.Button(new(6,buttons.y,half,30),T("RegularLineup")) && Find.CurrentMap!=null)Manage();
        bool pending=office.Entries.Applications.TryGetValue(year+1,out var filed);
        bool changed=!pending || Enumerable.Range(0,2).Any(i=>filed.Regulars[i].Pawn!=team.Pilots[i] || filed.Regulars[i].Car!=team.Vehicles[i]);
        bool canApply=regular && office.Entries.Holds && office.Book.Teams.Contains(ColonyTeam.Id) && team.Pilots.Distinct().Count()==2 && team.Vehicles.Distinct().Count()==2;
        var apply=new Rect(half+12,buttons.y,half,30);
        if(!changed){RaceUI.Button(apply,T("FiledEntry"),RaceUI.Style.Disabled);}
        else if(RaceUI.Button(apply,T(pending?"UpdateEntry":"ApplyNext"),canApply?RaceUI.Style.Primary:RaceUI.Style.Disabled,T("EntryRequirements")) && !office.ApplyNext(pending))
            Messages.Message(T("EntryRequirements"),MessageTypeDefOf.RejectInput,false);
        RaceUI.FitLabel(Row(26),T(pending?"SeasonFreeze":"EntryRequirements"),RaceUI.Muted,GameFont.Tiny);
        // A1, Q17 B: a seat bought for this season can join it from the next round that has not started.
        if(office.CanEnterNow() && RaceUI.Button(Row(),"RR_SeatEnterNow".Translate(year),canNow?RaceUI.Style.Primary:RaceUI.Style.Disabled,T("EntryRequirements")) && (!canNow || !office.EnterNow()))
            Messages.Message(T("EntryRequirements"),MessageTypeDefOf.RejectInput,false);
        RaceUI.SectionBar(Row(27),T("Invitation"),round==null?null:"RR_FraReceived".Translate(round.Day-2).ToString());
        if(round==null){Widgets.Label(Row(46),office.Calendar(year).Length==0?office.PlanningLabel:T("InviteTiming"));return;}
        if(shown!=round.Id){
            var initial=inv.Seats??office.Entries.Applications[year].Regulars;
            for(int i=0;i<2;i++){pilots[i]=initial[i]?.Pawn??-1;cars[i]=initial[i]?.Car??-1;}
            shown=round.Id;
        }
        var title=Row(30);RaceUI.FitLabel(new(8,title.y,width-130,30),FraWindow.RoundName(round)+" GP",RaceUI.Ink,GameFont.Medium,true);
        RaceUI.Tag(new(width-115,title.y+5,106,20),T(inv.Reply.ToString()),FraWindow.StateColor(inv.Reply.ToString()));
        bool preview=round.Rules>=SimulationVersion.Endurance;
        var details=Row(preview?28:20);
        if(preview){
            details.xMax-=120;
            if(TyreStrategyWindow.Link(new(details.xMax+4,details.y,116,28))){
                var home=round.Home?office.HostGate(round)?.CertifiedGeometry:null;
                if(forecast==null || forecast.Round!=round || forecast.Geometry!=home)
                    forecast=new(round,home);
                Find.WindowStack.Add(new TyreStrategyWindow(forecast));
            }
        }
        RaceUI.TinyFit(details,year+" · "+FraWindow.DayLabel(round.Day)+" · "+FraWindow.Track(round)+" · "+round.Laps+" "+T("Laps"),RaceUI.Muted);
        var head=Row(20);RaceUI.Tiny(new(10,head.y,25,20),"#",RaceUI.Muted);
        RaceUI.Tiny(new(33,head.y,width*.3f,20),RaceUI.T("Driver"),RaceUI.Muted);RaceUI.Tiny(new(width*.36f,head.y,width*.4f,20),RaceUI.T("Car"),RaceUI.Muted);
        RaceUI.Tiny(new(width*.76f,head.y,width*.22f,20),RaceUI.T("State"),RaceUI.Muted);
        bool ready=false,valid=office.Editable(round,inv);
        bool editable=valid;
        for(int i=0;i<2;i++){
            int slot=i;
            var p=people.FirstOrDefault(v=>v.thingIDNumber==pilots[i]);
            var c=assets.FirstOrDefault(v=>v.thingIDNumber==cars[i]);
            var r=Row();
            void Pick(IEnumerable<FloatMenuOption> options,Action clear){
                Find.WindowStack.Add(new FloatMenu(options.Append(new FloatMenuOption(T("Vacant"),clear)).ToList()));
            }
            RaceUI.Tiny(new(8,r.y,24,30),(i+1).ToString(),RaceUI.Muted);
            if(RaceUI.Button(new(30,r.y,width*.36f-35,30),(p?.LabelShortCap.ToString()??FraOffice.DriverName(office.Contract(pilots[i],year))??T("NoDriver"))+" ▾",editable?RaceUI.Style.Default:RaceUI.Style.Disabled))
                Pick(people.Where(v=>v.thingIDNumber!=pilots[1-slot]).Select(v=>new FloatMenuOption(v.LabelShortCap,()=>pilots[slot]=v.thingIDNumber))
                    .Concat(office.Market.For(year).Where(d=>d.Driver.Token!=pilots[1-slot]).Select(d=>new FloatMenuOption(FraOffice.DriverName(d.Driver),()=>pilots[slot]=d.Driver.Token))),()=>pilots[slot]=-1);
            if(RaceUI.Button(new(width*.36f,r.y,width*.40f-5,30),(c?.VehicleName??T("NoCar"))+" ▾",editable?RaceUI.Style.Default:RaceUI.Style.Disabled))
                Pick(assets.Where(v=>v.thingIDNumber!=cars[1-slot]).Select(v=>new FloatMenuOption(v.VehicleName,()=>cars[slot]=v.thingIDNumber)),()=>cars[slot]=-1);
            string state=pilots[i]==-1 && cars[i]<0?"Vacant":office.Readiness(p,c,pilots[i]);
            ready|=state=="Ready";valid&=state is "Ready" or "Vacant";
            StateTag(new(width*.76f,r.y+5,width*.23f,20),state);
        }
        valid&=ready && (pilots[0]==-1 || pilots[0]!=pilots[1]) && (cars[0]<0 || cars[0]!=cars[1]);
        if(assets.Any(v=>cars.Contains(v.thingIDNumber) && v.PowerLevel<3))RaceUI.TinyFit(Row(24),"RR9_LowPower".Translate(),RaceUI.Warn);
        bool unchanged=inv.Reply==RoundReply.Confirmed && Enumerable.Range(0,2).All(i=>pilots[i]==(inv.Seats[i]?.Pawn??-1) && cars[i]==(inv.Seats[i]?.Car??-1));
        var reply=Row();
        bool refresh=unchanged && round.Rules is >=SimulationVersion.GrandPrix;
        if(RaceUI.Button(new(6,reply.y,half,30),refresh?"RR9_RefreshEntry".Translate():T("ConfirmEntry"),
            valid && (!unchanged || refresh)?RaceUI.Style.Primary:RaceUI.Style.Disabled,
            !valid?T("InvalidPair"):refresh?"RR9_RefreshHelp".Translate().ToString():null) && !office.Answer(round,pilots,cars,false))
            Messages.Message(T("InvalidPair"),MessageTypeDefOf.RejectInput,false);
        if(RaceUI.Button(new(half+12,reply.y,half,30),T("DeclineEntry"),editable?RaceUI.Style.Default:RaceUI.Style.Disabled,null,RaceUI.Bad) && office.Answer(round,pilots,cars,true))shown=null;
        }finally{RaceUI.EndScroll(ref scroll);measured=y+4;}
    }
}
