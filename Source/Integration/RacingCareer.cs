using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

// Save-level story stage. Every racing entry point asks this component, never the world season:
// the FRA championship keeps running in the background whatever the colony has unlocked.
public sealed class RacingCareer : GameComponent
{
    // 1: story stages (C0). 2: FRA first contact (C1).
    internal const int Version=2;
    internal readonly CareerProgress Progress=new();
    int version;
    // X1: this save began in quick start mode. Pending until the seat, licences and cars are handed out.
    bool quick,quickPending;
    internal bool Quick=>quick;
    internal CareerStage? Migrated {get;private set;}
    public RacingCareer(Game game){}

    internal static RacingCareer Current=>Verse.Current.ProgramState==ProgramState.Playing?Verse.Current.Game?.GetComponent<RacingCareer>():null;
    internal static bool Unlocked(CareerStage stage)=>Current?.Progress.Unlocked(stage)==true;
    internal static bool Local=>Unlocked(CareerStage.Local);
    internal static bool Professional=>Unlocked(CareerStage.Professional);
    internal static bool Team=>Unlocked(CareerStage.Team);
    internal static string Locked(CareerStage stage)=>("RR_CareerNeeds"+stage).Translate();

    public override void StartedNewGame(){
        version=Version;
        if(RimRacingMod.Audio?.QuickStart==true)BeginQuickStart();
        GameplayGuide.Schedule(true);
        CheckResearch(false);
        RacingMainButton.ApplyVisibility();
    }
    public override void LoadedGame(){
        GameplayGuide.Schedule(false);
        if(version<Version){
            var stage=CareerProgress.Infer(RacingGarage.Researched(RacingGarage.BasicTech),RacingActivity(),Admission());
            Progress.Advance(stage,Find.TickManager.TicksGame);
            Migrated=stage;
            if(stage>CareerStage.Colony)Log.Message($"[RimRacing] Pre-story save opened at career stage {stage}.");
        }
        if(version<2)Progress.Contact=CareerProgress.InferContact(Progress.Stage);
        version=Version;
        CheckResearch(false);
        RacingMainButton.ApplyVisibility();
    }
    public override void GameComponentTick(){
        if(Find.TickManager.TicksGame%250!=0)return;
        if(quickPending)FinishQuickStart();
        CheckResearch(true);
        if(Progress.Contact==FraContact.None && FraWelcome.Console(null) is {} console && Progress.Invite())FraWelcome.Invite(console);
    }
    void CheckResearch(bool notify){
        if(Progress.Stage<CareerStage.Local && RacingGarage.Researched(RacingGarage.BasicTech))Advance(CareerStage.Local,notify);
    }
    internal bool Advance(CareerStage stage,bool notify=true){
        if(!Progress.Advance(stage,Find.TickManager.TicksGame))return false;
        RacingMainButton.ApplyVisibility();
        if(notify)Messages.Message(("RR_CareerOpened"+stage).Translate(),MessageTypeDefOf.PositiveEvent,false);
        return true;
    }
    // C3: the FRA notices the colony after its first qualifying local race. Called once a weekend is archived.
    internal bool CheckSecondContact(RaceWeekend w){
        if(w==null || Progress.Stage>=CareerStage.Professional)return false;
        var rows=Classification.Capture(w,null,0).Where(r=>r.TeamId==ColonyTeam.Id).ToArray();
        if(!CareerProgress.SecondContact(w.Data.Meeting,w.Data.Phase==WeekendPhase.Complete && w.Data.RaceSession,w.Data.Seats.Length,
            rows.Select(r=>r.Status),out bool finished))return false;
        var lead=rows.Where(r=>r.Status!=EntryStatus.DNS).OrderBy(r=>r.Status is EntryStatus.Finished or EntryStatus.Lapped?0:1).ThenBy(r=>r.Rank??int.MaxValue).First();
        string meeting=("RR_Meeting"+w.Data.Meeting).Translate();
        if(!SecondContact(("RR_SecondContact"+(finished?"Finished":"Retired")).Translate(DriverText.Show(lead)??"",meeting,lead.Rank??0)))return false;
        Log.Message($"[RimRacing] Second contact after a {w.Data.Meeting} race ({w.Data.Seats.Length} cars, colony {(finished?"finished":"retired")}).");
        return true;
    }
    // The second-contact letters and the professional stage; also the E1 developer trigger with its own opening line.
    internal bool SecondContact(string opening){
        if(Progress.Stage>=CareerStage.Professional || !Advance(CareerStage.Professional,false))return false;
        Find.LetterStack.ReceiveLetter("RR_SecondContactTitle".Translate(),
            opening+"\n\n"+
            "RR_SecondContactLicence".Translate(RacePlaySettings.Finishes,(RacePlaySettings.Metres/1000d).ToString("0.#")),LetterDefOf.PositiveEvent);
        var office=FraOffice.Current;string team=office.SeatTeam(office.SeatTarget())?.Name;
        Find.LetterStack.ReceiveLetter("RR_SeatOfferTitle".Translate(),
            (team==null?"RR_SeatOfferAny":"RR_SeatOffer").Translate(EntryOffice.SeatPrice,team??""),LetterDefOf.NeutralEvent);
        return true;
    }
    // X1: everything open, all race engineering researched, the FRA already met, and a compact FR calendar.
    void BeginQuickStart(){
        quick=quickPending=true;
        Progress.OpenAll();
        Progress.Advance(CareerStage.Team,Find.TickManager.TicksGame);
        Progress.Contact=FraContact.Accepted;
        foreach(var project in DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p=>p.tab?.defName=="RR_Engineering" && !p.IsFinished))
            Find.ResearchManager.FinishProject(project,doCompletionDialog:false,doCompletionLetter:false);
        var book=FraOffice.Current.Book;
        book.Compact=CompactCalendar.Plan(FraOffice.Year,FraOffice.Day);
        // A calendar published before this point would still use the normal spacing.
        foreach(int year in book.Seasons.Keys.Where(y=>y>=book.Compact.Year).ToArray())book.Seasons.Remove(year);
        Log.Message($"[RimRacing] Quick start: compact FR calendar from {book.Compact.Year} day {book.Compact.FirstDay}, every {book.Compact.Spacing} days.");
    }
    // The seat comes from the FRA roster, which other components finish setting up after the new game starts.
    void FinishQuickStart(){
        var map=Find.AnyPlayerHomeMap;var office=FraOffice.Current;string target=office.SeatTarget();
        if(map==null || target==null)return;
        quickPending=false;
        if(office.Entries.Buy(target,FraOffice.Year,FraOffice.Day,true))office.Entries.Seat=office.Entries.Seat with {Price=0};
        office.Book.Teams.Add(ColonyTeam.Id);
        // The original quick-start licence gift remains on file. Age still gates listings and entry.
        foreach(var p in map.mapPawns.FreeColonistsSpawned)
            office.Book.Apply(ColonyDrivers.Key(p),0,0,true,FraOffice.Year,FraOffice.Day,0,0);
        var gift=FraWelcome.Gift();gift.AddRange(FraWelcome.Gift());
        var spot=DropCellFinder.TradeDropSpot(map);
        DropPodUtility.DropThingsNear(spot,map,gift,forbid:false);
        int? first=office.Book.Compact?.Day(FraOffice.Year,0);
        string team=office.SeatTeam(target)?.Name??target;
        Log.Message($"[RimRacing] Quick start: seat {target} for {FraOffice.Year}, {office.Book.Licences.Count} licences, two cars dropped.");
        Find.LetterStack.ReceiveLetter("RR_QuickStartTitle".Translate(),"RR_QuickStart".Translate(team,first is int d?FraWindow.DayLabel(d):FraWindow.DayLabel(CompactCalendar.LaterFirstDay)+" ("+(FraOffice.Year+1)+")"),
            LetterDefOf.PositiveEvent,new LookTargets(spot,map));
    }
    internal bool OpenAll(){
        if(!Progress.OpenAll())return false;
        RacingMainButton.ApplyVisibility();
        return true;
    }

    static bool RacingActivity(){
        var office=FraOffice.Current;var book=office.Book;
        if(Verse.Current.Game.GetComponent<RaceArchive>().EventCount>0 || book.Licences.Count>0 || book.Circuits.Count>0 ||
            book.Teams.Contains(ColonyTeam.Id))return true;
        return Find.Maps.Any(m=>m.listerBuildings.allBuildingsColonist.Any(b=>b is GarageCar or StartGate or RacingGarage));
    }
    static bool Admission(){
        var office=FraOffice.Current;
        return office.Championships.Values.Any(s=>s.Admission!=null) || office.Entries.Applications.Count>0;
    }

    public override void ExposeData(){
        var stage=Progress.Stage;bool open=Progress.AllOpen;var reached=Progress.Reached;var contact=Progress.Contact;
        Scribe_Values.Look(ref version,"rrCareerVersion");
        Scribe_Values.Look(ref stage,"rrCareerStage");
        Scribe_Values.Look(ref open,"rrCareerAllOpen");
        Scribe_Collections.Look(ref reached,"rrCareerReached",LookMode.Value,LookMode.Value);
        Scribe_Values.Look(ref contact,"rrCareerContact");
        Scribe_Values.Look(ref quick,"rrQuickStart");
        Scribe_Values.Look(ref quickPending,"rrQuickStartPending");
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            Progress.Stage=stage<CareerStage.Colony || stage>CareerStage.Team?CareerStage.Colony:stage;
            Progress.AllOpen=open;Progress.Reached=reached??new();
            Progress.Contact=contact<FraContact.None || contact>FraContact.Accepted?FraContact.None:contact;
        }
    }

    [DebugAction("RimRacing","推进生涯阶段 / Advance career stage",allowedGameStates=AllowedGameStates.Playing)]
    static void DebugAdvance(){
        var career=Current;
        if(career?.Progress.Next is {} next)career.Advance(next);
        else Messages.Message("RR_CareerFinal".Translate(),MessageTypeDefOf.RejectInput,false);
    }
    [DebugAction("RimRacing","指定车手能力升至 100 / Driver abilities to 100",actionType=DebugActionType.ToolMapForPawns,allowedGameStates=AllowedGameStates.PlayingOnMap)]
    static void DebugMaximise(Pawn pawn){
        if(pawn?.RaceProps.Humanlike!=true || !ColonyDrivers.OfAge(pawn))return;
        Verse.Current.Game.GetComponent<ColonyDrivers>().Maximise(pawn);
        Messages.Message("RR_CareerAbilitiesMax".Translate(pawn.LabelShortCap),pawn,MessageTypeDefOf.TaskCompletion,false);
    }
    [DebugAction("RimRacing","全部殖民者车手能力升至 100 / All colonists driver abilities to 100",allowedGameStates=AllowedGameStates.PlayingOnMap)]
    static void DebugMaximiseColonists(){
        var drivers=Verse.Current.Game.GetComponent<ColonyDrivers>();
        foreach(var pawn in PawnsFinder.AllMaps_FreeColonists)drivers.Maximise(pawn);
    }
}

// The basic garage needs no research, only the local racing stage. God mode keeps vanilla's build-anything rule.
[StaticConstructorOnStartup]
internal static class CareerBuildGate
{
    internal const string BasicGarage="RR_BasicGarage";
    static CareerBuildGate(){
        var harmony=new Harmony("deltag.rimracing.career");
        harmony.Patch(AccessTools.PropertyGetter(typeof(Designator_Build),nameof(Designator_Build.Visible)),
            postfix:new HarmonyMethod(typeof(CareerBuildGate),nameof(Visible)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(ArchitectCategoryTab),nameof(ArchitectCategoryTab.Visible)),
            postfix:new HarmonyMethod(typeof(CareerBuildGate),nameof(CategoryVisible)));
    }
    // Before local racing the RimRacing architect tab would be empty; hide it like any other locked entry.
    static void CategoryVisible(ArchitectCategoryTab __instance,ref bool __result){
        if(__result && !DebugSettings.godMode && __instance.def?.defName=="RimRacing" && !RacingCareer.Local)__result=false;
    }
    static void Visible(Designator_Build __instance,ref bool __result){
        if(__result && !DebugSettings.godMode && __instance.PlacingDef?.defName==BasicGarage && !RacingCareer.Local)__result=false;
    }
}
