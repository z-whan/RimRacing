using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public sealed partial class PackRace {
    // The edge points to the physical obstacle on the next few metres of the
    // intended path. A queue ending on a serviced car is a legal wait.
    int BlockerOf(RaceEntry car){
        if(car.Pit==PitPhase.Service || car.Visit?.MergeHold==true)return -2;
        if(car.Visit is {Blocker:>=0} v && v.Blocker<Cars.Length && !Cars[v.Blocker].Inactive && (Cars[v.Blocker].Pose.P-car.Pose.P).Norm<16)return v.Blocker;
        if(Qualifying)return -1;
        int leader=car.TrafficLeader-1;
        if(car.Pit<PitPhase.Inbound && leader>=0 && leader<Cars.Length && !Cars[leader].Inactive &&
            (Cars[leader].Pose.P-car.Pose.P).Norm<12)return leader;
        double best=double.PositiveInfinity;int id=-1;
        var desired=car.Pose;double range=Course.Track.BodyLength+2;
        if(car.Visit!=null && car.Pit>=PitPhase.Inbound){
            var path=VisitPath(car,car.S-car.PitOrigin+range,reserved.GetValueOrDefault(car.Id));
            desired=path;
        }else if(car.Join!=null)desired=roads[car.Model].At(car.S+range,car.Join).Pose;
        else desired=new(car.Pose.P+car.Pose.F*range,car.Pose.F);
        foreach(var o in Cars){
            if(o==car || o.Inactive)continue;
            var delta=o.Pose.P-car.Pose.P;double along=delta.Dot(car.Pose.F);
            if(along<-.1 || along>=best || delta.Dot(delta)>81)continue;
            if(BodyContact.Swept(car.Pose,desired,o.Pose,o.Pose,Course.Track.BodyWidth,Course.Track.BodyLength)){
                best=along;id=o.Id;
            }
        }
        return id;
    }
    // Bound the graph walk by the frozen field size, including cyclic contacts.
    int IncidentRoot(RaceEntry car){
        uint seen=0;int id=car.Id;
        while(id>=0 && (seen&(1u<<id))==0){
            var current=Cars[id];seen|=1u<<id;
            if(current.Speed>1.5 || current.Inactive)return -1;
            int next=BlockerOf(current);
            if(next==-2)return -1;
            if(next<0)return id;
            id=next;
        }
        if(id<0)return -1;
        int root=id,member=id;
        do{
            var a=Cars[root];var b=Cars[member];
            if((b.Pit>=PitPhase.Inbound && a.Pit<PitPhase.Inbound) ||
                (b.Pit>=PitPhase.Inbound)==(a.Pit>=PitPhase.Inbound) && b.Id<a.Id)root=member;
            member=BlockerOf(b);
        }while(member>=0 && member!=id);
        return root;
    }
    internal void ObserveIncidents(RaceWeekend w){
        if(Ticks%6!=0)return;
        Span<int> dependents=stackalloc int[Cars.Length];
        Span<bool> roots=stackalloc bool[Cars.Length];
        dependents.Clear();roots.Clear();
        foreach(var car in Cars){
            if(car.Inactive || Ticks<car.Launch+120 || car.Pit==PitPhase.Service)continue;
            if(car.Speed>1.5 || car.Wait<30 && !car.Realigning && !car.Recovering && car.IncidentTicks==0)continue;
            int root=IncidentRoot(car);
            if(root>=0){roots[root]=true;if(root!=car.Id)dependents[root]++;}
        }
        int severe=-1;
        foreach(var car in Cars){
            if(!roots[car.Id] || car.Speed>1.5 || car.Inactive){
                car.IncidentTicks=0;continue;
            }
            if(car.IncidentTicks==0 || Math.Abs(car.S-car.IncidentOrigin)>2){car.IncidentOrigin=car.S;car.IncidentTicks=0;}
            car.IncidentTicks+=6;
            if(car.IncidentTicks<42)continue;
            var ctl=w.Data.Control;int sector=RaceControl.Sector(car.S,Course.Track.Length);
            if(car.IncidentTicks==42)PitEvent(car,"obstruction",dependents[car.Id]);
            bool onMain=!ModernPits || !Course.Pit.PitSurface.Fits(car.Pose.P,car.Pose.F,Course.Track.BodyWidth,Course.Track.BodyLength);
            if(onMain)ctl.SectorHold[sector]=120;
            if((dependents[car.Id]>=2 && car.IncidentTicks>=360 || car.IncidentTicks>=900) &&
                (severe<0 || dependents[car.Id]>dependents[severe]))severe=car.Id;
        }
        if(severe>=0){w.Data.Control.ClearanceCar=severe;w.Data.Control.RedClear=60;PitEvent(Cars[severe],"red clearance",dependents[severe]);}
    }
    Motion PitEscape(RaceEntry c,Motion intended){
        // On a verified obstruction sample slow, forward arcs from the actual
        // heading. Only choose a sweep which clears the pavement and other hulls.
        double best=double.NegativeInfinity;Motion chosen=intended;
        double s=c.S-c.PitOrigin;
        var target=VisitPath(c,s+2,reserved.GetValueOrDefault(c.Id));
        foreach(double yaw in EscapeCurves){
            var pose=c.Pose;double clear=0;
            for(int j=0;j<6;j++){
                var axis=(pose.F+pose.F.Left*(yaw*.25)).Unit;
                var next=new BodyPose(pose.P+(pose.F+axis).Unit*.25,axis);
                if(!Course.Pit.Fits(pose,next))break;
                bool collision=false;
                foreach(var other in Cars)if(other!=c && !other.Inactive &&
                    BodyContact.Conflicts(pose,next,other.Pose,other.Pose,Course.Track.BodyWidth,Course.Track.BodyLength)){collision=true;break;}
                if(collision)break;pose=next;clear+=.25;
            }
            if(clear<.5)continue;
            double score=clear-(pose.P-target.P).Norm+.25*pose.F.Dot(target.F);
            if(score<=best)continue;best=score;
            chosen=DriveStep(c.S,c.Speed,c.Pose,c.Handling,c.Pose,new(c.Pose.P+c.Pose.F*.16,c.Pose.F),1.5,TimeTrial.StepSeconds,yaw);
        }
        return Course.Pit.Fits(c.Pose,chosen.Pose)?chosen:intended;
    }
    static readonly double[] EscapeCurves={0,.16,-.16,.32,-.32};
}
