using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

// A quarter-turn placement of local cells, as in the blueprint library: z is
// negated before rotating when mirrored.
internal readonly record struct Placement(IntVec3 Center,int Rotation,bool Mirror){
    internal static readonly Placement Identity=new(IntVec3.Zero,0,false);
    internal Cell At(Cell c){
        int x=c.X,z=Mirror?-c.Z:c.Z;
        for(int i=0;i<Rotation;i++)(x,z)=(z,-x);
        return new(Center.x+x,Center.z+z);
    }
    internal IntVec3 Map(Cell c)=>GravelConstruction.Pos(At(c));
    // Service bays extend to their facing's left, so a mirrored bay also turns around.
    internal Rot4 Rot(Rot4 local,bool bay){
        int r=local.AsInt;
        if(Mirror){if(r is 0 or 2)r=(r+2)%4;if(bay)r=(r+2)%4;}
        return new((r+Rotation)%4);
    }
}

// One construction set for hand-drawn plans, templates and imported files:
// the same preview, preflight and orders serve all of them.
internal sealed class CircuitSet {
    internal string Label;
    internal TrackDesign Design;
    internal (Cell cell,TerrainDef terrain)[] Tiles;
    internal (Cell cell,ThingDef def,Rot4 rot)[] Facilities;
    internal Cell[] Viewing;
    internal Cell[] Path;
    internal CircuitTemplate Template;
    internal CircuitPlan Plan;
    internal bool Legacy;
    internal double Length;
    internal int Slots,Bays,Recommended,SizeX,SizeZ,Steel;
    internal float Work;
    internal bool GradeOne;
    internal readonly List<(Cell start,Cell end,SimpleColor color)> Outline=new();
    Texture2D thumbnail;
    internal static readonly string[] FacilityDefs={"RR_StartGate","RR_FinishStripe","RR_PitEntry","RR_PitBox","RR_PitExit","RR_PitGuide","RR_ServiceBay"};

