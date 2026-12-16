using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

// Club and Open meets against the local driver pool, at home or at a local venue.
public sealed partial class RaceManager
{
    // Home: always two colony seats, a null car is a loan. Away: one seat per nominated car, no loans.
    internal void PrepareLocal(StartGate gate,LocalMeetPlan plan,int count,int laps,GarageCar[] nominated,bool away,string eventId=null){
        if(!MayStart(gate))return;
        gate.Refresh();
        if(gate.Traffic==null || count<2 || count>gate.Traffic.Slots.Count)return;
        nominated??=Array.Empty<GarageCar>();
        if(nominated.Length>2 || nominated.Length>count || nominated.Where(c=>c!=null).Distinct().Count()!=nominated.Count(c=>c!=null))return;
        if(away?nominated.Any(c=>!LocalCarReady(c)):nominated.Any(c=>c!=null && (!c.Spawned || c.Map!=map || c.Faction!=Faction.OfPlayer || !OnBay(c))))return;
        var bases=DefDatabase<RacingCarDef>.AllDefsListForReading.OrderBy(d=>d.defName,StringComparer.Ordinal).Select(d=>d.Spec).ToArray();
        var sprint=DefDatabase<RacingCarDef>.GetNamed("RR_A").Spec;
        var registry=TeamRegistry.Current;
        var colony=nominated.Select((car,i)=>new LocalEntry(new WeekendSeat{
            TeamId=ColonyTeam.Id,TeamName=registry.Name,TeamCode=registry.Code,TeamColor=registry.Color,
            Driver=DriverProfile.ForSeat(i),DriverLabel=RaceUI.T("LoanDriver")+" "+(i+1),
            VehicleId=car?.VehicleId,PaintIndex=car?.PaintIndex??0},car?.EntrySpec??sprint)).ToArray();
        var circuit=LocalCircuit.Current;
        if(circuit==null)return;
        var weekend=LocalRacing.Build(gate.Traffic,plan,count,laps,circuit.Pool,registry.Rivals(bases),bases,colony,eventId??Guid.NewGuid().ToString("N"));
        weekend.Data.Promotion=plan.Promotion;weekend.Data.Advertised=plan.Advertised;
        if(trialGate!=null)Cancel(trialGate);
        StopPack();packGate=gate;Weekend=weekend;FreezeCourse(gate);BindOdometers();teamGrid=true;Array.Clear(liveries);
    }

    // A car entered at a venue stays parked on its home bay and must not be busy there.
    internal static bool LocalCarReady(GarageCar car)=>car is {Spawned:true} && car.Faction==Faction.OfPlayer && car.Map.IsPlayerHome && !car.Locked && OnBay(car);
    // R2: every official event (FR GP, Club, Open) races a car standing on its own garage bay.
    internal static bool OnBay(GarageCar car)=>car is {Spawned:true} && RacingGarage.Home(car) is {} bay && bay.Map==car.Map && bay.Anchor==car.Position;

    // Cars racing at a venue are owned by home maps.
    IEnumerable<GarageCar> OdometerSource()=>map.Parent is LocalMeetSite
        ?Find.Maps.Where(m=>m.IsPlayerHome).SelectMany(m=>m.GetComponent<RaceManager>().Entries())
        :Entries();



    // Prize money for colony podiums. Away meets always pay at the venue; at home only the
    // first qualifying Open can pay podiums. Each tier has a single annual host bonus.
    void SettleLocal(){
        var w=Weekend;
        if(w?.Data.Phase!=WeekendPhase.Complete || w.Data.Meeting is not (MeetingType.Club or MeetingType.Open) || packGate==null)return;
        var site=map.Parent as LocalMeetSite;
        if(site==null && !w.Data.Seats.Any(s=>s.TeamId?.StartsWith("rr-local-club-",StringComparison.Ordinal)==true))return;
        if(site!=null){if(site.Settled)return;site.Settled=true;}
        int cars=w.Data.Seats.Length;
        var rows=Classification.Capture(w,null,0).Where(r=>r.TeamId==ColonyTeam.Id).ToArray();
        int total=rows.Sum(r=>LocalRacing.Prize(w.Data.Meeting,r.Rank,r.Status is EntryStatus.Finished or EntryStatus.Lapped));
        if(site==null){
            total=LocalCircuit.Current?.Schedule.HomePayment(FraOffice.Year,w.Data.Meeting,w.Data.Promotion,cars,total,w.Data.Advertised)??0;
            if(total<=0)return;
            DropPodUtility.DropThingsNear(packGate.Position,map,Silver(total),forbid:false);
            Find.LetterStack.ReceiveLetter("RR_LocalPrizeTitle".Translate(),(w.Data.Advertised || w.Data.Promotion>0?"RR9_HomeAward":"RR_LocalHomePrize").Translate(total),LetterDefOf.PositiveEvent,new TargetInfo(packGate.Position,map));
            return;
        }
        if(total<=0)return;
        foreach(var silver in Silver(total))GenPlace.TryPlaceThing(silver,packGate.Position,map,ThingPlaceMode.Near);
        Messages.Message("RR_LocalPrize".Translate(total),new TargetInfo(packGate.Position,map),MessageTypeDefOf.PositiveEvent,false);
    }
    static IEnumerable<Thing> Silver(int amount){
        while(amount>0){
            var t=ThingMaker.MakeThing(ThingDefOf.Silver);t.stackCount=Math.Min(amount,ThingDefOf.Silver.stackLimit);
            amount-=t.stackCount;yield return t;
        }
    }
}

// Silver the player carries at a venue: in colonist and pack animal inventories, or lying unforbidden on the map.
internal static class VenueSilver
{
    static IEnumerable<Thing> Held(Map map)=>map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)
        .SelectMany(p=>p.inventory?.innerContainer.Where(t=>t.def==ThingDefOf.Silver)??Enumerable.Empty<Thing>())
        .Concat(map.listerThings.ThingsOfDef(ThingDefOf.Silver).Where(t=>t.Spawned && !t.IsForbidden(Faction.OfPlayer)));
    internal static int Count(Map map)=>Held(map).Sum(t=>t.stackCount);
    internal static bool Pay(Map map,int amount){
        if(amount<=0)return true;
        if(Count(map)<amount)return false;
        foreach(var t in Held(map).ToArray()){
            int take=Math.Min(amount,t.stackCount);
            t.SplitOff(take).Destroy();amount-=take;
            if(amount==0)break;
        }
        return true;
    }
}
