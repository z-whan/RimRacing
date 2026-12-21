using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed partial class StartGate {
    internal int PaintMask;
    internal int? PaintPreview;
    TrafficCourse paintedCourse;
    int paintedMask;
    bool paintedFar;
    Mesh[] paintMeshes;
    // The optional renderer borrows the two original strips. The gate owns its derived mesh
    // and retires it with the originals on previews, zoom changes and despawn.
    Mesh kerbRelief;
    public delegate bool KerbRenderer(IntVec3 origin,Mesh red,Mesh white,Color redTint,Color whiteTint,ref Mesh relief);
    public static KerbRenderer RenderKerbs { private get; set; }
    // V2: smooth road edges. Visual only and cached until the course, nearby terrain or the setting changes.
    TrafficCourse edgeCourse;
    int edgeSetting=-1;
    bool edgeTerrainDirty;
    // Polygons per map cell, printed by SectionLayer_CircuitEdges with the terrain's own materials.
    internal Dictionary<IntVec3,List<(Material mat,V[] poly)>> EdgePieces;
    internal int EdgeMeshCount=>EdgePieces?.Sum(p=>p.Value.Count)??0;
    void ClearMarkings(){
        if(paintMeshes!=null)foreach(var mesh in paintMeshes)if(mesh!=null)UnityEngine.Object.Destroy(mesh);
        if(kerbRelief!=null)UnityEngine.Object.Destroy(kerbRelief);
        kerbRelief=null;paintMeshes=null;paintedCourse=null;
    }
    internal void ClearPaint(){
        ClearMarkings();
        ClearEdges();
    }
    void ClearEdges(){
        bool had=EdgePieces!=null;
        EdgePieces=null;edgeCourse=null;edgeSetting=-1;
        if(had && Spawned)Map.mapDrawer.WholeMapChanged((ulong)MapMeshFlagDefOf.Terrain);
    }
    // Terrain beside the road (a fill or mask cell) changes how the edge looks, not the circuit.
    void NoteEdgeTerrain(Cell cell){
        if(EdgePieces==null)return;
        for(int dx=-2;dx<=2;dx++)for(int dz=-2;dz<=2;dz++)
            if(roadCells.Contains(cell.Shift(dx,dz))){edgeTerrainDirty=true;return;}
    }
    // V3.2: the start gate of an away Grand Prix venue is not a colony circuit and is never certified. It decorates
    // the venue's own layout instead, which lies in template coordinates around Map.Center (PackManager.RaceOrigin).
    internal const int VenueMask=15;
    internal int PaintLayerCount=>paintMeshes?.Count(m=>m!=null)??0;
    (TrafficCourse course,HashSet<Cell> road,IntVec3 origin,int mask) DecorSource(){
        if(Spawned && Map.Parent is AwayVenue venue && Faction!=Faction.OfPlayer){
            var d=venue.Decor;
            return (d.course,d.road,Map.Center,d.course==null?0:VenueMask);
        }
        if(Spawned)Refresh();
        return (Track==null?null:Traffic,roadCells,IntVec3.Zero,PaintPreview??PaintMask);
    }
    void DrawEdges(TrafficCourse course,HashSet<Cell> road,IntVec3 origin){
        if(course==null || !CircuitEdges.Enabled){if(EdgePieces!=null)ClearEdges();return;}
        CircuitEdges.SyncMaterials();
        if(course!=edgeCourse || edgeSetting!=CircuitEdges.Version || edgeTerrainDirty){
            edgeCourse=course;edgeSetting=CircuitEdges.Version;edgeTerrainDirty=false;
            EdgePieces=CircuitEdges.Build(course,Map,road,origin);
            // Terrain sections print the edge pieces; only this rebuild marks them dirty.
            Map.mapDrawer.WholeMapChanged((ulong)MapMeshFlagDefOf.Terrain);
        }
    }
    internal void DrawPaint(){
        var (course,road,origin,mask)=DecorSource();
        DrawEdges(course,road,origin);
        if(mask==0){if(paintMeshes!=null)ClearMarkings();return;}
        if(course==null){ClearPaint();return;}
        // Lines a few pixels wide shimmer when zoomed out: a second, slightly wider set is used there.
        bool far=Find.CameraDriver.CurrentZoom>=CameraZoomRange.Far;
        if(course!=paintedCourse || mask!=paintedMask || far!=paintedFar){
            ClearMarkings();
            paintedCourse=course;paintedMask=mask;paintedFar=far;
            paintMeshes=CircuitPaint.Build(course,mask,far);
        }
        var colors=CircuitPaint.Colors;
        bool raised=paintMeshes[1]!=null && RenderKerbs?.Invoke(origin,paintMeshes[1],paintMeshes[2],colors[1],colors[2],ref kerbRelief)==true;
        for(int i=0;i<paintMeshes.Length;i++)if(paintMeshes[i]!=null && !(raised && i is 1 or 2))
            Graphics.DrawMesh(paintMeshes[i],new Vector3(origin.x,AltitudeLayer.FloorEmplacement.AltitudeFor()+.005f*i,origin.z),Quaternion.identity,
                SolidColorMaterials.SimpleSolidColorMaterial(colors[i],false),0);
    }
}

