using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimRacing.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

// FRA first contact: a powered comms console is enough to receive the call. Accepting opens local
// racing and drops a packed Sprint with three service kits; declining leaves the offer at the console.
internal static class FraWelcome
{
    internal const string GiftCar="RR_SprintCar";
    internal const int GiftKits=3;
    static CareerProgress Progress=>RacingCareer.Current?.Progress;

    // A usable player comms console, preferring the given map.
    internal static Building_CommsConsole Console(Map prefer)=>
        Find.Maps.OrderByDescending(m=>m==prefer).Where(m=>m.IsPlayerHome)
        .SelectMany(m=>m.listerBuildings.AllBuildingsColonistOfClass<Building_CommsConsole>())
        .FirstOrDefault(c=>c.Faction==Faction.OfPlayer && c.CanUseCommsNow);

    internal static string Greeting=>("RR_FraGreeting"+(RacingGarage.Researched(RacingGarage.BasicTech)?"Researched":"Fresh")).Translate();

    internal static void Invite(Building_CommsConsole console){
        var letter=(FraInvitationLetter)LetterMaker.MakeLetter("RR_FraInviteTitle".Translate(),Greeting,DefDatabase<LetterDef>.GetNamed("RR_FraInvitation"),console==null?LookTargets.Invalid:new LookTargets(console));
        Find.LetterStack.ReceiveLetter(letter);
    }

    internal static bool Decline(){
        if(Progress?.Decline()!=true)return false;
        Messages.Message("RR_FraContactDeclined".Translate(),MessageTypeDefOf.NeutralEvent,false);
        return true;
    }

    internal static bool Accept(Map map){
        var career=RacingCareer.Current;
        if(career==null || !career.Progress.MayAccept)return false;
        map=Console(map)?.Map??map??Find.AnyPlayerHomeMap;
        if(map==null)return false;
        bool local=career.Progress.Stage>=CareerStage.Local;
        career.Progress.Accept(Find.TickManager.TicksGame);
        RacingMainButton.ApplyVisibility();
        foreach(var letter in Find.LetterStack.LettersListForReading.OfType<FraInvitationLetter>().ToArray())Find.LetterStack.RemoveLetter(letter);
        var spot=DropCellFinder.TradeDropSpot(map);
        DropPodUtility.DropThingsNear(spot,map,Gift(),forbid:false);
        Find.LetterStack.ReceiveLetter("RR_FraGiftTitle".Translate(),("RR_FraGift"+(local?"":"Local")).Translate(),LetterDefOf.PositiveEvent,new LookTargets(spot,map));
        return true;
    }

    internal static List<Thing> Gift(){
        var car=ThingMaker.MakeThing(ThingDef.Named(GiftCar));
        car.SetFactionDirect(Faction.OfPlayer);
        var kits=ThingMaker.MakeThing(GarageCar.ServiceKit);kits.stackCount=GiftKits;
        return new List<Thing>{car.MakeMinified(),kits};
    }

    internal static Window Dialog(){
        var root=new DiaNode(Greeting);
        root.options.Add(new DiaOption("RR_FraAccept".Translate()){action=()=>Accept(Find.CurrentMap),resolveTree=true});
        root.options.Add(new DiaOption("RR_FraNotNow".Translate()){resolveTree=true});
        return new Dialog_NodeTree(root,true,false,"RR_FraInviteTitle".Translate());
    }
}

public sealed class FraInvitationLetter : ChoiceLetter
{
    public override bool CanDismissWithRightClick=>false;
    public override IEnumerable<DiaOption> Choices{
        get{
            if(ArchivedOnly){yield return Option_Close;yield break;}
            yield return new DiaOption("RR_FraAccept".Translate()){action=()=>FraWelcome.Accept(lookTargets?.PrimaryTarget.Map),resolveTree=true};
            yield return Option_Postpone;
            yield return new DiaOption("RR_FraDecline".Translate()){action=()=>{FraWelcome.Decline();Find.LetterStack.RemoveLetter(this);},resolveTree=true};
        }
    }
}

// Walk to the console, then take the call, like vanilla faction comms.
public sealed class ContactFraJob : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed)=>pawn.Reserve(job.targetA,job,1,-1,null,errorOnFailed);
    protected override IEnumerable<Toil> MakeNewToils(){
        this.FailOnDespawnedOrNull(TargetIndex.A);
        yield return Toils_Goto.GotoThing(TargetIndex.A,PathEndMode.InteractionCell).FailOn(()=>!((Building_CommsConsole)job.targetA.Thing).CanUseCommsNow);
        var call=ToilMaker.MakeToil("ContactFra");
        call.initAction=()=>{
            if(RacingCareer.Current?.Progress.MayAccept==true)Find.WindowStack.Add(FraWelcome.Dialog());
        };
        yield return call;
    }
}

[StaticConstructorOnStartup]
internal static class FraCommsOption
{
    static FraCommsOption(){
        new Harmony("deltag.rimracing.fracontact").Patch(AccessTools.Method(typeof(Building_CommsConsole),nameof(Building_CommsConsole.GetFloatMenuOptions)),
            postfix:new HarmonyMethod(typeof(FraCommsOption),nameof(After)));
    }
    internal static FloatMenuOption Option(Building_CommsConsole console,Pawn pawn){
        if(RacingCareer.Current?.Progress.MayAccept!=true || !console.CanUseCommsNow || console.Faction!=Faction.OfPlayer)return null;
        if(pawn.WorkTagIsDisabled(WorkTags.Social) || !pawn.CanReach(console,PathEndMode.InteractionCell,Danger.Some))return null;
        return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("RR_FraContact".Translate(),()=>
            pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RR_ContactFra"),console),JobTag.Misc)),pawn,console);
    }
    static IEnumerable<FloatMenuOption> After(IEnumerable<FloatMenuOption> values,Building_CommsConsole __instance,Pawn __0){
        foreach(var v in values)yield return v;
        if(Option(__instance,__0) is {} option)yield return option;
    }
}
