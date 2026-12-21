using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using RimRacing.Core;
using RimRacing.Presentation;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

// The hook can run on a model worker. All game reads, localization, and relation lookups
// happen on the game thread. Publication only swaps an immutable, weak-keyed snapshot.
[StaticConstructorOnStartup]
internal static class RacingTalk
{
    const string Id="deltag.rimracing";
    static ConditionalWeakTable<Pawn,string> published;
    internal static bool Available {get;private set;}

    static RacingTalk()
    {
        if(!ModsConfig.IsActive("cj.rimtalk"))return;
        var plugin=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="RimTalk");
        if(!Attach(plugin))Log.WarningOnce("[RimRacing] RimTalk prompt API unavailable. Racing Press remains available.",0x641df2);
    }

    internal static bool Attach(Assembly plugin)
    {
        if(Available)return true;
        if(plugin==null)return false;
        try{
            var api=plugin.GetType("RimTalk.API.RimTalkPromptAPI",true);
            var category=plugin.GetType("RimTalk.API.ContextCategory",true);
            var op=plugin.GetType("RimTalk.API.ContextHookRegistry+HookOperation",true);
            var thoughts=plugin.GetType("RimTalk.API.ContextCategories+Pawn",true).GetField("Thoughts")?.GetValue(null);
            var registration=api.GetMethod("RegisterPawnVariable",new[]{typeof(string),typeof(string),typeof(Func<Pawn,string>),typeof(string),typeof(int)});
            var hook=api.GetMethod("RegisterPawnHook",new[]{typeof(string),category,op,typeof(Func<Pawn,string,string>),typeof(int)});
            if(thoughts==null || registration?.IsStatic!=true || hook?.IsStatic!=true)return false;
            var append=Enum.Parse(op,"Append");
            registration.Invoke(null,new object[]{Id,"rimracing",(Func<Pawn,string>)Context,PressText.L("TalkDescription"),100});
            hook.Invoke(null,new object[]{Id,thoughts,append,(Func<Pawn,string,string>)Append,100});
            Available=true;
            return true;
        }catch(Exception){return false;}
    }

    static string Context(Pawn pawn)=>pawn is not null &&
        Volatile.Read(ref published)?.TryGetValue(pawn,out var text)==true?text:"";
    static string Append(Pawn pawn,string previous)
    {
        var line=Context(pawn);
        if(line.Length==0 || previous?.Contains(line,StringComparison.Ordinal)==true)return previous;
        return string.IsNullOrEmpty(previous)?line:previous+"\n"+line;
    }
    internal static void Clear()=>Volatile.Write(ref published,null);
    internal static void Publish(ConditionalWeakTable<Pawn,string> snapshot)=>Volatile.Write(ref published,snapshot);
}

public sealed partial class RaceArchive
{
    sealed class Form
    {
        internal FinishRow Recent;
        internal int Finishes,Wins;
    }
    Dictionary<string,Form> form;
    int indexed;
    long refreshAt;

    // Never request a new talent, memory, conversation or model response. Reuse the keys of
    // confirmed participants and their archived classification, including recruited professionals.
    internal void RefreshTalk(bool immediate=false)
    {
        if(!RacingTalk.Available)return;
        if(!RimRacingMod.Audio.TalkResults || !RacingCareer.Local){
            if(form!=null){RacingTalk.Clear();form=null;indexed=0;refreshAt=0;}
            return;
        }
        int now=Find.TickManager.TicksGame;
        if(!immediate && now<refreshAt && indexed==events.Count)return;
        refreshAt=now+2500L;
        try{
            form??=new(StringComparer.Ordinal);
            if(indexed!=events.Count){
                foreach(string id in events.Keys.Skip(indexed)){
                    foreach(var row in ClassificationRows(id)){
                        if(row.Meeting is not (MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix) ||
                           !PressRace.Classified(row) || string.IsNullOrEmpty(row.CompetitorKey))continue;
                        if(!form.TryGetValue(row.CompetitorKey,out var entry))form[row.CompetitorKey]=entry=new Form();
                        entry.Finishes++;
                        if(row.Rank==1 && row.Status==EntryStatus.Finished)entry.Wins++;
                        if(row.Day>0 && row.Day>=(entry.Recent?.Day??0))entry.Recent=row;
                    }
                    indexed++;
                }
            }
            int today=now/60000+1;
            var facts=new ConditionalWeakTable<Pawn,string>();
            var drivers=new Dictionary<Pawn,Form>(ReferenceEqualityComparer.Instance);
            var people=FraOffice.Colonists().ToArray();
            foreach(var person in people){
                if(form.TryGetValue(ColonyDrivers.Key(person),out var entry) &&
                    entry.Recent?.Day is int day && today-day is >=0 and <=5)drivers[person]=entry;
            }
            foreach(var pawn in people){
                string line=null;
                if(drivers.TryGetValue(pawn,out var entry)){
                    var f=entry.Recent;
                    bool pilot=TeamRegistry.Current.Pilots.Contains(pawn.thingIDNumber);
                    var role=PressText.L(pilot?"TalkPilot":FraOffice.Current.Book.Licences.ContainsKey(f.CompetitorKey)?"TalkLicensed":"TalkEntry");
                    line=PressText.L("TalkResult",role,HistoryWindow.TypeName(f.Meeting),f.Rank.Value,entry.Finishes,entry.Wins);
                }
                if(pawn.relations?.DirectRelations is {} links){
                    foreach(var rel in links){
                        if(rel.otherPawn is not {} other || !drivers.TryGetValue(other,out var close))continue;
                        var def=rel.def;
                        if(def!=PawnRelationDefOf.Spouse && def!=PawnRelationDefOf.Lover && def!=PawnRelationDefOf.Fiance &&
                           def!=PawnRelationDefOf.Parent && def!=PawnRelationDefOf.Child && def!=PawnRelationDefOf.Sibling)continue;
                        var f=close.Recent;
                        string result=PressText.L("TalkFamily",Plain(def.GetGenderSpecificLabel(other)),Plain(other.LabelShort),
                            HistoryWindow.TypeName(f.Meeting),f.Rank.Value);
                        line=string.IsNullOrEmpty(line)?result:line+" "+result;
                        break;
                    }
                }
                if(string.IsNullOrEmpty(line))continue;
                var trait=pawn.story?.traits?.allTraits.FirstOrDefault(t=>!t.Suppressed && t.def.defName is
                    "NaturalMood" or "Nerves" or "Neurotic" or "Industriousness" or "Kind" or "Abrasive" or
                    "Jealous" or "FastLearner" or "SlowLearner" or "GreatMemory");
                if(trait!=null)line+=" "+PressText.L("TalkTrait",Plain(trait.Label));
                facts.Add(pawn,PressText.L("TalkTag")+" "+line);
            }
            RacingTalk.Publish(facts);
        }catch(Exception ex){
            RacingTalk.Clear();
            Log.WarningOnce("[RimRacing] Recent racing context unavailable: "+ex,0x641df3);
        }
    }

    static string Plain(string value)=>new((value??"").Where(c=>char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'').Take(32).ToArray());
}