    static IEnumerable<(Cell,TerrainDef)> Paint(IEnumerable<Cell> cells,string name){
        var def=TerrainDef.Named(name);return cells.Select(c=>(c,def));
    }
    internal static CircuitSet From(CircuitTemplate t,bool legacy=false){
        if(legacy && t.Id=="training-oval")t=t with {PitStart=0,PitEnd=0};
        var ribbon=new DesignRibbon(t.Design());
        var pit=t.Apron(ribbon.Cells);var gravel=t.Gravel(ribbon.Cells);
        var set=new CircuitSet{Label=CircuitLibrary.TemplateLabel(t),Design=t.Design(),Template=t,Legacy=legacy,Path=ribbon.Controls.Select(c=>c.Cell).ToArray()};
        set.Tiles=Paint(ribbon.Cells,"RR_Asphalt").Concat(Paint(pit,"RR_PitAsphalt")).Concat(Paint(gravel,"RR_Gravel")).ToArray();
        set.Viewing=t.ViewingStrip().Except(ribbon.Cells).Except(pit).Except(gravel).ToArray();
        var marks=t.Markers;var east=Rot4.East;
        var items=new List<(Cell,ThingDef,Rot4)>{(marks[0].Shift(-2,0),ThingDef.Named("RR_StartGate"),east),(marks[0],ThingDef.Named("RR_FinishStripe"),east)};
        if(pit.Count>0 && !legacy){
            var layout=t.Facilities(ribbon.Cells);
            items.Add((marks[1],ThingDef.Named("RR_PitEntry"),east));items.Add((marks[3],ThingDef.Named("RR_PitExit"),east));
            items.AddRange(layout.Guides.Select(c=>(c,ThingDef.Named("RR_PitGuide"),east)));
            items.AddRange(layout.Bays.Select(b=>(b.Parking,ThingDef.Named("RR_ServiceBay"),east)));
        }else if(pit.Count>0)items.AddRange(new[]{(marks[1],ThingDef.Named("RR_PitEntry"),east),(marks[2],ThingDef.Named("RR_PitBox"),east),(marks[3],ThingDef.Named("RR_PitExit"),east)});
        set.Facilities=items.ToArray();
        set.Length=t.PreviewMetres;set.Slots=t.RatedGrid;set.Recommended=t.Cars;
        set.Bays=items.Count(f=>f.Item2.defName=="RR_ServiceBay");
        set.Finish();
        return set;
    }
    internal static CircuitSet From(CircuitPlan plan,string label){
        if(plan?.Course==null)return null;
        var set=new CircuitSet{Label=label,Design=plan.Design,Plan=plan,Path=plan.Solved.Ribbon.Controls.Select(c=>c.Cell).ToArray()};
        set.Tiles=Paint(plan.Road,"RR_Asphalt").Concat(Paint(plan.Pit,"RR_PitAsphalt")).Concat(Paint(plan.Gravel,"RR_Gravel")).ToArray();
        set.Viewing=plan.Viewing.Except(plan.Road).Except(plan.Pit).Except(plan.Gravel).ToArray();
        set.Facilities=plan.Facilities.Select(f=>(f.Cell,ThingDef.Named(f.Def),new Rot4(f.Rotation))).ToArray();
        set.Length=plan.Course.Track.Length;set.Slots=plan.Slots;set.Recommended=plan.Course.Recommended;
        set.Bays=plan.Bays;set.GradeOne=plan.GradeOne;
        set.Finish();
        return set;
    }
    void Finish(){
        var cells=Tiles.Select(t=>t.cell).ToArray();
        if(cells.Length>0){SizeX=cells.Max(c=>c.X)-cells.Min(c=>c.X)+1;SizeZ=cells.Max(c=>c.Z)-cells.Min(c=>c.Z)+1;}
        float steel=0,work=0;
        foreach(var group in Tiles.GroupBy(t=>t.terrain)){
            steel+=group.Count()*(group.Key.CostList?.Where(c=>c.thingDef==ThingDefOf.Steel).Sum(c=>c.count)??0);
            work+=group.Count()*group.Key.GetStatValueAbstract(StatDefOf.WorkToBuild);
        }
        foreach(var f in Facilities){
            steel+=f.def.CostList?.Where(c=>c.thingDef==ThingDefOf.Steel).Sum(c=>c.count)??0;
            work+=f.def.GetStatValueAbstract(StatDefOf.WorkToBuild);
        }
        Steel=(int)steel;Work=work;
        if(Template!=null && Template.Formula && Plan==null){
            try{GradeOne=FormulaStandard.GradeOne(Template.Build(out _,out _,out _));}catch(Exception){GradeOne=false;}
        }
        Outline.Clear();
        Trace(Tiles.Where(t=>t.terrain.defName=="RR_Asphalt").Select(t=>t.cell).ToHashSet(),SimpleColor.White);
        Trace(Tiles.Where(t=>t.terrain.defName=="RR_PitAsphalt").Select(t=>t.cell).ToHashSet(),SimpleColor.Cyan);
        Trace(Tiles.Where(t=>t.terrain.defName=="RR_Gravel").Select(t=>t.cell).ToHashSet(),SimpleColor.Orange);
    }
    // Runs of exposed cell edges in half-cell units relative to the local origin.
    void Trace(HashSet<Cell> surface,SimpleColor color){
        foreach(var normal in GenAdj.CardinalDirections){
            int dx=normal.x,dz=normal.z,alongX=Math.Abs(dz),alongZ=Math.Abs(dx);
            bool Exposed(Cell c)=>surface.Contains(c) && !surface.Contains(c.Shift(dx,dz));
            foreach(var cell in surface){
                if(!Exposed(cell) || Exposed(cell.Shift(-alongX,-alongZ)))continue;
                int length=1;
                while(Exposed(cell.Shift(length*alongX,length*alongZ)))length++;
                var start=new Cell(2*cell.X+dx-alongX,2*cell.Z+dz-alongZ);
                Outline.Add((start,start.Shift(2*length*alongX,2*length*alongZ),color));
            }
        }
    }
    // V2: the centre of the bounding box of every cell the set builds or marks (road, pit, gravel,
    // spectator area and facility footprints), rounded to a cell. A file's own origin may be anywhere,
    // for example the south-west corner of an area sketch; placement binds this centre to the mouse.
    internal Cell Pivot(){
        var cells=Tiles.Select(t=>t.cell).Concat(Viewing).Concat(Facilities.SelectMany(f=>
            f.def.defName=="RR_ServiceBay"?new BayModule(f.cell,PlaceServiceBay.Module(IntVec3.Zero,f.rot).Facing).Cells():new[]{f.cell})).ToArray();
        if(cells.Length==0)return new(0,0);
        int minX=cells.Min(c=>c.X),maxX=cells.Max(c=>c.X),minZ=cells.Min(c=>c.Z),maxZ=cells.Max(c=>c.Z);
        return new((int)Math.Floor((minX+maxX)/2d),(int)Math.Floor((minZ+maxZ)/2d));
    }
    // The same set with every coordinate shifted by a whole number of cells so its pivot is the origin.
    // Decimal design coordinates keep their fractions; facility rotations are unchanged.
    internal CircuitSet Centered(){
        var p=Pivot();
        if(p.X==0 && p.Z==0)return this;
        Cell S(Cell c)=>new(c.X-p.X,c.Z-p.Z);
        var set=new CircuitSet{Label=Label,Design=Design==null?null:CircuitFile.Place(Design,-p.X,-p.Z,0,false),Template=Template,Plan=Plan,Legacy=Legacy,
            Tiles=Tiles.Select(t=>(S(t.cell),t.terrain)).ToArray(),Facilities=Facilities.Select(f=>(S(f.cell),f.def,f.rot)).ToArray(),
            Viewing=Viewing.Select(S).ToArray(),Path=Path.Select(S).ToArray(),
            Length=Length,Slots=Slots,Bays=Bays,Recommended=Recommended,GradeOne=GradeOne};
        set.Finish();set.GradeOne=GradeOne;
        return set;
    }
    internal (Cell cell,ThingDef def,Rot4 rot)? Gate=>Facilities.Select(f=>((Cell,ThingDef,Rot4)?)f).FirstOrDefault(f=>f.Value.Item2.defName=="RR_StartGate");

