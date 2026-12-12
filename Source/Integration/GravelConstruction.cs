using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;
public sealed class GravelBrush : TrackBrush {
    public GravelBrush():base("RR_Gravel","RR_GravelBrush"){}
}
internal sealed class GravelConstruction {
    readonly Map map;
    readonly TerrainDef terrain=DefDatabase<TerrainDef>.GetNamed("RR_Gravel");
    readonly Designator_Build build;
    internal GravelConstruction(Map map){this.map=map;build=new Designator_Build(terrain);}
    internal static IntVec3 Pos(Cell p)=>new(p.X,0,p.Z);
    internal static bool Free(Map map,IntVec3 c)=>c.InBounds(map) && !c.Fogged(map)
        && c.GetTerrain(map).defName is not ("RR_Asphalt" or "RR_PitAsphalt")
        && !c.GetThingList(map).Any(t=>t is Building or Blueprint or Frame);
    internal bool Obstacle(Cell cell){var c=Pos(cell);return !c.InBounds(map) || c.GetEdifice(map)?.def.passability==Traversability.Impassable;}
    internal bool Open(Cell cell){var c=Pos(cell);return Free(map,c) && (c.GetTerrain(map)==terrain || build.CanDesignateCell(c));}
    internal bool CanBuild(Cell cell)=>Open(cell) && Pos(cell).GetTerrain(map)!=terrain;
    internal void Place(Cell cell){if(CanBuild(cell))build.DesignateSingleCell(Pos(cell));}
}
