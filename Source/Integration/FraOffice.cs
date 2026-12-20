using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed partial class FraOffice : GameComponent {
    public FraOffice(Game game){}
    internal Authority Book=new();
    internal static FraOffice Current=>Verse.Current.Game.GetComponent<FraOffice>();
    internal static int Year=>GenDate.Year(Find.TickManager.TicksAbs,0);
    internal static int Day=>GenDate.DayOfYear(Find.TickManager.TicksAbs,0)+1;
    double[] templateLengths;
    public override void FinalizeInit(){
        base.FinalizeInit();
        // Registry and championship are serialized independently.
        var models=FactionSeats.Models;
        SeasonUpgrade.LockAcquisition(TeamRegistry.Current.Known);
        SeasonUpgrade.AlignWings(TeamRegistry.Current.Known,models);
        foreach(var (year,season) in Championships)
            if(year>=Year && season.Final==null){
                SeasonUpgrade.LockAcquisition(season.Teams);
                SeasonUpgrade.AlignWings(season.Teams,models);
            }
        Book.MigrateMapSlots(c=>{
            if(Book.Seasons.Any(s=>s.Value.Any(r=>r.Home && r.Venue==c.Id && Unfinished(s.Key,r.Id))))return 3;
            if(!CanRelease(c.Id))return 2;
            return Find.Maps.FirstOrDefault(m=>m.uniqueID==c.Map)?.listerBuildings.allBuildingsColonist
                .OfType<StartGate>().Any(g=>g.FraId==c.Id)==true?1:0;
        });
        BeginTemplatePlanning();
        if(Entries.MigrateSeat(Championships,Year,Day))
            Log.Message($"[RimRacing] Save from before seat purchases: FR seat {Entries.Seat.Team??"(chosen at the next allocation)"} counts as bought.");
    }
    void BeginTemplatePlanning(){
        if(templateLengths!=null || planning!=null)return;
        planning=Task.Run(PlanTemplates);
    }
    // Publish on the game thread even when a calendar is open and time is paused.
    public override void GameComponentUpdate(){
        if(planning?.IsCompleted!=true)return;
        try{templateLengths=planning.GetAwaiter().GetResult();}
        catch(Exception ex){Log.Warning("[RimRacing] FRA template planning failed; retry on reload: "+ex);}
        finally{planning=null;}
    }
    internal CalendarRound[] Calendar(int year){
        if(Book.Seasons.TryGetValue(year,out var frozen))return frozen;
        if(templateLengths==null)return Array.Empty<CalendarRound>();
        var rules=FormulaStandard.Current;
        return Book.OfficialSeason(year,templateLengths.Select(length=>FormulaStandard.Laps(length,rules)).ToArray(),rules);
    }
    internal bool AwardFinale(int year,RegisteredCircuit circuit){
        if(circuit==null || Calendar(year+1).Length==0)return false;
        var gate=Find.Maps.FirstOrDefault(m=>m.uniqueID==circuit.Map)?.listerBuildings.allBuildingsColonist
            .OfType<StartGate>().FirstOrDefault(g=>g.FraId==circuit.Id && g.CurrentRegistration);
        return gate?.Track!=null && Book.Award(year,circuit,default,gate.Track.Length);
    }
    bool Unfinished(int year,string id)=>Championships.TryGetValue(year,out var s) && s.OnSite.GetValueOrDefault(id) && !Settled(year,id);
    bool Settled(int year,string id)=>Championships.TryGetValue(year,out var s) && (s.Decisions.ContainsKey(id) || s.Final!=null);
    internal bool CanRelease(string id)=>Book.CanUnregister(id,Year,Day,Unfinished,Settled);
    internal bool Release(string id){
        if(!Book.Unregister(id,Year,Day,Unfinished,Settled))return false;
        Sport.Track(id).Certified=false;
        return true;
    }
    internal string PlanningLabel=>(planning==null?"RR_TemplateUnavailable":"RR_TemplatePending").Translate();
    internal RivalTeam[] Rivals=>TeamRegistry.Current.Rivals(new[]{"RR_A","RR_B","RR_C"}.Select(k=>DefDatabase<RacingCarDef>.GetNamed(k).Spec).ToArray());
    readonly System.Collections.Generic.Dictionary<string,(int revision,int finishes)> counts=new();
    internal (int classified,long metres,bool fit) Check(Pawn p){
        if(!ColonyDrivers.OfAge(p))return (0,0,false);
        var driver=Verse.Current.Game.GetComponent<ColonyDrivers>();
        var archive=Verse.Current.Game.GetComponent<RaceArchive>();var key=ColonyDrivers.Key(p);
        if(!counts.TryGetValue(key,out var cached) || cached.revision!=archive.EventCount){
            int count=archive.History(key).Where(r=>r.Rank.HasValue && r.Meeting is MeetingType.Open or MeetingType.Club && r.Status is EntryStatus.Finished or EntryStatus.Lapped).Select(r=>r.EventId).Distinct().Count();
            counts[key]=cached=(archive.EventCount,count);
        }
        return(cached.finishes,driver.RaceMetres(p),ColonyDrivers.Fit(p) && p.Spawned && p.Map.GetComponent<RaceManager>().Eligible(p));
    }
    public override void GameComponentTick(){
        if(upgradePending){
            if(templateLengths==null && planning!=null)return;
            UpgradeCalendars();
        }
        if(Find.TickManager.TicksGame%600==0)PublishVenue();
        if(Find.TickManager.TicksGame%250==125)ScheduleShuttles();
        if(Find.TickManager.TicksGame%120==0)HostNotices();
        if(Find.TickManager.TicksGame%600==75)SportTick();
        WorldTick();
        if(Find.TickManager.TicksGame%2500==1250)CheckOwners();
        if(Find.TickManager.TicksGame%2500==1875 && Championships.Count>0)CheckProfessionals(Find.TickManager.TicksGame%60000==1875);
        if(Find.TickManager.TicksGame%120==0 && Entries.Applications.Count>0)InviteToday();
    }
    public override void ExposeData(){
        ExposeWorld();ExposeSport();
        string data=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(Book):null;
        Scribe_Values.Look(ref data,"rrAuthority");
        if(Scribe.mode==LoadSaveMode.LoadingVars)Book=data==null?new():JsonSerializer.Deserialize<Authority>(data);
    }
}
public partial class StartGate {
    internal bool FraTimingReady=>Track!=null && Error==null && !legacyTiming;
    internal string FraVersion {get;private set;}
    string registeredCircuitId;
    internal string FraId=>registeredCircuitId??$"circuit-{Map.uniqueID}-{thingIDNumber}";
    internal RegisteredCircuit Registration()=>FraOffice.Current.Book.Circuits.GetValueOrDefault(FraId);
    // SpawnSetup invalidates the runtime geometry cache on load. Real edits also set
    // needsVerification, which only an explicit survey can clear.
    internal void RestoreRegistration(){
        if(registered && dirty && !needsVerification && Registration()!=null)Refresh();
    }
    internal bool CurrentRegistration=>GradeOne && !Dirty && FraVersion!=null && Registration()?.Version==FraVersion;
    internal bool GradeOne {get;private set;}
    internal void UpdateFraVersion(){
        GradeOne=!legacyTiming && FormulaStandard.GradeOne(Traffic);
        FraVersion=null;
        if(Error!=null || Track==null || Traffic.Slots.Count<20 || Traffic.Pit==null || legacyTiming)return;
        long hash=17;
        foreach(var cell in pavement.OrderBy(c=>c.X).ThenBy(c=>c.Z))hash=unchecked(hash*31+cell.X*65537L+cell.Z);
        var markers=Map.listerBuildings.allBuildingsColonist.Where(b=>b==this || (b is FinishStripe || HostGeometry.PitMarker(b)) && OwnsFacility(b)).OrderBy(b=>b.Position.x).ThenBy(b=>b.Position.z).ToArray();
        string Version(int stripeRotation){
            long signature=hash;
            foreach(var b in markers){
                foreach(char ch in b.def.defName)signature=unchecked(signature*31+ch);
                int rotation=b is FinishStripe?stripeRotation:b.Rotation.AsInt;
                signature=unchecked(signature*31+b.Position.x*65537L+b.Position.z*4L+rotation);
            }
            return LayoutKey+"-"+signature.ToString("X")+(Reference==null?"":"-"+Reference.Id+"-"+Reference.Revision);
        }
        FraVersion=Version(0);
        // Older certificates included the stripe's cosmetic rotation.
        var prior=Registration()??FraOffice.Current.Book.FormerCertificates.GetValueOrDefault(FraId);
        if(prior!=null && prior.Version!=FraVersion &&
            Enumerable.Range(1,3).Any(rot=>Version(rot)==prior.Version))FraVersion=prior.Version;
    }
    internal void AnalyseFra()=>CircuitDesk.Open(this,CircuitDesk.Page.Analysis);
}

