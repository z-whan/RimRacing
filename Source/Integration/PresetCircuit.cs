using System.Linq;
using LudeonTK;
using RimWorld;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

public static class PresetCircuit
{
    [DebugAction("RimRacing","放置大奖赛测试赛道 / Place Grand Prix test circuit",actionType=DebugActionType.ToolMap,allowedGameStates=AllowedGameStates.PlayingOnMap)]
    private static void PlaceAtMouse()=>Place(Find.CurrentMap,UI.MouseCell());

    [DebugAction("RimRacing","放置预设赛道 / Place preset circuit",allowedGameStates=AllowedGameStates.PlayingOnMap)]
    private static System.Collections.Generic.List<DebugActionNode> ChoosePreset()=>CircuitTemplates.Library.Concat(CircuitTemplates.Official)
            .Select(t=>new DebugActionNode(CircuitLibrary.TemplateLabel(t),DebugActionType.Action,()=>{
                var tool=new CircuitLibrary(true);tool.Choose(t);Find.DesignatorManager.Select(tool);
            })).ToList();

    internal static StartGate Place(Map map,IntVec3 center)
    {
        var asphalt=DefDatabase<TerrainDef>.GetNamed("RR_Asphalt");
        var cells=TestCircuit.Pavement().Select(p=>new IntVec3(center.x+p.X,0,center.z+p.Z)).ToArray();
        if(cells.Any(c=>!c.InBounds(map))){
            Messages.Message("RR_PresetEdge".Translate(),MessageTypeDefOf.RejectInput,false);return null;
        }
        var footprint=cells.Select(c=>new Cell(c.x,c.z)).ToHashSet();
        var contact=cells.SelectMany(c=>GenAdj.CardinalDirections.Select(d=>c+d)).Select(c=>new Cell(c.x,c.z)).ToHashSet();
        contact.UnionWith(footprint);
        var store=map.GetComponent<TrackSketches>();
        store.ReconcileLibrary();
        if(CircuitLibrary.PlacementConflict(map,store,footprint,contact,out var conflicts) || conflicts.Count!=0){
            Messages.Message("RR_LayoutConflict".Translate(),MessageTypeDefOf.RejectInput,false);return null;
        }
        foreach(var c in cells){
            c.GetPlant(map)?.Destroy();
            map.terrainGrid.SetTerrain(c,asphalt);
        }
        var gate=(StartGate)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RR_StartGate"));
        gate.SetFaction(Faction.OfPlayer);
        var pos=new IntVec3(center.x+TestCircuit.Gate.X,0,center.z+TestCircuit.Gate.Z);
        GenSpawn.Spawn(gate,pos-IntVec3.East*2,map,Rot4.East);
        FinishStripe.Place(map,pos,Rot4.East);
        gate.Register();
        Messages.Message(gate.GetInspectString(),gate,gate.Track==null?MessageTypeDefOf.RejectInput:MessageTypeDefOf.TaskCompletion,false);
        return gate;
    }
}
