using System;
using System.Collections.Generic;
using RimWorld;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public class TrackBrush : Designator {
    private readonly string surface;
    private Designator_Build build;
    private TerrainDef terrain;
    private IntVec3 anchor=IntVec3.Invalid;
    private Map anchorMap;
    private int width=5,anchorWidth;
    public override bool Visible=>base.Visible && (DebugSettings.godMode || RacingGarage.Researched(RacingGarage.BasicTech));
    public TrackBrush():this("RR_Asphalt","RR_TrackBrush"){}
    protected TrackBrush(string surface,string label){
        this.surface=surface;defaultLabel=label.Translate();defaultDesc="RR_BrushHelp".Translate();
        icon=ContentFinder<Texture2D>.Get("RimRacing/UI/Designators/"+(surface switch {"RR_PitAsphalt"=>"PitLane","RR_Gravel"=>"Gravel",_=>"Track"}));
    }
    internal void Resize(int change)=>width=Math.Clamp(width+change,3,13);
    public override void SelectedProcessInput(Event ev){
        if(ev.type==EventType.KeyDown && (ev.keyCode==KeyCode.Q || ev.keyCode==KeyCode.E)){
            Resize(ev.keyCode==KeyCode.Q?-2:2);ev.Use();return;
        }
        base.SelectedProcessInput(ev);
    }
    public override void Deselected(){base.Deselected();anchor=IntVec3.Invalid;anchorMap=null;}
    public override AcceptanceReport CanDesignateCell(IntVec3 cell)=>cell.InBounds(Map);
    internal List<IntVec3> Preview(IntVec3 end){
        var cells=new List<IntVec3>();
        if(!Visible || !CanDesignateCell(end))return cells;
        terrain??=DefDatabase<TerrainDef>.GetNamed(surface);build??=new Designator_Build(terrain);
        var a=anchorMap==Map && anchor.IsValid?anchor:end;
        foreach(var p in TrackStroke.Cells(new(a.x,a.z),new(end.x,end.z),a==end?width:anchorWidth,width)){
            var c=new IntVec3(p.X,0,p.Z);
            if((surface!="RR_Gravel" || GravelConstruction.Free(Map,c)) && c.InBounds(Map) && !c.Fogged(Map) && c.GetTerrain(Map)!=terrain && build.CanDesignateCell(c))cells.Add(c);
        }
        return cells;
    }
    public override void SelectedUpdate(){
        var cell=UI.MouseCell();
        if(!cell.InBounds(Map))return;
        if(anchorMap==Map && anchor.IsValid)GenDraw.DrawFieldEdges(Preview(cell));
        else GenDraw.DrawFieldEdges(new List<IntVec3>{cell});
    }
    public override void DrawMouseAttachments()=>GenUI.DrawMouseAttachment(icon,
        (anchorMap==Map && anchor.IsValid?"RR_BrushHint":"RR_BrushStart").Translate(width));
    public override void DesignateSingleCell(IntVec3 end){
        if(!Visible || !CanDesignateCell(end))return;
        if(anchorMap==Map && anchor.IsValid)foreach(var c in Preview(end))build.DesignateSingleCell(c);
        anchor=end;anchorMap=Map;anchorWidth=width;
    }
}
public sealed class PitBrush : TrackBrush {
    public PitBrush():base("RR_PitAsphalt","RR_PitBrush"){}
}