internal sealed partial class FraWindow : PitWallWindow {
    StartGate gate;
    readonly FraOffice office=FraOffice.Current;
    readonly RivalTeam[] rivals;
    string name;
    int year,tab;
    Vector2 scroll;

    internal static string T(string key)=>("RR_Fra"+key).Translate();
    internal FraWindow(StartGate gate=null,bool teamPage=false){
        tab=teamPage?1:gate!=null?2:3;
        this.gate=gate;year=FraOffice.Year;rivals=office.Rivals;
        foreach(var t in rivals)office.Book.Teams.Add(t.Id);
        name=gate?.Registration()?.Name??gate?.CircuitName??Find.CurrentMap?.Parent.LabelCap.ToString()??"";
        draggable=true;forcePause=false;absorbInputAroundWindow=false;preventCameraMotion=false;closeOnClickedOutside=false;
    }
    public override Vector2 InitialSize=>new(Math.Min(920,UI.screenWidth-16),Math.Min(660,UI.screenHeight-32));
    internal void Register(){
        gate.Refresh();
        if(gate.FraVersion==null || string.IsNullOrWhiteSpace(name))return;
        if(!gate.GradeOne){Messages.Message("RR_GradeRequirements".Translate(),MessageTypeDefOf.RejectInput,false);return;}
        if(gate.Dirty || !gate.Map.IsPlayerHome || !office.Book.SlotAvailable(gate.Map.uniqueID,gate.FraId))return;
        office.Book.Register(new(gate.FraId,gate.Map.uniqueID,name.Trim(),gate.FraVersion,FormulaStandard.Laps(gate.Track.Length)),FraOffice.Year,FraOffice.Day,
                (y,id)=>office.Championships.TryGetValue(y,out var season) && (season.OnSite.ContainsKey(id) || season.Decisions.ContainsKey(id)),gate.Track.Length);
        if(gate.CurrentRegistration)office.Sport.Track(gate.FraId).Certified=true;
    }
    internal void OpenEntry()=>Find.WindowStack.Add(new ChampionshipDesk());
    internal void Calendar(){tab=3;scroll=default;}
}
