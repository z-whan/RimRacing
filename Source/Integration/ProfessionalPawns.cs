using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimRacing.Integration;

// F2 (Q22-Q24 A): every FR race driver of the open season is bound to a kept world pawn. The career profile stays
// authoritative for abilities; the pawn carries the person (faction, body, life and death).
public sealed partial class FraOffice
{
    readonly Dictionary<string,Pawn> people=new();
    internal const int UnfitLimit=15;

    internal Pawn PawnOf(Professional pro){
        if(pro?.Pawn==null)return null;
        if(people.TryGetValue(pro.Pawn,out var cached) && cached!=null && (!cached.Destroyed || cached.Dead))return cached;
        var found=PawnsFinder.All_AliveOrDead.FirstOrDefault(p=>p.GetUniqueLoadID()==pro.Pawn);
        // A past driver returned to world-pawn cleanup must not be kept alive by this cache.
        if(!pro.Released && found!=null)people[pro.Pawn]=found;
        return found;
    }
    internal Professional ProfessionalOf(string competitorKey)=>
        competitorKey!=null && competitorKey.StartsWith("rr-driver-") && int.TryParse(competitorKey.Substring(10),out int id)?Evolution.Drivers.GetValueOrDefault(id):null;

    static PawnKindDef Kind(Faction faction,int id){
        var kinds=(faction?.def.pawnGroupMakers??new List<PawnGroupMaker>()).SelectMany(g=>g.options??new List<PawnGenOption>()).Select(o=>o.kind)
            .Where(k=>k?.RaceProps?.Humanlike==true && !k.factionLeader).Distinct().OrderBy(k=>k.defName).ToList();
        if(kinds.Count==0 && faction?.def.basicMemberKind?.RaceProps?.Humanlike==true)kinds.Add(faction.def.basicMemberKind);
        return kinds.Count==0?null:kinds[Math.Abs(id)%kinds.Count];
    }
    static Faction Owner(RivalTeam team)=>team.Owner!=null && team.Owner!=FactionTeams.Fra?
        Find.FactionManager.AllFactionsListForReading.FirstOrDefault(f=>f.GetUniqueLoadID()==team.Owner && !f.defeated &&
            f!=Faction.OfAncients && f!=Faction.OfAncientsHostile):null;

    // Engineers have no world pawn. Use the race or culture's own naming rule without
    // creating a disposable pawn or advancing the colony's gameplay random stream.
    internal static void NameNewEngineers(RivalTeam[] teams,int year){
        var used=new HashSet<string>(teams.SelectMany(t=>t.Drivers.Select(d=>d.Name)),StringComparer.OrdinalIgnoreCase);
        foreach(var t in teams)if(t.Department is {} dept){
            if(dept.Since!=year || dept.Chief?.From!=null)used.Add(dept.Engineer);
            if(dept.Previous!=null)used.Add(dept.Previous);
        }
        for(int i=0;i<teams.Length;i++){
            var team=teams[i];
            if(team.Department is not {} d || d.Since!=year || d.Chief?.From!=null)continue;
            int seed=unchecked(Find.World.info.Seed*317+year*73+i);
            var owner=Owner(team);
            string name=null;
            if(owner!=null){
                Rand.PushState(seed);
                try{
                    var kind=Kind(owner,i);
                    var gender=Rand.Bool?Gender.Male:Gender.Female;
                    var rules=kind?.RaceProps.GetNameGenerator(gender)??owner.ideos?.PrimaryIdeo?.culture?.GetPawnNameMaker(gender);
                    if(rules!=null)name=NameGenerator.GenerateName(rules);
                    else if(kind!=null){
                        var bank=PawnNameDatabaseShuffled.BankOf(PawnNameCategory.HumanStandard);
                        name=bank.GetName(PawnNameSlot.First,gender,false)+" "+bank.GetName(PawnNameSlot.Last,Gender.None,false);
                    }
                }catch(Exception ex){Log.Warning("[RimRacing] Engineer name fallback for "+team.Id+": "+ex.Message);}
                finally{Rand.PopState();}
            }
            if(!string.IsNullOrWhiteSpace(name) && !used.Contains(name))d=d with{Engineer=name,ChineseEngineer=null};
            if(!used.Add(d.Engineer)){
                var n=DriverNames.Pick(seed,~i,used);
                d=d with{Engineer=n.Name,ChineseEngineer=n.Chinese};
                used.Add(d.Engineer);
            }
            teams[i]=team with{Department=d};
        }
    }

