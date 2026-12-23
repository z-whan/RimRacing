using System;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

// Bridges world factions to the Core seat draw. Background championship code never reads faction state directly.
internal static class FactionSeats
{
    internal static FactionDef FraDef=>DefDatabase<FactionDef>.GetNamedSilentFail("RR_FRA");
    internal static Faction Fra=>FraDef==null?null:Find.FactionManager.FirstFactionOfDef(FraDef);

    // Old saves predate RR_FRA; create it once with normal initial relations.
    internal static Faction EnsureFra(){
        var def=FraDef;
        if(def==null || Find.FactionManager==null)return null;
        var existing=Find.FactionManager.FirstFactionOfDef(def);
        if(existing!=null)return existing;
        try{
            var fra=FactionGenerator.NewGeneratedFaction(new FactionGeneratorParms(def));
            foreach(var other in Find.FactionManager.AllFactionsListForReading)
                if(other!=fra && fra.RelationWith(other,true)==null)fra.TryMakeInitialRelationsWith(other);
            Find.FactionManager.Add(fra);
            Log.Message("[RimRacing] Added hidden faction RR_FRA to this save.");
            return fra;
        }catch(Exception ex){
            Log.Error("[RimRacing] Could not add RR_FRA: "+ex);
            return null;
        }
    }

    static int Rgb(UnityEngine.Color c)=>(int)(Math.Round(c.r*255)*65536+Math.Round(c.g*255)*256+Math.Round(c.b*255));
    internal static FactionInfo[] Describe(){
        var fra=FraDef;
        var counts=Find.WorldObjects.Settlements.Where(s=>s.Faction!=null).GroupBy(s=>s.Faction).ToDictionary(g=>g.Key,g=>g.Count());
        return Find.FactionManager.AllFactionsListForReading
            .Where(f=>f?.def!=null && !f.IsPlayer && f.def!=fra && !f.def.isPlayer && !f.defeated && !f.temporary)
            .Select(f=>{
                var pack=f.def.modContentPack;
                return new FactionInfo(f.GetUniqueLoadID(),f.def.defName,f.Name??f.def.LabelCap.ToString(),(int)f.def.techLevel,pack!=null && !pack.IsOfficialMod,
                    counts.TryGetValue(f,out var n)?n:0,f.def.permanentEnemy,f.Hidden,f.def.naturalEnemy,f.def.humanlikeFaction,f.def.colorSpectrum.NullOrEmpty()?-1:Rgb(f.Color));
            }).ToArray();
    }
    internal static FactionInfo[] Investors(){
        try{return Describe();}
        catch(Exception ex){
            Log.Warning("[RimRacing] Skipping annual ownership review, unavailable factions: "+ex.Message);
            return null;
        }
    }
    internal static bool Alive(string key)=>Find.FactionManager.AllFactionsListForReading.Any(f=>f?.def!=null && f.GetUniqueLoadID()==key && !f.defeated);
    internal static CarSpec[] Models=>new[]{"RR_A","RR_B","RR_C"}.Select(k=>DefDatabase<RacingCarDef>.GetNamed(k).Spec).ToArray();
    internal static RivalTeam[] Fictional(CarSpec[] chassis)=>CompetitionTeams.Create(chassis,Find.World.info.Seed);
    static int Seed=>unchecked(Find.World.info.Seed*31+0x46524131);

    // New worlds: the team index is its strength rank (0 strongest).
    internal static RivalTeam[] Initial(CarSpec[] chassis){
        var teams=CompetitionTeams.Tiered(chassis,Find.World.info.Seed);
        try{
            var seats=FactionTeams.Assign(Describe(),Seed);
            var branded=FactionTeams.Brand(teams,Enumerable.Range(0,teams.Length).ToArray(),seats,teams);
            FraOffice.NameNewEngineers(branded,0);
            return branded;
        }catch(Exception ex){
            Log.Error("[RimRacing] Faction seat draw failed, keeping independent teams: "+ex);
            return teams;
        }
    }
    // Q27 A: legacy fictional teams take faction seats by final standings at the first rollover. IDs and order stay.
    internal static RivalTeam[] Rebrand(RivalTeam[] teams,AnnualResult final){
        if(teams.All(t=>t.Owner!=null))return teams;
        var world=Investors();
        if(world==null)return teams;
        var seats=FactionTeams.Assign(world,Seed);
        var result=FactionTeams.Brand(teams,FactionTeams.RankBy(teams,final?.Teams?.Select(s=>s.Id)),seats,Fictional(Models));
        SeasonUpgrade.LockAcquisition(result);
        Log.Message("[RimRacing] Legacy teams rebranded: "+string.Join(", ",result.Select(t=>t.Id+"="+t.Code+"("+(t.OwnerDef??t.Owner)+")")));
        return result;
    }
}
