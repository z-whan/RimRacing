using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

public sealed partial class FraOffice {
    internal DriverMarket Market=>Sport.Market;
    internal ChampionshipSeason CurrentSeason=>Championships.GetValueOrDefault(Year);
    internal static string DriverName(MarketDriver d)=>d?.Id==DriverMarket.Legend?"RR9_Legend".Translate().ToString():d==null?null:DriverText.Show(d.Pilot);
    internal MarketDriver Contract(int token,int year)=>Market.Resolve(token,year);
    internal int RoundsLeft=>Calendar(Year).Count(r=>CurrentSeason!=null && r.Day>=Day &&
        !CurrentSeason.Decisions.ContainsKey(r.Id) && !CurrentSeason.OnSite.ContainsKey(r.Id) && Round?.Id!=r.Id);
    internal MarketDriver[] CandidatesForHire(){
        var season=CurrentSeason;
        if(season==null || season.Final!=null)return [];
        var points=season.Table(Verse.Current.Game.GetComponent<RaceArchive>().History().ToArray(),false).ToDictionary(s=>s.Id,s=>s.Points);
        return Market.List(season,Find.World.info.Seed,points,Year).Where(d=>!Evolution.Drivers.TryGetValue(d.Id,out var p) ||
            p.Died==null && p.Departed==null && p.Retired==null && PawnOf(p)?.Dead!=true).OrderByDescending(d=>CompetitionTeams.Score(d.Pilot.Talent)).ToArray();
    }
    internal bool CanSign(MarketDriver d,bool immediate){
        if(!Entries.Holds || CurrentSeason==null || !Market.Available(d.Id,immediate?Year:Year+1))return false;
        if(immediate && (Entries.Owned(Year)==null || RoundsLeft==0 || Round!=null))return false;
        return true;
    }
    internal bool Sign(int id,bool immediate,ContractQuote seen){
        var d=CandidatesForHire().FirstOrDefault(c=>c.Id==id);
        if(d==null || !CanSign(d,immediate))return false;
        var map=SilverMap(seen.Total);
        if(map==null)return false;
        if(Market.Sign(d,Year,immediate,CurrentSeason,seen,cost=>VenueSilver.Pay(map,cost))==null)return false;
        Evolution.Drivers.TryAdd(id,new Professional(d.Pilot.Name,d.Pilot.Talent,id==DriverMarket.Legend?1981:Year-26,44){Fixed=d.Pilot.Talent});
        TeamRegistry.Current.SetRivals(CurrentSeason.Teams);
        return true;
    }
    internal bool LockedContract(DriverContract deal){
        if(deal.Year>Year)return false;
        if(Round!=null)return true;
        // A confirmed trip has an immutable manifest after boarding starts.
        foreach(var r in Calendar(Year)){
            if(CurrentSeason?.Decisions.ContainsKey(r.Id)==true)continue;
            if(Entries.Invitations.GetValueOrDefault(r.Id) is not {} inv || inv.Seats?.Any(s=>s?.Driver==deal.Driver.Key)!=true)continue;
            if(inv.Arrived.Length>0 || inv.Closed || GetVenue(r,false)?.Flight is FlightPhase.HomeApproach or FlightPhase.Outbound or FlightPhase.Parked or FlightPhase.Boarding)return true;
        }
        return false;
    }
    internal bool Dismiss(DriverContract deal,bool now,int expected,bool involuntary=false){
        if(now && LockedContract(deal))return false;
        int left=RoundsLeft,n=Calendar(Year).Length;
        bool cancelsNext=deal.Year>Year || Market.Protected(deal.Driver.Id,Year+1);
        if(expected!=Market.Credit(deal,Year,now,left,n,involuntary))return false;
        if(!Market.Release(deal,Year,now,left,n,CurrentSeason,out int credit,involuntary))return false;
        if(deal.Released || cancelsNext){
            Sport.PendingSilver+=credit;
            int token=deal.Driver.Token;
            if(deal.Year==Year && deal.Released){
                foreach(var r in Calendar(Year)){
                    if(CurrentSeason.Decisions.ContainsKey(r.Id) || Entries.Invitations.GetValueOrDefault(r.Id) is not {Closed:false,Seats:not null} invitation)continue;
                    if(invitation.Seats.Any(s=>s?.Pawn==token))invitation.Respond(invitation.Seats.Select(s=>s?.Pawn==token?null:s).ToArray());
                }
            }
            if(cancelsNext && Entries.Applications.GetValueOrDefault(Year+1)?.Regulars.Any(s=>s?.Pawn==token)==true){
                Entries.Applications.Remove(Year+1);
                Messages.Message("RR9_Reapply".Translate(Year+1),MessageTypeDefOf.CautionInput,false);
            }
            TeamRegistry.Current.SetRivals(CurrentSeason.Teams);
            ClearExpiredPilots();
            Deliver();
        }
        return true;
    }
    void ClearExpiredPilots(){
        var roster=TeamRegistry.Current;
        for(int i=0;i<2;i++)if(roster.Pilots[i]<-1 && Contract(roster.Pilots[i],Year)==null && Contract(roster.Pilots[i],Year+1)==null)
            roster.Pilots[i]=-1;
    }
    void Deliver(){
        if(Sport.PendingSilver<=0 || Find.AnyPlayerHomeMap is not {} map)return;
        int amount=Sport.PendingSilver;
        var silver=new List<Thing>();
        for(int left=amount;left>0;){
            var t=ThingMaker.MakeThing(ThingDefOf.Silver);
            t.stackCount=Math.Min(left,t.def.stackLimit);left-=t.stackCount;silver.Add(t);
        }
        DropPodUtility.DropThingsNear(DropCellFinder.TradeDropSpot(map),map,silver,forbid:false);
        Sport.PendingSilver-=amount;
    }
    void AnnualPayment(int year,ChampionshipSeason season){
        if(Sport.Close(year,season) is not {} pay)return;
        Deliver();
        Find.LetterStack.ReceiveLetter("RR9_Payment".Translate(year),"RR9_Award".Translate(pay.Place,pay.Base,pay.Bonus,pay.Total),LetterDefOf.PositiveEvent);
    }
    void SportTick(){
        Deliver();
        if(!DriverMarket.Eligible(Find.TickManager.TicksGame) || Market.Unlocked || !RacingCareer.Professional)return;
        if(!Market.Beacon){
            var quest=Quest.MakeRaw();
            quest.root=DefDatabase<QuestScriptDef>.GetNamed("RR_GhostLap");
            quest.name="RR9_Beacon".Translate();
            quest.description="RR9_Signal".Translate(DriverMarket.CalendarAge(Year,Day));
            quest.hiddenInUI=false;quest.AddPart(new QuestPart_GhostLap());quest.SetInitiallyAccepted();Find.QuestManager.Add(quest);
            Market.Beacon=true;
            Find.LetterStack.ReceiveLetter(quest.name,quest.description,LetterDefOf.PositiveEvent);
        }
    }
    internal void CheckBeacon(FinishRow[] rows){
        if(!Market.Beacon || Market.Unlocked || !DriverMarket.Eligible(Find.TickManager.TicksGame))return;
        if(!rows.Any(r=>r.TeamId==ColonyTeam.Id && r.Rank.HasValue &&
            r.Meeting is MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix &&
            r.Status is EntryStatus.Finished or EntryStatus.Lapped))return;
        Market.Unlocked=true;
        var quest=Find.QuestManager.QuestsListForReading.FirstOrDefault(q=>q.PartsListForReading.OfType<QuestPart_GhostLap>().Any());
        if(quest?.State==QuestState.Ongoing)quest.End(QuestEndOutcome.Success,false,false);
        Find.LetterStack.ReceiveLetter("RR9_Legend".Translate(),"RR9_Found".Translate(DriverMarket.CalendarAge(Year,Day),DriverMarket.BiologicalAge(Find.TickManager.TicksGame/60000),DriverMarket.LegendFee),LetterDefOf.PositiveEvent);
    }
    void ExposeSport(){
        Scribe_Values.Look(ref calendarSchema,"rrCalendarSchema");
        if(Scribe.mode==LoadSaveMode.Saving)SyncCertificates();
        string state=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(Sport,RacePersistence.Weekend):null;
        Scribe_Values.Look(ref state,"rrMotorsport");
        if(Scribe.mode==LoadSaveMode.LoadingVars)Sport=state==null?new():JsonSerializer.Deserialize<Motorsport>(state,RacePersistence.Weekend);
    }
}
public sealed class QuestPart_GhostLap : QuestPart {
    public override string DescriptionPart=>"RR9_QuestGoal".Translate();
}
