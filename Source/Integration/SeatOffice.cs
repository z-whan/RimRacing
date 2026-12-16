using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

// A1 (Q14-Q18): buying and selling the FR seat. The purchase buys the entry only: the old team keeps its history,
// its drivers go to the FRA pool and no car changes hands. The annual entry then takes that seat.
public sealed partial class FraOffice
{
    internal string SeatTarget(){
        var season=Championships.GetValueOrDefault(Year)??Championships.Values.LastOrDefault();
        var last=Championships.Where(p=>p.Key<Year && p.Value.Final!=null).Select(p=>p.Value.Final).LastOrDefault();
        return EntryOffice.Target(season?.Teams??Rivals,last);
    }
    internal RivalTeam SeatTeam(string id)=>(Championships.GetValueOrDefault(Year)?.Teams??Rivals).FirstOrDefault(t=>t.Id==id);
    static Map SilverMap(int amount)=>Find.Maps.Where(m=>m.IsPlayerHome).OrderByDescending(m=>m==Find.CurrentMap).FirstOrDefault(m=>VenueSilver.Count(m)>=amount);
    internal string BuyBlocked(){
        if(!RacingCareer.Professional)return RacingCareer.Locked(CareerStage.Professional);
        if(Entries.Holds)return "RR_SeatAlreadyOwned".Translate();
        if(SilverMap(EntryOffice.SeatPrice)==null)return "RR_SeatNoSilver".Translate(EntryOffice.SeatPrice);
        return SeatTarget()==null?"RR_SeatNoTarget".Translate().ToString():null;
    }
    internal bool BuySeat(){
        if(BuyBlocked()!=null)return false;
        string target=SeatTarget();var map=SilverMap(EntryOffice.SeatPrice);
        bool immediate=RacePlaySettings.Current?.ImmediateSeat==true;
        if(!Entries.Buy(target,Year,Day,immediate) || !VenueSilver.Pay(map,EntryOffice.SeatPrice)){Entries.Seat=null;return false;}
        Book.Teams.Add(ColonyTeam.Id);
        RacingCareer.Current?.Advance(CareerStage.Team);
        var team=SeatTeam(target);
        Log.Message($"[RimRacing] Seat bought: {target} ({team?.Code}) in {Year}/{Day}, races from {Entries.Seat.Effective}.");
        Find.LetterStack.ReceiveLetter("RR_SeatBoughtTitle".Translate(),("RR_SeatBought"+(immediate?"Now":"Next")).Translate(team?.Name??target,Entries.Seat.Effective),LetterDefOf.PositiveEvent);
        return true;
    }
    internal bool SellSeat(){
        if(!Entries.Holds)return false;
        bool racing=Championships.GetValueOrDefault(Year)?.Admission!=null;
        foreach(var option in Market.For(Year+1).ToArray())Dismiss(option,true,option.Bill.Total);
        Entries.Sell(Year);
        var map=Find.Maps.Where(m=>m.IsPlayerHome).OrderByDescending(m=>m==Find.CurrentMap).FirstOrDefault();
        if(map!=null){
            var silver=new List<Thing>();int left=EntryOffice.SeatRefund;
            while(left>0){var t=ThingMaker.MakeThing(ThingDefOf.Silver);t.stackCount=Math.Min(left,ThingDefOf.Silver.stackLimit);left-=t.stackCount;silver.Add(t);}
            DropPodUtility.DropThingsNear(DropCellFinder.TradeDropSpot(map),map,silver,forbid:false);
        }
        Log.Message($"[RimRacing] Seat {Entries.Seat.Team} sold back to the FRA in {Year}/{Day}; racing this season: {racing}.");
        Find.LetterStack.ReceiveLetter("RR_SeatSoldTitle".Translate(),("RR_SeatSold"+(racing?"Season":"")).Translate(EntryOffice.SeatRefund),LetterDefOf.NeutralEvent);
        return true;
    }
    // Q17 B: file the regular pair for the purchase season and take the seat from the next unfrozen round.
    internal bool EnterNow(){
        var t=TeamRegistry.Current;
        var seats=Enumerable.Range(0,2).Select(i=>Nominate(t.Pilots[i],t.Vehicles[i])).ToArray();
        var season=Championships.GetValueOrDefault(Year);
        if(!Entries.EnterNow(Year,new(ColonyTeam.Id,t.Name,t.Code,seats),season,Book.Teams.Contains(ColonyTeam.Id)))return false;
        Log.Message($"[RimRacing] Entered season {Year} in seat {season.Admission.Replaced} from day {Day}.");
        TeamRegistry.Current.SetRivals(season.Teams);
        return true;
    }
    internal bool CanEnterNow(){
        var season=Championships.GetValueOrDefault(Year);
        return Entries.Owned(Year)!=null && season!=null && season.Final==null && season.Admission==null && !Entries.Applications.ContainsKey(Year);
    }
}
