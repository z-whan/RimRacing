using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal static class ViewingArea {
    internal const int WarningDistance=12;
    internal static Area_Allowed Resolve(Map map,int id)=>id<0?null:map.areaManager.AllAreas.OfType<Area_Allowed>().FirstOrDefault(a=>a.ID==id);
    internal static bool Safe(Map map,IntVec3 c)=>c.InBounds(map) && c.Standable(map) && !Underpass.Road(map,c);
    internal static bool Usable(Map map,Area_Allowed area)=>area!=null && area.Map==map && map.areaManager.AllAreas.Contains(area) && area.TrueCount>0 && area.ActiveCells.Any(c=>Safe(map,c));
    internal static bool Distant(StartGate gate,Area_Allowed area){
        if(gate.Pavement==null || !Usable(gate.Map,area))return false;
        // Bound the work by the track perimeter, independent of the allowed area's size.
        foreach(var road in gate.Pavement){
            var origin=new IntVec3(road.X,0,road.Z);
            foreach(var cell in GenRadial.RadialCellsAround(origin,WarningDistance,true))
                if(cell.InBounds(gate.Map) && area[cell] && Safe(gate.Map,cell))return false;
        }
        return true;
    }
    internal static bool ClaimedByOther(StartGate gate,Area_Allowed area)=>area!=null &&
        (gate.Map.listerBuildings.allBuildingsColonist.OfType<StartGate>().Any(g=>g!=gate && g.ViewingId==area.ID) ||
         gate.Map.GetComponent<TrackSketches>().Designs.Any(s=>s.BlueprintViewingArea==area.ID && s.Layout?.Id!=gate.DesignId));
    internal static string AssignmentProblem(StartGate gate,Area_Allowed area){
        if(area==null)return null;
        if(area.Map!=gate.Map || ClaimedByOther(gate,area))return "RR_ViewClaimed";
        if(gate.ViewingId==area.ID || gate.Map.GetComponent<TrackSketches>().Designs
            .Any(s=>s.BlueprintViewingArea==area.ID && s.Layout?.Id==gate.DesignId))return null;
        // Arbitrary vanilla allowed areas only become spectator facilities when selected.
        // Resolve proximity on that action, using the completed roads of certified gates.
        if(gate.Map.listerBuildings.allBuildingsColonist.OfType<StartGate>()
            .Any(g=>g!=gate && g.Track!=null && !g.IsDistantViewing(area)))
            return gate.Track!=null && !gate.IsDistantViewing(area)?"RR_ViewAmbiguous":"RR_ViewClaimed";
        return null;
    }
    internal static void Warn(StartGate gate,Area_Allowed area){
        if(Distant(gate,area))Messages.Message("RR_ViewFar".Translate(area.Label,WarningDistance),gate,MessageTypeDefOf.CautionInput,false);
    }
    internal static void Picker(Rect row,StartGate gate,Area_Allowed selected,Action<Area_Allowed> choose,bool required,Window owner){
        Map map=gate.Map;
        var pick=new Rect(row.x,row.y,row.width-111,row.height);
        var manage=new Rect(pick.xMax+4,row.y,107,row.height);
        var ink=required && !Usable(map,selected)?RaceUI.Warn:RaceUI.Ink;
        string Label(Area_Allowed a)=>"RR_ViewAreaCount".Translate(a.Label,a.TrueCount);
        RaceUI.Fill(pick,RaceUI.Control);Widgets.DrawHighlightIfMouseover(pick);
        var swatch=new Rect(pick.x+6,pick.center.y-5,10,10);
        if(selected!=null)RaceUI.Fill(swatch,selected.Color);else RaceUI.Border(swatch,RaceUI.Disabled);
        RaceUI.Label(new(pick.x+21,row.y,pick.width-40,row.height),(selected==null?"RR_ViewNone".Translate().ToString():Label(selected)).Truncate(pick.width-40),ink);
        RaceUI.Tiny(new(pick.xMax-16,row.y,15,row.height),"▾",ink);
        if(ink==RaceUI.Warn)RaceUI.Border(pick,ink);
        if(Widgets.ButtonInvisible(pick)){
            var options=map.areaManager.AllAreas.OfType<Area_Allowed>().Select(a=>ClaimedByOther(gate,a)?new FloatMenuOption(Label(a)+" · "+"RR_ViewClaimed".Translate(),null):new FloatMenuOption(Label(a),()=>{choose(a);Warn(gate,a);},a.ColorTexture,Color.white)).ToList();
            options.Add(new FloatMenuOption("RR_ViewClear".Translate(),()=>choose(null)));
            Find.WindowStack.Add(new FloatMenu(options));
        }
        if(gate.IsDistantViewing(selected))
            RaceUI.Tiny(new(row.x+2,row.yMax+2,row.width-4,20),"RR_ViewFarShort".Translate(WarningDistance),RaceUI.Warn);
        if(RaceUI.Button(manage,"RR_ViewManage".Translate()))map.GetComponent<RaceManager>().ManageViewingAreas(owner);
    }
}

public sealed partial class RaceManager {
    Window resumeAfterAreaEdit;
    internal void ManageViewingAreas(Window owner){
        resumeAfterAreaEdit=owner;
        owner.Close(false);
        Find.WindowStack.Add(new Dialog_ManageAreas(map));
    }
    void ResumeAreaEditor(){
        if(resumeAfterAreaEdit==null)return;
        if(map!=Find.CurrentMap){resumeAfterAreaEdit=null;return;}
        if(Find.WindowStack.WindowOfType<Dialog_ManageAreas>()!=null || Find.DesignatorManager.SelectedDesignator is Designator_AreaAllowed)return;
        foreach(var gate in map.listerBuildings.allBuildingsColonist.OfType<StartGate>())gate.InvalidateViewingDistance();
        var owner=resumeAfterAreaEdit;resumeAfterAreaEdit=null;Find.WindowStack.Add(owner);
    }
}

public sealed partial class StartGate {
    Area_Allowed measuredArea;
    int measuredCount=-1;
    object measuredTrack;
    bool distantViewing;
    internal bool IsDistantViewing(Area_Allowed area){
        if(area==null)return false;
        if(area!=measuredArea || area.TrueCount!=measuredCount || measuredTrack!=Track){
            measuredArea=area;measuredCount=area.TrueCount;measuredTrack=Track;
            distantViewing=ViewingArea.Distant(this,area);
        }
        return distantViewing;
    }
    internal void InvalidateViewingDistance()=>measuredCount=-1;
}