// A smooth visual edge for the paved road. The raster surface stays authoritative for building,
// pathing, certification and physics: slivers of paved cells outside the smooth edge are covered
// with the neighbouring ground, notches inside it with asphalt.
internal static class CircuitEdges {
    internal static int Version {get;private set;}
    internal static bool Enabled=>RimRacingMod.Audio?.SmoothCircuitEdges??true;
    internal static void SettingsChanged(){
        Version++;
        if(Current.ProgramState==ProgramState.Playing)foreach(var map in Find.Maps)map.mapDrawer.WholeMapChanged((ulong)MapMeshFlagDefOf.Terrain);
    }
    // Terrain shaders draw by render queue, so a notch filled with asphalt must sort above the ground around it.
    static readonly Dictionary<Material,Material> raised=new();
    internal static Material Raised(Material mat){
        if(!raised.TryGetValue(mat,out var copy)){
            // Fading ground shaders take their soft border from the vertex layout of whole cells;
            // a clipped piece uses the hard terrain shader with the same texture and tint instead.
            copy=mat.shader==ShaderDatabase.TerrainHard?new Material(mat):new Material(ShaderDatabase.TerrainHard){mainTexture=mat.mainTexture,color=mat.color};
            copy.name=mat.name+"_RREdge";copy.renderQueue=2390;raised[mat]=copy;
        }
        return copy;
    }
    // A ground style can change the source texture in place, e.g. soil becomes grass
    // in IsoRim. Keep the clipped pieces in step without rebuilding terrain sections.
    static int lastSync=-8;
    internal static void SyncMaterials(){
        int frame=Time.frameCount;
        if(frame-lastSync<8)return;
        lastSync=frame;
        foreach(var (source,copy) in raised){
            if(source==null || copy==null)continue;
            var tex=source.mainTexture;
            // Ignore the temporary 1x1 sampler while anisotropic filtering changes.
            if(tex!=null && (tex.width>1 || tex.height>1) && tex!=copy.mainTexture)copy.mainTexture=tex;
            if(source.color!=copy.color)copy.color=source.color;
        }
    }
    const double Reach=.9,PavementReach=1.55,Bias=.06;
    const int Window=6;
    internal static double[] SmoothWidths(Circuit track,int count,int side){
        var raw=new double[count];
        for(int i=0;i<count;i++){var st=track.Sample(i*track.Length/count);raw[i]=side>0?st.LeftWidth:st.RightWidth;}
        var smooth=new double[count];
        for(int i=0;i<count;i++){
            double sum=0,weight=0;
            for(int j=-Window;j<=Window;j++){double w=Window+1-Math.Abs(j);sum+=raw[(i+j+count)%count]*w;weight+=w;}
            smooth[i]=sum/weight;
        }
        return smooth;
    }
    static List<V> Clip(List<V> poly,V a,V b){
        var result=new List<V>(poly.Count+2);
        var edge=b-a;
        for(int i=0;i<poly.Count;i++){
            var cur=poly[i];var prev=poly[(i+poly.Count-1)%poly.Count];
            double cc=edge.Cross(cur-a),cp=edge.Cross(prev-a);
            if(cc>=0){
                if(cp<0)result.Add(prev+(cur-prev)*(cp/(cp-cc)));
                result.Add(cur);
            }else if(cp>=0)result.Add(prev+(cur-prev)*(cp/(cp-cc)));
        }
        return result;
    }
    static double Area(IReadOnlyList<V> p){double a=0;for(int i=0;i<p.Count;i++)a+=p[i].Cross(p[(i+1)%p.Count]);return a/2;}
    // Course coordinates plus origin give map cells (origin is zero for colony circuits).
    internal static Dictionary<IntVec3,List<(Material,V[])>> Build(TrafficCourse course,Map map,HashSet<Cell> road,IntVec3 origin=default){
        var track=course.Track;var pit=course.Pit;
        int count=Math.Max(8,(int)Math.Ceiling(track.Length/.5));
        var samples=Enumerable.Range(0,count).Select(i=>track.Sample(i*track.Length/count)).ToArray();
        var branch=new List<V>();
        if(pit!=null)for(double s=pit.Entry;s<=pit.Exit;s+=.45)branch.Add(pit.Frame(s).P);
        var pieces=new Dictionary<IntVec3,List<(Material,V[])>>();
        var asphalt=TerrainDef.Named("RR_Asphalt");
        void Add(IntVec3 cell,Material mat,List<V> poly){
            if(poly.Count<3 || Math.Abs(Area(poly))<1e-4)return;
            if(!pieces.TryGetValue(cell,out var list))pieces[cell]=list=new();
            var shift=new V(origin.x,origin.z);
            list.Add((mat,poly.Select(p=>p+shift).ToArray()));
        }
        bool Other(TerrainDef t)=>t.defName is "RR_Asphalt" or "RR_PitAsphalt";
        bool Fillable(IntVec3 c){
            var t=c.GetTerrain(map);
            return !Other(t) && t.passability!=Traversability.Impassable && !t.IsWater &&
                c.GetEdifice(map)?.def.passability!=Traversability.Impassable;
        }
        foreach(int side in new[]{-1,1}){
            var width=SmoothWidths(track,count,side);
            var edge=new V[count];var normal=new V[count];
            for(int i=0;i<count;i++){
                normal[i]=samples[i].Forward.Left*side;
                edge[i]=samples[i].Position+normal[i]*(width[i]+Bias);
            }
            for(int i=0;i<count;i++){
                int a=i,b=(i+1)%count;
                var mid=(edge[a]+edge[b])*.5;
                if(branch.Any(p=>(mid-p).Norm<1.6))continue;
                var outward=new List<V>{edge[a],edge[b],edge[b]+normal[b]*Reach,edge[a]+normal[a]*Reach};
                // A vanilla soft terrain corner can reach diagonally across an asphalt cell.
                // Cover that blend on existing pavement only. Never widen the fill off the road.
                List<V> Inside(double reach){
                    var poly=new List<V>{edge[a]-normal[a]*reach,edge[b]-normal[b]*reach,edge[b],edge[a]};
                    if(Area(poly)<0)poly.Reverse();
                    return poly;
                }
                var inward=Inside(Reach);
                var pavement=Inside(PavementReach);
                if(Area(outward)<0)outward.Reverse();
                // The ground beside this stretch: the first non-paved cell outward (raster steps can reach a cell out).
                TerrainDef ground=null;
                foreach(double d in new[]{1.35,2.1,2.9,3.7}){
                    var near=(mid+normal[a]*d).Cell;var nearCell=new IntVec3(near.X+origin.x,0,near.Z+origin.z);
                    if(!nearCell.InBounds(map))break;
                    var t=nearCell.GetTerrain(map);
                    if(!Other(t)){ground=t;break;}
                }
                bool mask=ground!=null && !ground.IsWater && ground.DrawMatSingle!=null;
                double minX=Math.Min(outward.Min(p=>p.X),pavement.Min(p=>p.X)),maxX=Math.Max(outward.Max(p=>p.X),pavement.Max(p=>p.X));
                double minZ=Math.Min(outward.Min(p=>p.Z),pavement.Min(p=>p.Z)),maxZ=Math.Max(outward.Max(p=>p.Z),pavement.Max(p=>p.Z));
                for(int x=(int)Math.Floor(minX);x<=(int)Math.Floor(maxX);x++)for(int z=(int)Math.Floor(minZ);z<=(int)Math.Floor(maxZ);z++){
                    var c=new IntVec3(x+origin.x,0,z+origin.z);if(!c.InBounds(map))continue;
                    var cell=new Cell(x,z);
                    var square=new List<V>{new(x,z),new(x+1,z),new(x+1,z+1),new(x,z+1)};
                    if(road.Contains(cell)){
                        // Paved cells: ground over the steps outside the edge, and clean asphalt inside it
                        // so the vanilla soft border does not show through along the smooth line.
                        var inner=square;
                        for(int k=0;k<pavement.Count && inner.Count>0;k++)inner=Clip(inner,pavement[k],pavement[(k+1)%pavement.Count]);
                        Add(c,Raised(asphalt.DrawMatSingle),inner);
                        if(!mask)continue;
                        var poly=square;
                        for(int k=0;k<outward.Count && poly.Count>0;k++)poly=Clip(poly,outward[k],outward[(k+1)%outward.Count]);
                        Add(c,Raised(ground.DrawMatSingle),poly);
                    }else if(Fillable(c)){
                        var poly=square;
                        for(int k=0;k<inward.Count && poly.Count>0;k++)poly=Clip(poly,inward[k],inward[(k+1)%inward.Count]);
                        Add(c,Raised(asphalt.DrawMatSingle),poly);
                    }
                }
            }
        }
        return pieces;
    }
}

