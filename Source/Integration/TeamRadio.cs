using System;
using System.Collections.Generic;
using System.Linq;
using Verse;
using LudeonTK;
using RimRacing.Core;
namespace RimRacing.Integration;

// Listens to the colony's cars for the whole race, and to a car of another team while it is on the dashboard, and tells
// the dashboard, while one is open, what is said. Core decides
// what and when (RadioWatch, RadioDesk). It only reads the race and is never saved.
internal sealed class TeamRadio(RaceManager manager) {
    sealed class Channel {
        internal int Car;internal RadioSubject Who;internal RadioWatch Watch;internal RadioDesk Desk;internal RadioBanter Banter;
    }
    internal const string Prefix="RR_Radio_";
    internal DriverDashboard Listener;
    PackRace run,broken;
    Channel[] channels;
    RadioEggs eggs;                                  // shared by the colony's drivers
    readonly Dictionary<int,Channel> rivals=new();   // whom the dashboard has shown in this race
    Channel tuned;                                   // the one of them it shows now
    readonly List<RadioCall> calls=new();
    internal static bool Has(string key)=>(Prefix+key).CanTranslate();
    // The radio may speak English while the rest of the interface has another language.
    internal static bool Foreign=>LanguageDatabase.activeLanguage!=LanguageDatabase.defaultLanguage;
    internal static string English(string key)=>LanguageDatabase.defaultLanguage.TryGetTextFromKey(key,out var words)?words.ToString():null;

    internal void AfterStep(RaceWeekend weekend){
        if(broken==weekend.Run)return;
        try{
            if(!weekend.Data.RaceSession){Forget();return;}
            bool open=Listener!=null && manager.map==Find.CurrentMap;
            if(run!=weekend.Run)Tune(weekend);
            Eavesdrop(weekend,open && RimRacingMod.Audio.RadioTalk?Listener.OnScreen:-1);
            foreach(var channel in channels)Listen(weekend,channel,open);
            if(tuned!=null)Listen(weekend,tuned,open);
        }catch(Exception e){Fail(weekend,e);}
    }
    void Listen(RaceWeekend weekend,Channel channel,bool open){
        calls.Clear();channel.Watch.Look(weekend,calls);
        foreach(var call in calls)channel.Banter.Note(call);
        if(manager.CoolLap is {} lap){
            // Somebody who drives home has nothing to say about the result either.
            if(lap.Pusher==channel.Car)calls.RemoveAll(x=>x.Event>=RadioEvent.Win);
            if(channel.Banter.Look(weekend,lap,open && RimRacingMod.Audio.RadioTalk && Listener.OnScreen==channel.Car) is {} last)calls.Add(last);
        }
        if(!open || calls.Count==0)return;
        int place=1;
        foreach(var c in weekend.Order()){if(c.Id==channel.Car)break;place++;}
        foreach(var heard in calls){
            // Without the chatter only what follows from an order is left.
            if(!RimRacingMod.Audio.RadioTalk && heard.Event!=RadioEvent.BoxMissed)continue;
            var call=heard.Event==RadioEvent.Red && manager.AnimalOnTrack()?heard with {Event=RadioEvent.Animal}:heard;
            if(channel.Desk.Hear(call,place,Listener.OnScreen==channel.Car) is {} talk)Listener.Speak(weekend.Run.Cars[channel.Car],talk.Key);
        }
    }
    // A car of another team is only followed while somebody looks at it. What it said is remembered, so that coming back
    // does not start again from the first line.
    void Eavesdrop(RaceWeekend weekend,int car){
        if(car>=0 && tuned?.Car==car)return;
        if(car<0){tuned=null;return;}
        Tap(weekend,car);
    }
    void Tap(RaceWeekend weekend,int car){
        tuned=null;
        if(weekend.Data.Seats[car].Withdrawn)return;
        foreach(var c in channels)if(c.Car==car)return;
        var seat=weekend.Data.Seats[car];
        if(!rivals.TryGetValue(car,out tuned)){
            int mate=seat.TeamId==null?-1:Array.FindIndex(weekend.Data.Seats,s=>s!=seat && s.TeamId==seat.TeamId && !s.Withdrawn);
            tuned=rivals[car]=new(){Car=car,Who=new(){Rival=true,Competitor=seat.CompetitorKey??"car "+car,Aggression=seat.Driver.Aggression,Mate=mate}};
            tuned.Desk=new(weekend.Run.Seed,tuned.Who,Has);tuned.Banter=new(weekend,car,tuned.Who);
        }
        tuned.Watch=new(weekend,car,true);
    }
    // An order the race has accepted is always answered, also while the game is paused.
    internal void Answer(RaceWeekend weekend,RaceEntry c,RadioEvent order,bool again=false){
        if(Listener==null || broken==weekend.Run)return;
        try{
            if(run!=weekend.Run)Tune(weekend);
            var talk=channels.First(x=>x.Car==c.Id).Desk.Answer(order,weekend.Run.Ticks,again);
            if(talk.Key!=null)Listener.Speak(c,talk.Key);
        }catch(Exception e){Fail(weekend,e);}
    }
    // The radio must never stop a race: it goes silent until the next one.
    void Fail(RaceWeekend weekend,Exception e){
        broken=weekend.Run;Forget();
        Log.Error("[RimRacing] Team radio is off for this race: "+e);
    }
    internal void Forget(){run=null;channels=null;tuned=null;rivals.Clear();}
    void Tune(RaceWeekend weekend){
        var strategy=new PitStrategy(manager,weekend);
        var own=Enumerable.Range(0,weekend.Data.Seats.Length).Where(i=>!weekend.Data.Seats[i].Withdrawn && strategy.OwnSeat(weekend.Data.Seats[i])).ToArray();
        eggs=new();
        channels=own.Select(i=>{
            var seat=weekend.Data.Seats[i];int mate=own.Where(o=>o!=i).DefaultIfEmpty(-1).First();
            var channel=new Channel{Car=i,Watch=new(weekend,i),Who=new(){
                Competitor=seat.CompetitorKey,Engine=manager.RacingCar(i)?.PowerLevel??-1,Aggression=seat.Driver.Aggression,
                Finale=RaceManager.Finale(weekend),LongWait=()=>LongWait(weekend.Data.EventId,seat.CompetitorKey),
                SecondSeat=own.Length>1 && i!=own[0],Mate=mate,MateIsLegend=mate>=0 && weekend.Data.Seats[mate].CompetitorKey==RadioSubject.LegendKey}};
            channel.Desk=new(weekend.Run.Seed,channel.Who,Has,eggs);channel.Banter=new(weekend,i,channel.Who);return channel;
        }).ToArray();
        run=weekend.Run;tuned=null;rivals.Clear();
    }