    internal void Draw(Placement at,Map map,IEnumerable<IntVec3> blocked=null){
        var origin=at.Center.ToVector3ShiftedWithAltitude(AltitudeLayer.MetaOverlays);
        Vector3 Edge(Cell p){
            var o=new Placement(IntVec3.Zero,at.Rotation,at.Mirror).At(p);
            return origin+new Vector3(o.X*.5f,0,o.Z*.5f);
        }
        Vector3 Point(Cell p)=>at.Map(p).ToVector3ShiftedWithAltitude(AltitudeLayer.MetaOverlays);
        foreach(var (start,end,color) in Outline)GenDraw.DrawLineBetween(Edge(start),Edge(end),color,.12f);
        if(Gate is {} g){
            var f=at.Rot(g.rot,false).FacingCell;
            var tip=at.Map(g.cell).ToVector3Shifted()+new Vector3(f.x*3,0,f.z*3);tip.y=origin.y;
            var side=new Vector3(-f.z,0,f.x);var back=new Vector3(f.x,0,f.z)*2;
            GenDraw.DrawLineBetween(tip,tip-back+side,SimpleColor.Yellow,.3f);
            GenDraw.DrawLineBetween(tip,tip-back-side,SimpleColor.Yellow,.3f);
        }
        for(int i=0;i<Path.Length;i+=3)
            GenDraw.DrawLineBetween(Point(Path[i]),Point(Path[i+3>=Path.Length?0:i+3]),SimpleColor.Yellow,.48f);
        GenDraw.DrawFieldEdges(Viewing.Select(at.Map).Where(c=>c.InBounds(map)).ToList(),Color.green);
        GenDraw.DrawFieldEdges(Facilities.Select(f=>at.Map(f.cell)).Where(c=>c.InBounds(map)).ToList(),Color.cyan);
        if(blocked!=null){
            var list=blocked.Where(c=>c.InBounds(map)).ToList();
            if(list.Count>0)GenDraw.DrawFieldEdges(list,Color.red);
        }
    }