static class ThingDefOf_RR {
    static ThingDef gate;
    internal static ThingDef StartGate=>gate??=ThingDef.Named("RR_StartGate");
}

// Prints the smooth edge pieces into the terrain pass of each map section, like vanilla terrain.
public sealed class SectionLayer_CircuitEdges : SectionLayer {
    public SectionLayer_CircuitEdges(Section section):base(section){relevantChangeTypes=(ulong)MapMeshFlagDefOf.Terrain;}
    public override void Regenerate(){
        ClearSubMeshes(MeshParts.All);
        if(!CircuitEdges.Enabled)return;
        var rect=section.CellRect;
        float y=AltitudeLayer.Terrain.AltitudeFor()+.012f;
        foreach(var gate in Map.listerThings.ThingsOfDef(ThingDefOf_RR.StartGate).OfType<StartGate>()){
            var pieces=gate.EdgePieces;if(pieces==null)continue;
            foreach(var c in rect){
                if(!pieces.TryGetValue(c,out var list))continue;
                foreach(var (mat,poly) in list){
                    var sm=GetSubMesh(mat);int n=sm.verts.Count;
                    foreach(var p in poly){sm.verts.Add(new((float)p.X,y,(float)p.Z));sm.colors.Add(new Color32(255,255,255,255));}
                    // Clipped polygons run anticlockwise in x/z; seen from the top-down camera the front face is clockwise.
                    for(int k=1;k+1<poly.Length;k++){sm.tris.Add(n);sm.tris.Add(n+k+1);sm.tris.Add(n+k);}
                }
            }
        }
        FinalizeMesh(MeshParts.All);
    }
}