    // A winner who had to wait: at least ten races since the last win. Like in the
    // newspaper only races with a winner count, so not one that was stopped.
    internal static bool LongWait(string race,string driver){
        if(driver==null || Current.Game.GetComponent<RaceArchive>() is not {} archive)return false;
        int since=-1;
        foreach(var r in archive.History(driver)){
            if(r.EventId==race || !r.Started || r.Meeting is not (MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix))continue;
            if(r.Rank==1 && r.Status==EntryStatus.Finished)since=0;
            else if(since>=0 && Array.Exists(archive.ClassificationRows(r.EventId),x=>x.Rank==1 && x.Status==EntryStatus.Finished))since++;
        }
        return since>=10;
    }

    // ---- developer options, to see a line without waiting for it ----
    static DriverDashboard Dash=>Find.WindowStack.WindowOfType<DriverDashboard>();
    internal static void PlayAny(){
        var keys=LanguageDatabase.activeLanguage.keyedReplacements.Keys.Concat(LanguageDatabase.defaultLanguage.keyedReplacements.Keys)
            .Where(k=>k.StartsWith(Prefix,StringComparison.Ordinal) && (k.EndsWith("_1D") || k.EndsWith("_1E")))
            .Distinct().OrderBy(k=>k,StringComparer.Ordinal);
        var options=new List<DebugMenuOption>();
        var counts=new Dictionary<string,int>();
        var font=Text.Font;
        try{
            Text.Font=GameFont.Small;
            foreach(var first in keys){
                string key=first[Prefix.Length..^3];
                string label=first.Translate().ToString().Replace('\n',' ').Truncate(160);
                int number=counts[label]=counts.GetValueOrDefault(label)+1;
                if(number>1)label+=$" ({number})";
                options.Add(new DebugMenuOption(label,DebugMenuOptionMode.Action,()=>{
                    if(Dash==null)Messages.Message("RR_DebugRadioDashboard".Translate(),RimWorld.MessageTypeDefOf.RejectInput,false);
                    else Dash.Speak(null,key);
                }));
            }
        }finally{Text.Font=font;}
        Find.WindowStack.Add(new Dialog_DebugOptionListLister(options,null));
    }
    static void PretendLegend(){
        var radio=Find.CurrentMap.GetComponent<RaceManager>().Radio;
        if(radio?.Pretend()!=true)Messages.Message("RR_DebugRadioOwnCar".Translate(),RimWorld.MessageTypeDefOf.RejectInput,false);
    }
    // In memory only, gone with this race.
    internal bool Pretend(){
        if(Listener==null || channels?.FirstOrDefault(c=>c.Car==Listener.OnScreen) is not {} channel)return false;
        channel.Who.Competitor=RadioSubject.LegendKey;channel.Who.Engine=3;
        channel.Desk=new(run.Seed,channel.Who,Has,eggs);
        foreach(var other in channels)if(other.Who.Mate==channel.Car)other.Who.MateIsLegend=true;
        return true;
    }
}