    internal Texture2D Thumbnail(){
        if(thumbnail!=null)return thumbnail;
        const int size=96;
        var cells=Tiles;
        int minX=cells.Min(t=>t.cell.X),minZ=cells.Min(t=>t.cell.Z);
        float scale=Mathf.Min(1f,(size-4f)/Mathf.Max(SizeX,SizeZ));
        var pixels=new Color32[size*size];
        var back=new Color32(0x16,0x19,0x1C,255);
        for(int i=0;i<pixels.Length;i++)pixels[i]=back;
        int ox=(int)((size-SizeX*scale)/2),oz=(int)((size-SizeZ*scale)/2);
        foreach(var (cell,terrain) in cells){
            int x=ox+(int)((cell.X-minX)*scale),z=oz+(int)((cell.Z-minZ)*scale);
            if(x<0||z<0||x>=size||z>=size)continue;
            pixels[z*size+x]=terrain.defName switch {
                "RR_PitAsphalt"=>new Color32(0x4D,0xDC,0xC9,255),"RR_Gravel"=>new Color32(0xC8,0x9A,0x5A,255),_=>new Color32(0xE6,0xEA,0xEC,255)
            };
        }
        foreach(var f in Facilities.Where(f=>f.def.defName=="RR_StartGate")){
            int x=ox+(int)((f.cell.X-minX)*scale),z=oz+(int)((f.cell.Z-minZ)*scale);
            for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++){
                int px=x+dx,pz=z+dz;if(px>=0&&pz>=0&&px<size&&pz<size)pixels[pz*size+px]=new Color32(0xF2,0xC8,0x4B,255);
            }
        }
        thumbnail=new Texture2D(size,size,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
        thumbnail.SetPixels32(pixels);thumbnail.Apply();
        return thumbnail;
    }
}

// A saved owner token distinguishes planner orders even if a player cancels and
// later issues the same designation on the same target.
public sealed class CircuitRemoval : Designation,IExposable {
    public string Owner;
    public CircuitRemoval(){}
    internal CircuitRemoval(LocalTargetInfo target,DesignationDef def,string owner):base(target,def){Owner=owner;}
    void IExposable.ExposeData(){base.ExposeData();Scribe_Values.Look(ref Owner,"rrRevisionOrder");}
}