// Program-generated markings. Layer bits: 1 white edge lines, 2 kerbs, 4 starting grid, 8 pit lane.
internal static class CircuitPaint {
    internal static readonly Color White=new(.92f,.91f,.88f),Red=new(184/255f,50/255f,43/255f),KerbWhite=new(.86f,.85f,.82f),Yellow=new(.93f,.76f,.20f);
    internal static readonly Color[] Colors={White,Red,KerbWhite,Yellow};
    const double StripeLength=1.0,MinKerb=3.2,KerbGap=1.6,Taper=.8;
    internal static Mesh[] Build(TrafficCourse c,int mask,bool far=false){
        var verts=Enumerable.Range(0,Colors.Length).Select(_=>new List<Vector3>()).ToArray();
        var tris=Enumerable.Range(0,Colors.Length).Select(_=>new List<int>()).ToArray();
        void Quad(V a,V b,V d,V e,int color){
            var v=verts[color];int n=v.Count;
            foreach(var p in new[]{a,b,d,e})v.Add(new((float)p.X,0,(float)p.Z));
            var t=tris[color];t.Add(n);t.Add(n+1);t.Add(n+2);t.Add(n+2);t.Add(n+3);t.Add(n);
        }
        double lineScale=far?1.6:1;
        void Line(V a,V b,double width,int color=0){
            if((b-a).Norm<1e-6)return;
            var w=(b-a).Unit.Left*(width*lineScale*.5);Quad(a-w,a+w,b+w,b-w,color);
        }
        var track=c.Track;var pit=c.Pit;
        int count=Math.Max(8,(int)Math.Ceiling(track.Length/.5));
        double step=track.Length/count;
        var branch=new List<V>();
        if(pit!=null)for(double s=pit.Entry;s<=pit.Exit;s+=.45)branch.Add(pit.Frame(s).P);
        var samples=Enumerable.Range(0,count).Select(i=>track.Sample(i*step)).ToArray();
        // Signed turn rate over about four metres, as the kerb placement has used since 9A.2.
        int span=Math.Max(2,(int)Math.Round(2.6/step));
        var turn=new double[count];
        for(int i=0;i<count;i++){
            var f=samples[(i+count-span)%count].Forward;var g=samples[(i+span)%count].Forward;
            turn[i]=Math.Atan2(f.Cross(g),f.Dot(g))/(2*span*step);
        }
        foreach(int side in new[]{-1,1}){
            var width=CircuitEdges.SmoothWidths(track,count,side);
            var edge=new V[count];var normal=new V[count];
            for(int i=0;i<count;i++){normal[i]=samples[i].Forward.Left*side;edge[i]=samples[i].Position+normal[i]*width[i];}
            V Edge(int index,double inset)=>edge[index]-normal[index]*inset;
            var skip=new bool[count];
            for(int i=0;i<count;i++)skip[i]=branch.Any(p=>(edge[i]-p).Norm<1.22);
            double lineEdge=far?.25:.29;
            if((mask&1)!=0){
                // One continuous strip with shared vertices: no cracks or overlaps at the joints.
                double inner=far?.46:.42,outer=lineEdge;
                for(int i=0;i<count;i++){
                    int a=i,b=(i+1)%count;
                    if(skip[a] || skip[b])continue;
                    if(side>0)Quad(Edge(a,inner),Edge(a,outer),Edge(b,outer),Edge(b,inner),0);
                    else Quad(Edge(a,outer),Edge(a,inner),Edge(b,inner),Edge(b,outer),0);
                }
            }
            if((mask&2)!=0){
                var on=new bool[count];
                for(int i=0;i<count;i++){
                    double previous=turn[(i+count-(int)Math.Round(4.5/step))%count];
                    on[i]=!skip[i] && (side*turn[i]>.025 || side*previous<-.03 && Math.Abs(turn[i])<Math.Abs(previous)*.72);
                }
                Kerbs(on,skip,step,KerbRun);
                void KerbRun(int start,int length){
                    // Arc length along the kerb's own centre line, so both sides of a corner get equal stripes.
                    var arc=new double[length+1];
                    for(int k=1;k<=length;k++)arc[k]=arc[k-1]+(Edge((start+k)%count,.06)-Edge((start+k-1)%count,.06)).Norm;
                    double total=arc[length];
                    int stripes=Math.Max(2,(int)Math.Round(total/StripeLength));
                    double stripe=total/stripes;
                    double Inset(double at,bool outerSide){
                        double t=Math.Clamp(Math.Min(at,total-at)/Taper,0,1);
                        // Meet the painted line exactly at either zoom. A gap here aliases to black dots.
                        double full=outerSide?-.16:(mask&1)!=0?lineEdge:.28;
                        return outerSide?.06+(full-.06)*(.25+.75*t):full;
                    }
                    V At(double s,double inset){
                        int k=Math.Clamp(Array.BinarySearch(arc,s) is int found && found>=0?found:~found-1,0,length-1);
                        double f=arc[k+1]>arc[k]?(s-arc[k])/(arc[k+1]-arc[k]):0;
                        var p=Edge((start+k)%count,inset);var q=Edge((start+k+1)%count,inset);
                        return p+(q-p)*Math.Clamp(f,0,1);
                    }
                    for(int n=0;n<stripes;n++){
                        int color=n%2==0?1:2;
                        double from=n*stripe,to=(n+1)*stripe;
                        var cuts=new List<double>{from};
                        for(int k=1;k<length;k++)if(arc[k]>from && arc[k]<to)cuts.Add(arc[k]);
                        cuts.Add(to);
                        for(int k=0;k+1<cuts.Count;k++){
                            double s0=cuts[k],s1=cuts[k+1];
                            var a0=At(s0,Inset(s0,false));var a1=At(s0,Inset(s0,true));
                            var b0=At(s1,Inset(s1,false));var b1=At(s1,Inset(s1,true));
                            if(side>0)Quad(a0,a1,b1,b0,color);else Quad(a1,a0,b0,b1,color);
                        }
                    }
                }
            }
        }
        if((mask&4)!=0)foreach(var slot in c.Slots)GridSlot(slot.Pose,track.BodyWidth,track.BodyLength);
        void GridSlot(BodyPose pose,double w,double l){
            // Modern grid box: a front bar with two short rearward legs and a yellow front-wheel line. No numbers.
            V f=pose.F,n=pose.F.Left,p=pose.P;
            double half=Math.Max(.55,w*.78);
            var front=p+f*(l*.5+.22);
            Line(front-n*half,front+n*half,.12);
            Line(front-n*half+f*.06,front-n*half-f*.78,.10);
            Line(front+n*half+f*.06,front+n*half-f*.78,.10);
            var wheels=p+f*(l*.5-.48);
            Line(wheels-n*(w*.42),wheels+n*(w*.42),.09,3);
        }
        if((mask&8)!=0 && pit!=null)DrawPit(pit);
        void DrawPit(Core.PitLane lane){
            const double half=.91;
            int steps=Math.Max(2,(int)Math.Ceiling((lane.Exit-lane.Entry)/.5));
            var frames=Enumerable.Range(0,steps+1).Select(i=>lane.Frame(lane.Entry+(lane.Exit-lane.Entry)*i/steps)).ToArray();
            var onTrack=frames.Select(f=>track.Surface.Contains(f.P.Cell)).ToArray();
            int bayside=0;double firstBay=double.MaxValue,lastBay=double.MinValue;
            if(lane.Modular && lane.Bays.Count>0){
                foreach(var bay in lane.Bays){
                    var frame=lane.Frame(bay.Station);
                    bayside=Math.Sign((bay.Parked.P-frame.P).Dot(frame.F.Left));
                    firstBay=Math.Min(firstBay,bay.Station);lastBay=Math.Max(lastBay,bay.Station);
                }
                firstBay-=3.2;lastBay+=3.2;
            }
            for(int i=1;i<frames.Length;i++){
                var a=frames[i-1];var b=frames[i];
                double s=lane.Entry+(lane.Exit-lane.Entry)*i/steps;
                foreach(int side in new[]{-1,1}){
                    var pa=a.P+a.F.Left*(side*half);var pb=b.P+b.F.Left*(side*half);
                    if(onTrack[i] || onTrack[i-1]){
                        // Diverging and merging: a dashed guide where the lane still overlaps the circuit.
                        if(i%4<2)Line(pa,pb,.10);
                        continue;
                    }
                    // The fast lane / service zone boundary is dashed alongside the bays.
                    if(side==bayside && s>=firstBay && s<=lastBay){if(i%3<2)Line(pa,pb,.10);}
                    else Line(pa,pb,.12);
                }
            }
            // Direction arrows near the entry and exit, kept clear of service boxes.
            void Arrow(BodyPose at){
                V f=at.F,n=at.F.Left,tip=at.P+f*.55;
                Line(tip-f*.9,tip,.14);Line(tip,tip-f*.6+n*.42,.14);Line(tip,tip-f*.6-n*.42,.14);
            }
            int firstOff=Array.IndexOf(onTrack,false),lastOff=Array.LastIndexOf(onTrack,false);
            if(firstOff>=0){
                foreach(int at in new[]{Math.Min(lastOff,firstOff+6),Math.Max(firstOff,lastOff-6)}){
                    double s=lane.Entry+(lane.Exit-lane.Entry)*at/steps;
                    if(lane.Modular && lane.Bays.Any(bay=>Math.Abs(bay.Station-s)<3.5))continue;
                    if(!lane.Modular && Math.Abs(lane.Box-s)<3)continue;
                    Arrow(frames[at]);
                }
            }
            if(!lane.Modular){
                // Legacy shared service box.
                var box=lane.Frame(lane.Box);
                V f=box.F*1.65,n=box.F.Left*.72,p=box.P;
                Line(p-f-n,p+f-n,.10);Line(p+f-n,p+f+n,.10);Line(p+f+n,p-f+n,.10);Line(p-f+n,p-f-n,.10);
            }
        }
        return Enumerable.Range(0,Colors.Length).Select(i=>{
            if(verts[i].Count==0)return null;
            var m=new Mesh();m.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices=verts[i].ToArray();m.triangles=tris[i].ToArray();m.RecalculateBounds();return m;
        }).ToArray();
    }
    // Contiguous kerb runs on a closed loop: short gaps are bridged, short or isolated pieces dropped.
    internal static void Kerbs(bool[] on,bool[] blocked,double step,Action<int,int> run){
        int count=on.Length;
        var state=(bool[])on.Clone();
        int gap=(int)Math.Round(KerbGap/step),minimum=(int)Math.Ceiling(MinKerb/step);
        if(state.All(x=>x) || state.All(x=>!x)){if(state.All(x=>x))run(0,count-1);return;}
        int origin=Array.IndexOf(state,false);
        // Bridge gaps.
        for(int k=0;k<count;){
            int i=(origin+k)%count;
            if(state[i]){k++;continue;}
            int len=0;while(len<count && !state[(i+len)%count])len++;
            bool before=state[(i+count-1)%count],after=state[(i+len)%count];
            bool clear=Enumerable.Range(0,len).All(j=>!blocked[(i+j)%count]);
            if(before && after && len<=gap && clear)for(int j=0;j<len;j++)state[(i+j)%count]=true;
            k+=len;
        }
        if(state.All(x=>x)){run(0,count-1);return;}
        origin=Array.IndexOf(state,false);
        for(int k=0;k<count;){
            int i=(origin+k)%count;
            if(!state[i]){k++;continue;}
            int len=0;while(len<count && state[(i+len)%count])len++;
            if(len>=minimum)run(i,len);
            k+=len;
        }
    }
}
