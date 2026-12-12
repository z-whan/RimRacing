using System.Linq;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class BayAssignmentWindow : Window {
    readonly RaceWeekend weekend;
    Vector2 scroll;
    public override Vector2 InitialSize=>new(510,540);
    internal BayAssignmentWindow(RaceWeekend weekend){
        this.weekend=weekend;weekend.PrepareBays();forcePause=true;doCloseX=true;doCloseButton=true;
    }
    internal static void OpenOfficial(RaceWeekend weekend){
        if(weekend.Run.ModularPits)Find.WindowStack.Add(new BayAssignmentWindow(weekend));
    }
    string Name(string id)=>id==null?"RR_SharedBay".Translate().ToString():weekend.Data.Seats.First(s=>s.TeamId==id).TeamName??id;
    public override void DoWindowContents(Rect r){
        if(weekend.Data.Phase!=WeekendPhase.Preparation){Close();return;}
        Widgets.Label(new(0,0,r.width-30,30),"RR_BayAssignments".Translate());
        var bays=weekend.Run.Course.Pit.Bays;
        var view=new Rect(0,38,r.width,r.height-92);
        var missing=weekend.UnservedTeams().Select(Name).ToArray();
        var inner=new Rect(0,0,0,bays.Count*32+(missing.Length>0?80:0));
        inner.width=RaceUI.BeginScroll(view,ref scroll,inner.height);
        try{
            for(int i=0;i<bays.Count;i++){
                var bay=bays[i];weekend.Data.BayOwners.TryGetValue(bay.Id,out var owner);
                Widgets.Label(new(0,32*i,inner.width*.53f,30),"RR_BayNumber".Translate(i+1,bay.Module.Parking.ToString()));
                if(Widgets.ButtonText(new(inner.width*.53f,32*i,inner.width*.47f,29),Name(owner))){
                    Find.WindowStack.Add(new FloatMenu(weekend.PitTeams.Prepend(null)
                        .Select(id=>new FloatMenuOption(Name(id),()=>weekend.AssignBay(bay.Id,id))).ToList()));
                }
            }
            if(missing.Length>0)Widgets.Label(new(0,32*bays.Count,inner.width,80),"RR_BayUnserved".Translate(string.Join(", ",missing)));
        }finally{RaceUI.EndScroll(ref scroll);}
    }
}