// Preflight and orders shared by the planner, the blueprint library and imports.
internal static class CircuitConstruction {
    internal sealed class Preflight {
        internal string Reason;
        internal readonly string Owner=Guid.NewGuid().ToString("N");
        internal int RemovalCount;
        internal IntVec3 At=IntVec3.Invalid;
        internal readonly List<IntVec3> Blocked=new();
        internal readonly List<TrackSketches.DesignSlot> Conflicts=new();
        internal bool Occupied;
        internal readonly List<(IntVec3 at,TerrainDef def)> Orders=new();
        internal readonly List<(IntVec3 at,ThingDef def,Rot4 rot)> NewFacilities=new();
        internal readonly List<Thing> Obsolete=new();
        internal readonly List<IntVec3> ObsoleteRoad=new();
        internal readonly List<(IntVec3 at,ThingDef def,Rot4 rot)> Waiting=new();
        internal int Kept;
        internal bool Ok=>Reason==null;
        internal bool ChangesExisting=>Obsolete.Count>0 || ObsoleteRoad.Count>0;
    }
    static bool Surface(string def)=>def is "RR_Asphalt" or "RR_PitAsphalt" or "RR_Gravel";
    // Cells of an existing circuit that a planner revision may rebuild in place.
    internal static HashSet<Cell> Existing(Map map,TrackDesign layout){
        var own=new HashSet<Cell>();
        if(layout==null)return own;
        HashSet<Cell> seeds;
        try{seeds=new DesignRibbon(layout).Cells;}catch(SketchError){return own;}
        bool Paved(Cell c){var at=GravelConstruction.Pos(c);return at.InBounds(map) && (Surface(at.GetTerrain(map).defName) ||
            at.GetThingList(map).Any(t=>t.def.entityDefToBuild is TerrainDef td && Surface(td.defName)));}
        foreach(var seed in seeds){
            if(own.Contains(seed) || !Paved(seed))continue;
            own.UnionWith(TrackBuilder.Connected(seed,Paved));
        }
        return own;
    }
    static Rot4 Rotation(Placement at,(Cell cell,ThingDef def,Rot4 rot) f)=>at.Rot(f.rot,f.def.defName=="RR_ServiceBay");
    static IntVec3 Anchor(Placement at,(Cell cell,ThingDef def,Rot4 rot) f){
        var p=at.Map(f.cell);
        return f.def.defName=="RR_ServiceBay"?PlaceServiceBay.Root(p,Rotation(at,f)):p;
    }
    internal static Preflight Check(Map map,TrackSketches store,CircuitSet set,Placement at,TrackSketches.DesignSlot own=null,bool keepPit=false){
        var result=new Preflight();
        var ownCells=own?.Layout!=null?Existing(map,own.Layout):new HashSet<Cell>();
        var footprint=set.Tiles.Select(t=>at.At(t.cell)).Concat(set.Viewing.Select(at.At)).ToHashSet();
        var contact=new HashSet<Cell>(footprint);
        foreach(var tile in set.Tiles.Where(t=>t.terrain.defName!="RR_Gravel")){
            var c=at.At(tile.cell);
            foreach(var d in GenAdj.CardinalDirections)contact.Add(c.Shift(d.x,d.z));
        }
        contact.ExceptWith(ownCells);
        // A revision may reuse its own spectator area.
        var ownViewing=new HashSet<Cell>();
        if(own!=null){
            var areas=map.listerBuildings.allBuildingsColonist.OfType<StartGate>().Where(g=>ownCells.Contains(new Cell(g.Position.x,g.Position.z))).Select(g=>g.ViewingId).Append(own.BlueprintViewingArea);
            foreach(int id in areas)if(ViewingArea.Resolve(map,id) is {} area)foreach(var c in area.ActiveCells)ownViewing.Add(new Cell(c.x,c.z));
        }
        result.Occupied=CircuitLibrary.PlacementConflict(map,store,footprint.Where(c=>!ownCells.Contains(c) && !ownViewing.Contains(c)).ToHashSet(),contact,out var conflicts);
        result.Conflicts.AddRange(conflicts.Where(s=>s!=own));
        if(result.Occupied || result.Conflicts.Count>0){
            foreach(var c in contact){
                var p=GravelConstruction.Pos(c);
                if(p.InBounds(map) && (p.GetTerrain(map).defName is "RR_Asphalt" or "RR_PitAsphalt" ||
                    p.GetThingList(map).Any(t=>t.def.entityDefToBuild?.defName is "RR_Asphalt" or "RR_PitAsphalt")))result.Blocked.Add(p);
            }
            // Another circuit is a conflict; rock, walls or other buildings in the footprint are a blocked cell.
            if(result.Conflicts.Count>0 || result.Blocked.Count>0)result.Reason="Conflict";
            else{
                result.Reason="Blocked";
                foreach(var c in footprint){
                    var p=GravelConstruction.Pos(c);
                    if(p.InBounds(map) && p.GetThingList(map).Any(t=>t is Building or Blueprint or Frame)){result.Blocked.Add(p);if(!result.At.IsValid)result.At=p;}
                }
                if(!result.At.IsValid)result.Reason="Conflict";
            }
        }
        var builders=new Dictionary<TerrainDef,Designator_Build>();
        foreach(var (cell,def) in set.Tiles){
            var p=at.Map(cell);
            if(!p.InBounds(map)){result.Reason??="Bounds";result.Blocked.Add(p);continue;}
            if(!builders.TryGetValue(def,out var build))builders.Add(def,build=new Designator_Build(def));
            bool mine=ownCells.Contains(at.At(cell));
            if(mine && p.GetTerrain(map)==def)continue;
            if(mine && p.GetThingList(map).Any(t=>t is Blueprint or Frame && t.def.entityDefToBuild==def))continue;
            bool free=mine?!p.GetThingList(map).Any(t=>t is Building or Blueprint or Frame && !IsFacility(t)) && !p.Fogged(map):GravelConstruction.Free(map,p);
            if(!free || p.GetTerrain(map)!=def && !build.CanDesignateCell(p) && !(mine && Surface(p.GetTerrain(map).defName))){
                result.Reason??="Blocked";if(!result.At.IsValid)result.At=p;result.Blocked.Add(p);continue;
            }
            if(p.GetTerrain(map)!=def && !p.GetThingList(map).Any(t=>t.def.entityDefToBuild==def))result.Orders.Add((p,def));
        }
        // Existing facilities of this circuit stay when unchanged; others are listed for removal.
        var existing=new List<Thing>();
        if(ownCells.Count>0)foreach(var c in ownCells){
            var p=GravelConstruction.Pos(c);
            if(!p.InBounds(map))continue;
            foreach(var t in p.GetThingList(map))if(IsFacility(t) && !existing.Contains(t))existing.Add(t);
        }
        var planned=set.Facilities.Select(f=>(anchor:Anchor(at,f),def:f.def,rot:Rotation(at,f))).ToList();
        foreach(var t in existing){
            var def=t.def.entityDefToBuild as ThingDef??t.def;
            if(planned.Any(f=>f.def==def && f.anchor==t.Position && (f.rot==t.Rotation || def.rotatable==false))){result.Kept++;continue;}
            if(keepPit && def.defName is "RR_PitEntry" or "RR_PitExit" or "RR_PitGuide" or "RR_ServiceBay" or "RR_PitBox")continue;
            result.Obsolete.Add(t);
        }
        foreach(var f in planned){
            if(existing.Any(t=>(t.def.entityDefToBuild as ThingDef??t.def)==f.def && t.Position==f.anchor && (t.Rotation==f.rot || !f.def.rotatable)))continue;
            var rect=GenAdj.OccupiedRect(f.anchor,f.rot,f.def.Size).Cells.ToList();
            if(rect.Any(c=>!c.InBounds(map))){result.Reason??="Bounds";result.Blocked.AddRange(rect);continue;}
            bool CellFree(IntVec3 c){
                if(ownCells.Contains(new Cell(c.x,c.z)))return !c.Fogged(map) && !c.GetThingList(map).Any(t=>t is Building or Blueprint or Frame && !result.Obsolete.Contains(t));
                return GravelConstruction.Free(map,c) || set.Tiles.Any(x=>at.Map(x.cell)==c) && !c.GetThingList(map).Any(t=>t is Building or Blueprint or Frame) && !c.Fogged(map);
            }
            if(!rect.All(CellFree)){result.Reason??="Blocked";if(!result.At.IsValid)result.At=f.anchor;result.Blocked.AddRange(rect);continue;}
            if(rect.Any(c=>c.GetThingList(map).Any(t=>result.Obsolete.Contains(t))))result.Waiting.Add(f);
            else result.NewFacilities.Add(f);
        }
        // Obsolete road of this circuit would join the new surface; it is removed after confirmation.
        if(ownCells.Count>0){
            var target=set.Tiles.Select(t=>at.At(t.cell)).ToHashSet();
            foreach(var c in ownCells){
                if(target.Contains(c))continue;
                var p=GravelConstruction.Pos(c);
                if(!p.InBounds(map))continue;
                string terrain=p.GetTerrain(map).defName;
                if(terrain=="RR_PitAsphalt" && keepPit)continue;
                if(terrain is "RR_Asphalt" or "RR_PitAsphalt")result.ObsoleteRoad.Add(p);
            }
        }
        return result;
    }
    internal static bool CircuitObject(Thing t)=>IsFacility(t) || t.def.entityDefToBuild is TerrainDef td && Surface(td.defName);
    static bool IsFacility(Thing t)=>Array.IndexOf(CircuitSet.FacilityDefs,(t.def.entityDefToBuild as ThingDef??t.def).defName)>=0;

