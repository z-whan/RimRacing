using System.Collections.Generic;
using System.Text.Json;
using System;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

public sealed class RacingBackground:DefModExtension {
    public int practice,race;
    internal static (int Practice,int Race) History(Pawn pawn){
        var a=pawn.story?.Childhood?.GetModExtension<RacingBackground>();
        var b=pawn.story?.Adulthood?.GetModExtension<RacingBackground>();
        static int Combine(int x,int y)=>Math.Max(x,y)+Math.Min(x,y)/2;
        return (Combine(a?.practice??0,b?.practice??0),Combine(a?.race??0,b?.race??0));
    }
}
public sealed class ColonyDrivers : GameComponent
{
    private Dictionary<int,DriverProfile> profiles=new();
    private Dictionary<int,DriverExperience> experience=new();
    // F2.1: colonists who were FR professionals (pawn thing ID -> professional ID). They keep the professional's
    // stable ID, permanent talent, experience and competitor key; no colonist talent is rolled for them.
    private Dictionary<int,int> professionals=new();
    static Professional Pro(int id)=>FraOffice.Current?.Evolution.Drivers.GetValueOrDefault(id);
    internal int? ProfessionalId(Pawn pawn)=>pawn!=null && professionals.TryGetValue(pawn.thingIDNumber,out int id) && Pro(id)!=null?id:null;
    internal bool Link(Pawn pawn,int professional){
        if(professionals.ContainsKey(pawn.thingIDNumber) || Pro(professional)==null)return false;
        professionals[pawn.thingIDNumber]=professional;return true;
    }
    // The archive and standings key: a former professional keeps racing under the same identity.
    internal static string Key(Pawn pawn)=>Verse.Current.Game.GetComponent<ColonyDrivers>().ProfessionalId(pawn) is int id?"rr-driver-"+id:pawn.GetUniqueLoadID();
    internal DriverExperience Experience(int id){
        if(professionals.ContainsValue(id) && Pro(id) is {} pro)return pro.Experience;
        if(!experience.TryGetValue(id,out var xp))experience[id]=xp=new();
        return xp;
    }
    internal void Credit(RaceWeekend weekend,string course){
        double length=weekend.Run.Course.Track.Length;
        foreach(var seat in weekend.Data.Seats){
            if(!profiles.ContainsKey(seat.Driver.Id) || seat.CompetitorKey?.StartsWith("rr-driver-",StringComparison.Ordinal)==true && !professionals.ContainsValue(seat.Driver.Id))continue;
            var xp=Experience(seat.Driver.Id);
            xp.Credit(course,(long)Math.Round(length*seat.Qualifying.Count(l=>l.Valid)),
                (long)Math.Round(length*seat.Race.Count),seat.QualifyingLearning??1,seat.RaceLearning??1);
        }
    }
    public ColonyDrivers(Game game){}
    internal DriverProfile Talent(Pawn pawn){
        if(ProfessionalId(pawn) is int pro){
            if(!profiles.TryGetValue(pro,out var innate))profiles[pro]=innate=Pro(pro).Fixed??Pro(pro).Innate;
            return innate;
        }
        int id=checked(1000+pawn.thingIDNumber);
        if(!profiles.TryGetValue(id,out var profile))
            profiles[id]=profile=DriverTalent.Colonist(id,Find.World.info.Seed);
        return profile;
    }
    // Development command: the four trained abilities at their ceiling. Aggression is a style, not an ability.
    internal void SetTalent(Pawn pawn,DriverProfile value){
        if(!Prefs.DevMode || !DebugSettings.godMode || !value.Valid() || value.Id!=Talent(pawn).Id)return;
        profiles[value.Id]=value;
    }
    internal void Maximise(Pawn pawn){
        var talent=Talent(pawn);
        profiles[talent.Id]=talent with{Pace=1,Consistency=1,Racecraft=1,TrainedTyreManagement=1};
    }
    internal static DriverProfile Current(Pawn pawn,out string body,string course=null,string venue=null){
        return Body(pawn,Permanent(pawn,course,venue),out body);
    }
    internal static DriverProfile Permanent(Pawn pawn,string course,string venue=null){
        var data=Verse.Current.Game.GetComponent<ColonyDrivers>();
        var talent=data.Talent(pawn);var bg=RacingBackground.History(pawn);
        return data.Experience(talent.Id).Apply(talent,course,bg.Practice,bg.Race,venue);
    }
    internal static bool Fit(Pawn p)=>p!=null && !p.Dead && !p.Downed &&
        p.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness)>=.45f &&
        p.health.capacities.GetLevel(PawnCapacityDefOf.Manipulation)>=.35f &&
        p.health.capacities.GetLevel(PawnCapacityDefOf.Sight)>=.30f;
    internal static double Learning(Pawn p)=>DriverExperience.Learning(p.GetStatValue(StatDefOf.GlobalLearningFactor));
    internal static DriverProfile Body(Pawn pawn,DriverProfile talent,out string body){
        var capacities=pawn.health.capacities;
        float c=capacities.GetLevel(PawnCapacityDefOf.Consciousness),m=capacities.GetLevel(PawnCapacityDefOf.Manipulation),
              s=capacities.GetLevel(PawnCapacityDefOf.Sight),r=pawn.needs.rest?.CurLevelPercentage??1;
        body=$"{PawnCapacityDefOf.Consciousness.LabelCap} {c:P0}   {PawnCapacityDefOf.Manipulation.LabelCap} {m:P0}\n{PawnCapacityDefOf.Sight.LabelCap} {s:P0}   {NeedDefOf.Rest.LabelCap} {r:P0}";
        return DriverTalent.Effective(talent,c,m,s,r);
    }
    public override void ExposeData(){
        string xp=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(experience):null;
        Scribe_Values.Look(ref xp,"rrDriverExperience");
        if(Scribe.mode==LoadSaveMode.LoadingVars)experience=xp==null?new():JsonSerializer.Deserialize<Dictionary<int,DriverExperience>>(xp)??new();
        string data=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(profiles):null;
        Scribe_Values.Look(ref data,"rrDriverTalents");
        Scribe_Collections.Look(ref professionals,"rrFormerProfessionals",LookMode.Value,LookMode.Value);professionals??=new();
        if(Scribe.mode==LoadSaveMode.LoadingVars)
            profiles=data==null?new():JsonSerializer.Deserialize<Dictionary<int,DriverProfile>>(data)??new();
    }
}