    internal void BindOpeningRoster(RivalTeam[] teams){
        // A loaded roster never comes here. Keep the fixed independent opening grid.
        if(Championships.Count!=0 || Evolution.Drivers.Count!=0)return;
        Evolution.Prepare(new ChampionshipSeason{Teams=teams},Year,Find.World.info.Seed);
        foreach(var team in teams)
            if(Owner(team)!=null)
                foreach(var d in team.Drivers)BindRookie(team,d,Year);
    }

    // F2.1: the team's faction, the driver's own faction and the team the driver races for are separate relations.
    // A hidden faction (the Ancients) cannot keep free world pawns: vanilla Pawn.Notify_PassedToWorld moves every
    // humanlike Ancients world pawn to a random visible faction. Its teams therefore employ FRA drivers.
    // Decide the official name once, before the new roster is published. Existing
    // professionals, including those who later change factions, keep their names.
    void BindRookie(RivalTeam team,RivalDriver driver,int year){
        int id=driver.Talent.Id;
        var pro=Evolution.Drivers[id];
        var pawn=Generate(pro,team,year,true);
        if(pawn.Faction==null || pawn.Faction==FactionSeats.Fra || pawn.Faction.GetUniqueLoadID()!=team.Owner)return;
        string name=pawn.Name?.ToStringFull?.Trim();
        if(string.IsNullOrWhiteSpace(name))return;
        if(Evolution.Drivers.Any(x=>x.Key!=id && (string.Equals(x.Value.Name,name,StringComparison.OrdinalIgnoreCase) || x.Value.ChineseName==name)))
            name+=" #"+id;
        Evolution.Drivers[id]=pro with{Name=name,ChineseName=null};
        int slot=Array.FindIndex(team.Drivers,d=>d.Talent.Id==id);
        team.Drivers[slot]=driver with{Name=name};
    }
    Pawn Generate(Professional pro,RivalTeam team,int year,bool rookie=false){
        Faction owner=Owner(team);
        var fra=FactionSeats.Fra??FactionSeats.EnsureFra();
        float age=Math.Clamp(year-pro.Born,18,70);
        Pawn Make(Faction faction,PawnKindDef kind)=>PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind,faction,PawnGenerationContext.NonPlayer,
            forceGenerateNewPawn:true,canGeneratePawnRelations:false,mustBeCapableOfViolence:false,allowPregnant:false,allowAddictions:false,
            fixedBiologicalAge:age,fixedChronologicalAge:age,forbidAnyTitle:true,developmentalStages:DevelopmentalStage.Adult));
        Pawn pawn=null;string reason=null;
        var faction=owner??fra;var kind=Kind(faction,pro.Innate.Id);
        if(kind==null)reason="no humanlike pawn kind in "+faction?.def.defName;
        else try{pawn=Make(faction,kind);}catch(Exception ex){reason=kind.defName+": "+ex.Message;}
        if(pawn==null){
            if(owner!=null)Log.Message("[RimRacing] Driver "+pro.Name+" falls back to an FRA pawn ("+reason+").");
            var fallback=Kind(fra,pro.Innate.Id)??PawnKindDefOf.Colonist;
            pawn=Make(fra,fallback);
        }
        var parts=pro.Name.Split(new[]{' '},2);
        bool native=rookie && owner!=null && pawn.Faction==owner && !string.IsNullOrWhiteSpace(pawn.Name?.ToStringFull);
        if(!native && pawn.Name is NameTriple)
            pawn.Name=pro.ChineseName!=null && parts.Length==2
                ?new NameTriple(parts[1],parts[1],parts[0])
                :new NameTriple(parts[0],parts[0],parts.Length>1?parts[1]:parts[0]);
        Find.WorldPawns.PassToWorld(pawn,PawnDiscardDecideMode.KeepForever);
        if(pawn.Faction!=faction && reason==null)Log.Warning($"[RimRacing] Driver {pro.Name}: new world pawn joined {pawn.Faction?.def.defName} instead of {faction?.def.defName}.");
        pro.Pawn=pawn.GetUniqueLoadID();people[pro.Pawn]=pawn;bound=null;
        return pawn;
    }
    int OpenYear(out ChampionshipSeason season){
        foreach(var pair in Championships.Reverse())if(pair.Value.Final==null && pair.Value.Teams!=null){season=pair.Value;return pair.Key;}
        season=null;return 0;
    }
    static bool RelatedToPlayer(Pawn p)=>p.relations!=null && p.relations.RelatedPawns.Any(r=>r.Faction==Faction.OfPlayer);
    // F2.1: a professional who has formally joined the colony (colonist or slave, not a prisoner).
    static bool JoinedColony(Pawn p)=>p!=null && !p.Dead && p.Faction==Faction.OfPlayer && !p.IsPrisoner;
    // Held prisoner (by anyone) or kidnapped: temporarily unable to race, handled by the unfit counter.
    static bool Held(Pawn p)=>p.IsPrisoner || Find.WorldPawns.Contains(p) && Find.WorldPawns.GetSituation(p)==WorldPawnSituation.Kidnapped;
    HashSet<string> bound;
    // Bound pawns are not handed to vanilla generators for reuse (redress) or quests, which would change who they are.
    internal bool IsProfessionalPawn(Pawn p){
        bound??=Evolution.Drivers.Values.Where(d=>d.Pawn!=null && !d.Released).Select(d=>d.Pawn).ToHashSet();
        return bound.Count>0 && bound.Contains(p.GetUniqueLoadID());
    }
    // A former professional keeps the stable ID, talent, experience, history and an FRA licence.
    void JoinColony(Pawn pawn,int id,Professional pro){
        var drivers=Verse.Current.Game.GetComponent<ColonyDrivers>();
        if(!drivers.Link(pawn,id))return;
        Book.Licences.TryAdd(ColonyDrivers.Key(pawn),new($"FR-{Book.Licences.Count+1:D5}",Year,Day));
        Log.Message($"[RimRacing] Professional {pro.Name} (rr-driver-{id}) joined the colony; career kept.");
    }

    // Light pass every 2500 ticks: bind missing pawns, react to deaths, release long-retired pawns. Daily: unfit counter.
    internal void CheckProfessionals(bool daily){
        int year=OpenYear(out var season);
        if(season==null || season.Packages==null)return;
        int seed=Find.World.info.Seed;bool changed=false;
        // A paid transfer replaces the seat, not the driver's world
        // identity. Keep monitoring the original while a deputy races.
        if(year==Year)foreach(var c in Market.For(year).ToArray()){
            if(!Evolution.Drivers.TryGetValue(c.Driver.Id,out var pro) || PawnOf(pro) is not {} pawn)continue;
            if(daily)pro.UnfitDays=!pawn.Dead && ColonyDrivers.Fit(pawn) && !Held(pawn)?0:pro.UnfitDays+1;
            if(!pawn.Dead && !JoinedColony(pawn) && pro.UnfitDays<UnfitLimit || LockedContract(c))continue;
            bool involuntary=pawn.Dead || !JoinedColony(pawn) && !Held(pawn) && !ColonyDrivers.Fit(pawn);
            int due=Market.Credit(c,year,true,RoundsLeft,Calendar(year).Length,involuntary);
            if(!Dismiss(c,true,due,involuntary))continue;
            Messages.Message("RR9_ContractVoid".Translate(DriverName(c.Driver),due),MessageTypeDefOf.NeutralEvent,false);
        }
        // An unseated driver may already have a world pawn. Never create a new one just to populate a list.
        foreach(var a in season.Applicants??[]){
            int id=a.Pilot.Talent.Id;
            if(!Evolution.Drivers.TryGetValue(id,out var pro) || PawnOf(pro) is not {} pawn || Market.Protected(id,year))continue;
            if(pawn.Dead){pro.Died??=year;pro.Retired??=year;pro.Left="Died";}
            else if(JoinedColony(pawn)){pro.Departed??=year;pro.Left=WorldEvolution.Joined;JoinColony(pawn,id,pro);}
            else{
                if(!daily)continue;
                pro.UnfitDays=ColonyDrivers.Fit(pawn) && !Held(pawn)?0:pro.UnfitDays+1;
                if(pro.UnfitDays<UnfitLimit)continue;
                pro.Left="Unfit";pro.Retired??=year;
            }
            season.Applicants=season.Applicants.Where(x=>x.Pilot.Talent.Id!=id).ToArray();
        }
        foreach(var team in season.Teams.ToArray()){
            if(team.Id==season.Admission?.Replaced && !team.Drivers.Any(d=>Evolution.Drivers.GetValueOrDefault(d.Talent.Id)?.Pawn!=null))continue;
            foreach(var d in team.Drivers){
                if(d.Talent.Id>=DriverMarket.ReserveStart || !Evolution.Drivers.TryGetValue(d.Talent.Id,out var pro))continue;
                if(team.Id==season.Admission?.Replaced && pro.Pawn==null)continue;
                var pawn=PawnOf(pro)??Generate(pro,team,year);
                string reason=null;
                if(pawn.Dead){pro.Died??=year;reason="Died";}
                else if(JoinedColony(pawn))reason=WorldEvolution.Joined;
                else if(daily){
                    pro.UnfitDays=ColonyDrivers.Fit(pawn) && !Held(pawn)?0:pro.UnfitDays+1;
                    if(pro.UnfitDays>=UnfitLimit)reason="Unfit";
                }
                if(reason==null)continue;
                var next=Evolution.Substitute(season,team.Id,d.Talent.Id,year,seed,reason);
                if(next==null)continue;
                changed=true;
                if(reason==WorldEvolution.Joined)JoinColony(pawn,d.Talent.Id,pro);
                if(team.Id!=season.Admission?.Replaced)BindRookie(season.Teams.First(t=>t.Id==team.Id),next,year);
                var fresh=Evolution.Drivers[next.Talent.Id];
                Log.Message($"[RimRacing] {pro.Name} ({team.Code}) left the season: {reason}; {fresh.Name} takes the seat.");
                Messages.Message(("RR_Pro"+reason).Translate(DriverText.Show(pro),team.Name,DriverText.Show(fresh)),MessageTypeDefOf.NeutralEvent,false);
            }
        }
        if(changed && Championships.Values.Last()==season)TeamRegistry.Current.SetRivals(season.Teams);
        // Retired or departed professionals who join the colony later keep their career too.
        // A century of released drivers may refer to pawns already discarded by vanilla.
        // Build one transient lookup over the same population as PawnOf, preserving career order.
        Dictionary<string,Pawn> colonists=null;
        foreach(var (id,pro) in Evolution.Drivers){
            if(pro.Pawn==null || pro.Retired==null && pro.Departed==null && pro.Inactive==null)continue;
            if(!pro.Released){
                if(PawnOf(pro) is {} joined && JoinedColony(joined))JoinColony(joined,id,pro);
                continue;
            }
            if(colonists==null){
                colonists=new(StringComparer.Ordinal);
                foreach(var pawn in PawnsFinder.All_AliveOrDead)
                    if(JoinedColony(pawn))colonists.TryAdd(pawn.GetUniqueLoadID(),pawn);
            }
            if(colonists.TryGetValue(pro.Pawn,out var member))JoinColony(member,id,pro);
        }
        // Q22 A: one year after retirement the pawn returns to vanilla clean-up, unless it is related to the colony.
        foreach(var pro in Evolution.Drivers.Values.Where(p=>p.Pawn!=null && !p.Released && (p.Retired??p.Inactive) is int last && Year>last)){
            var pawn=PawnOf(pro);
            if(pawn!=null && !pawn.Dead && (RelatedToPlayer(pawn) || pawn.Faction==Faction.OfPlayer || pawn.IsPrisonerOfColony))continue;
            if(pawn!=null && Find.WorldPawns.Contains(pawn) && Find.WorldPawns.ForcefullyKeptPawns.Contains(pawn)){
                Find.WorldPawns.RemovePawn(pawn);Find.WorldPawns.PassToWorld(pawn,PawnDiscardDecideMode.Decide);
            }
            people.Remove(pro.Pawn);pro.Released=true;bound=null;
        }
    }
}

// F2.1: vanilla may reuse a free world pawn for a new generation request (PawnGenerator redress) or pick one for a
// quest; both rewrite the pawn's faction and kit. Professionals bound to the FR roster are not offered for either.
[StaticConstructorOnStartup]
internal static class ProfessionalPawnGuard
{
    static ProfessionalPawnGuard(){
        var harmony=new HarmonyLib.Harmony("deltag.rimracing.professionals");
        harmony.Patch(HarmonyLib.AccessTools.Method(typeof(PawnGenerator),"IsValidCandidateToRedress"),
            postfix:new HarmonyLib.HarmonyMethod(typeof(ProfessionalPawnGuard),nameof(Exclude)));
        harmony.Patch(HarmonyLib.AccessTools.Method(typeof(RimWorld.QuestGen.QuestGen_Pawns),"IsGoodPawn"),
            postfix:new HarmonyLib.HarmonyMethod(typeof(ProfessionalPawnGuard),nameof(Exclude)));
    }
    static void Exclude(Pawn __0,ref bool __result){
        if(__result && __0!=null && Current.ProgramState==ProgramState.Playing && Current.Game?.GetComponent<FraOffice>()?.IsProfessionalPawn(__0)==true)__result=false;
    }
}