    internal static string Describe(Preflight p){
        if(p.Reason=="Conflict")return "RR_LayoutConflict".Translate();
        if(p.Reason=="Bounds")return "RR_PlannerOutside".Translate();
        if(p.Reason!=null)return "RR_LibraryBlocked".Translate(p.At.x,p.At.z);
        return null;
    }

    // Orders blueprints (or builds directly in god mode) and records them on a design slot.
    // On any failure everything placed by this call is removed again.
    internal static bool Execute(Map map,TrackSketches store,CircuitSet set,Placement at,Preflight check,bool direct,
        Action<Area_Allowed,List<(IntVec3,BuildableDef)>> publish){
        var placed=new List<Thing>();
        var previous=new List<(IntVec3 cell,TerrainDef top,TerrainDef under,ColorDef color)>();
        var detached=new List<(Thing thing,IntVec3 at,Rot4 rot,List<Designation> orders)>();
        void Snapshot(IntVec3 p)=>previous.Add((p,map.terrainGrid.TerrainAtIgnoreTemp(map.cellIndices.CellToIndex(p)),map.terrainGrid.UnderTerrainAt(p),map.terrainGrid.ColorAt(p)));
        var designated=new List<Designation>();
        Area_Allowed area=null;
        try{
            foreach(var (p,def) in check.Orders){
                if(!direct){CircuitLibrary.PlaceOrder(map,def,p,Rot4.North,placed);continue;}
                Snapshot(p);
                map.terrainGrid.SetTerrain(p,def);
                if(p.GetTerrain(map)!=def)throw new InvalidOperationException(def.defName+" "+p);
            }
            foreach(var (p,def,rot) in check.NewFacilities){
                if(!direct){CircuitLibrary.PlaceOrder(map,def,p,rot,placed);continue;}
                if(!GenConstruct.CanPlaceBlueprintAt(def,p,rot,map,true))throw new InvalidOperationException(def.defName+" "+p);
                var building=ThingMaker.MakeThing(def);
                building.SetFactionDirect(Faction.OfPlayer);
                placed.Add(building);
                GenSpawn.Spawn(building,p,map,rot);
            }
            foreach(var t in check.Obsolete){
                if(direct){
                    detached.Add((t,t.Position,t.Rotation,map.designationManager.AllDesignationsOn(t).ToList()));
                    t.DeSpawn();continue;
                }
                if(t is Blueprint or Frame)continue; // Cancel only after the replacement orders commit.
                if(map.designationManager.DesignationOn(t,DesignationDefOf.Deconstruct)==null){
                    var d=new CircuitRemoval(t,DesignationDefOf.Deconstruct,check.Owner);map.designationManager.AddDesignation(d);designated.Add(d);
                }
            }
            foreach(var p in check.ObsoleteRoad){
                if(direct){Snapshot(p);map.terrainGrid.RemoveTopLayer(p,false);continue;}
                if(map.designationManager.DesignationAt(p,DesignationDefOf.RemoveFloor)==null){
                    var d=new CircuitRemoval(p,DesignationDefOf.RemoveFloor,check.Owner);map.designationManager.AddDesignation(d);designated.Add(d);
                }
            }
            foreach(var (p,def,rot) in direct?check.Waiting:Enumerable.Empty<(IntVec3,ThingDef,Rot4)>()){
                if(!GenConstruct.CanPlaceBlueprintAt(def,p,rot,map,true))throw new InvalidOperationException(def.defName+" "+p);
                var building=ThingMaker.MakeThing(def);
                building.SetFactionDirect(Faction.OfPlayer);
                placed.Add(building);
                GenSpawn.Spawn(building,p,map,rot);
            }
            var spectators=set.Viewing.Select(at.Map).Where(c=>ViewingArea.Safe(map,c)).ToList();
            if(spectators.Count>0 && map.areaManager.TryMakeNewAllowed(out area)){
                area.SetLabel(set.Label+" · "+"RR_LibraryViewing".Translate());
                foreach(var c in spectators)area[c]=true;
            }
            var orders=check.Orders.Select(o=>(o.at,(BuildableDef)o.def)).Concat(check.NewFacilities.Concat(direct?check.Waiting:Enumerable.Empty<(IntVec3 at,ThingDef def,Rot4 rot)>()).Select(f=>(f.at,(BuildableDef)f.def))).ToList();
            check.RemovalCount=designated.Count+(direct?0:check.Obsolete.Count(t=>t is Blueprint or Frame));
            publish(area,orders);
        }catch(Exception ex){
            area?.Delete();
            foreach(var order in placed)if(order.Spawned)order.Destroy();
            foreach(var (p,top,under,color) in previous.AsEnumerable().Reverse()){
                if(under==null && map.terrainGrid.UnderTerrainAt(p)!=null)map.terrainGrid.RemoveTopLayer(p,false);
                map.terrainGrid.SetTerrain(p,top);
                if(under!=null && map.terrainGrid.UnderTerrainAt(p)!=under)map.terrainGrid.SetUnderTerrain(p,under);
                if(map.terrainGrid.ColorAt(p)!=color)map.terrainGrid.SetTerrainColor(p,color);
            }
            foreach(var item in detached){
                if(!item.thing.Spawned)GenSpawn.Spawn(item.thing,item.at,map,item.rot,respawningAfterLoad:true);
                foreach(var order in item.orders)if(!map.designationManager.AllDesignations.Contains(order))map.designationManager.AddDesignation(order);
            }
            foreach(var d in designated)if(map.designationManager.AllDesignations.Contains(d))map.designationManager.RemoveDesignation(d);
            Log.Error("[RimRacing] Circuit placement: "+ex);
            Messages.Message("RR_PresetBlocked".Translate(),MessageTypeDefOf.RejectInput,false);
            return false;
        }
        // All potentially failing placements and publication have succeeded.
        foreach(var item in detached)item.thing.Destroy();
        if(!direct)foreach(var t in check.Obsolete)if(t is Blueprint or Frame)t.Destroy(DestroyMode.Cancel);
        return true;
    }
}
