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
            // A pit lane queue cannot be put back on the line. It waits for the next incident.
            if(ctl.IncidentRetired && car.Pit>=PitPhase.Inbound)continue;
            if((dependents[car.Id]>=2 && car.IncidentTicks>=360 || car.IncidentTicks>=900) &&
                (severe<0 || dependents[car.Id]>dependents[severe]))severe=car.Id;
        }
        if(severe<0 && WeekendPolicy>=10)severe=StalledCar();
        if(severe>=0){w.Data.Control.ClearanceCar=severe;w.Data.Control.RedClear=60;PitEvent(Cars[severe],"red clearance",dependents[severe]);}
    }
    // A car working its way out of the gravel moves to and fro, so the test above never
    // counts it as stopped, while the field waits behind it for good. Judge net progress.
    const int StallLimit=1200;const double StallReach=6;
    int StalledCar(){
        int id=-1;
        foreach(var c in Cars){
            if(c.Inactive || c.Pit>=PitPhase.Inbound || Ticks<c.Launch+120 || Math.Abs(c.S-c.StallAt)>StallReach){c.StallAt=c.S;c.StallTicks=0;continue;}
            c.StallTicks+=6;
            if(c.StallTicks<StallLimit)continue;
            var best=id<0?null:Cars[id];
            if(best==null || c.Disturbed && !best.Disturbed || c.Disturbed==best.Disturbed && c.StallTicks>best.StallTicks)id=c.Id;
        }
        return id;
    }
    // Policy 10. One clearance puts every car stranded at this place back on the line,
    // front to back. A car retires only when there is no room, one for the whole incident.
    // A clearance that frees nobody belongs to the same incident, so it also restarts the
    // cooldown. After the one retirement a car may go further back, so that the race goes on.
    internal void ClearIncident(RaceWeekend w,int id){
        var c=Cars[id];var ctl=w.Data.Control;
        PrepareGrip(); // a race loaded under the red flag has not stepped yet
        c.IncidentTicks=c.StallTicks=0;
        if(c.Inactive)return;
        if(c.Pit<PitPhase.Inbound && ReturnToLine(c,ctl.IncidentRetired)){
            ctl.IncidentReturns++;
        }else if(!ctl.IncidentRetired){
            ctl.IncidentRetired=true;PitEvent(c,"controlled retirement",-1);w.Retire(id);
        }
        ctl.IncidentCooldown=RaceControl.CooldownTicks;
    }
    // Stopped, and either knocked about, askew or going nowhere for three seconds.
    bool Stranded(RaceEntry c){
        if(c.Inactive || c.Pit>=PitPhase.Inbound || Ticks<c.Launch+120)return false;
        if(c.Disturbed && c.StallTicks>=StallLimit/2)return true;
        if(c.Speed>1.5)return false;
        var line=roads[c.Model].Sample(c.S,0).Pose;
        return c.Disturbed || c.Wait>=180 || c.Pose.F.Dot(line.F)<.9;
    }
    bool ReturnToLine(RaceEntry root,bool far){
        var group=Qualifying?new List<RaceEntry>{root}:new List<RaceEntry>(Cars.Length);
        if(!Qualifying)foreach(var c in Cars)if(c==root || Math.Abs(Delta(c.S-root.S))<IncidentReach && Stranded(c))group.Add(c);
        double At(RaceEntry c)=>Delta(c.S-root.S);
        group.Sort((a,b)=>At(a)==At(b)?a.Id.CompareTo(b.Id):At(b).CompareTo(At(a)));
        var places=new double[group.Count];
        if(!FindPlaces(group,places,ReturnReach)){
            // The others keep their places when the whole group does not fit.
            group.Clear();group.Add(root);places=new double[1];
            if(!FindPlaces(group,places,ReturnReach) && !(far && FindPlaces(group,places,.45*Course.Track.Length)))return false;
        }
        for(int i=0;i<group.Count;i++)PlaceOnLine(group[i],places[i]);
        if(forecastTicks!=null)Array.Clear(forecastTicks);
        return true;
    }
    const double IncidentReach=30,ReturnReach=60;
    // Nearest free places at or behind each car's own station, so that no car gains
    // distance or a position, or lands within the stopping distance of a rival.
    bool FindPlaces(List<RaceEntry> group,double[] places,double reach){
        double length=Course.Track.BodyLength,width=Course.Track.BodyWidth,limit=double.PositiveInfinity;
        var root=group[0];
        for(int i=0;i<group.Count;i++){
            var c=group[i];var road=roads[c.Model];bool found=false;
            double start=Math.Min(0,limit-Delta(c.S-root.S));
            for(int back=0;back*.5<=reach && !found;back++){
                double s=c.S+start-back*.5;var pose=road.Sample(s,0).Pose;
                if(!Course.Track.Fits(pose.P,pose.F))continue;
                found=true;
                for(int k=0;k<i && found;k++){
                    var other=roads[group[k].Model].Sample(places[k],0).Pose;
                    found=!BodyContact.Conflicts(pose,pose,other,other,width+.2,length+.4);
                }
                if(found && !Qualifying)foreach(var o in Cars){
                    if(o.Inactive || group.Contains(o))continue;
                    double gap=Delta(o.S-s);
                    if(BodyContact.Conflicts(pose,pose,o.Pose,o.Pose,width+.2,length+.2) ||
                        o.Pit<PitPhase.Inbound && gap<0 && o.Speed>1.5 &&
                        -gap<InteractionDistance(o,o.Speed,roads[o.Model].Sample(o.S,0).Curvature,default)){found=false;break;}
                }
                if(found){places[i]=s;limit=Delta(s-root.S)-length-.4;}
            }
            if(!found)return false;
        }
        return true;
    }
    void PlaceOnLine(RaceEntry c,double s){
        var road=roads[c.Model];
        c.S=s;c.Pose=road.Sample(s,0).Pose;c.Speed=0;c.StallAt=s;c.StallTicks=0;
        c.Recovering=c.Realigning=c.Reversing=c.OnGravel=c.LeavingTrajectory=c.YieldingTraffic=false;
        c.IncidentTicks=c.Wait=c.RoadBlocks=c.MotionTicks=c.CleanTicks=c.PoorWindows=c.TrailCount=c.TrailHead=c.MarshalClean=c.TrafficLeader=c.TrafficTrigger=0;
        c.ObservedAcceleration=c.HardBraking=c.From=c.To=0;c.Begin=c.End=s;c.TransitionLimits=null;c.FollowingReference=true;
        c.DiveFrom=c.DiveTo=c.DiveLoss=c.DiveMiss=c.GuardTo=0;c.DefendedAgainst=-1;c.Corner=null;
        c.ContactAt=c.LastChange=s;c.NextCornerCheck=Ticks;c.RecheckTraffic=true;
        c.Join=road.Join(s,c.Pose,c.Speed,0);road.PrepareJoin(c.Join);
        PitEvent(c,"controlled return",-1);
        // Places lost here are not passes for the others.
        foreach(var o in Cars)if(o!=c){
            int order=Math.Sign(Delta(c.S-o.S));
            if(order!=0)clearOrder[Math.Min(c.Id,o.Id)*Cars.Length+Math.Max(c.Id,o.Id)]=c.Id<o.Id?order:-order;
        }
    }
    // Policy 10. A car that runs into another keeps the pace of that car along its own
    // heading, less a share of the speed difference. It stops only behind a stopped car.
    const double ImpactLoss=.15,ImpactSpeed=2;const int ImpactTries=4;
    readonly int[] impactTries;readonly bool[] struck;
    double PaceAfter(RaceEntry c,RaceEntry other,double speed){
        double along=Math.Max(0,speed)*c.Pose.F.Dot(other.Pose.F);
        return along<=.5?0:Math.Max(0,along-ImpactLoss*Math.Max(0,c.Speed-along));
    }
    bool AbsorbContact(int rear,int front){
        var c=Cars[rear];var lead=Cars[front];
        if(WeekendPolicy<10 || roads==null || c.Pit>=PitPhase.Inbound || c.Reversing || lead.Reversing || c.Speed<=0)return false;
        double pace=PaceAfter(c,lead,moves[front].Speed);
        if(pace<=0)return false;
        var proposed=moves[rear];
        double speed=Math.Min(pace,proposed.Speed);
        if(speed<=0)return false;
        if(c.Speed-moves[front].Speed*c.Pose.F.Dot(lead.Pose.F)>=ImpactSpeed){struck[rear]=true;Meet(ranInto,rear,front);}
        var best=new Motion(c.S,speed,c.Pose,proposed.Inputs);
        if(impactTries[rear]++<ImpactTries){
            // As far along the wanted path as the hulls allow, or straight on if that is further.
            double travel=(proposed.Pose.P-c.Pose.P).Norm,reached=0;
            bool Free(BodyPose p)=>!BodyContact.Conflicts(c.Pose,p,lead.Pose,moves[front].Pose,Course.Track.BodyWidth,Course.Track.BodyLength) && SafeRecovery(c,p);
            var frame=roads[c.Model].At(c.S,c.Join).Pose;
            for(int option=0;option<2;option++){
                double lo=0,hi=1;
                BodyPose At(double t)=>option==0?new(c.Pose.P+(proposed.Pose.P-c.Pose.P)*t,(c.Pose.F+(proposed.Pose.F-c.Pose.F)*t).Unit):
                    new(c.Pose.P+c.Pose.F*(travel*t),c.Pose.F);
                for(int k=0;k<8;k++){double mid=(lo+hi)/2;if(Free(At(mid)))lo=mid;else hi=mid;}
                if(lo*travel<=reached+.001)continue;
                reached=lo*travel;var pose=At(lo);
                best=new(c.S+(option==0?(proposed.S-c.S)*lo:Math.Max(0,(pose.P-c.Pose.P).Dot(frame.F))),speed,pose,proposed.Inputs);
            }
        }
        halted[rear]=true;moves[rear]=best;
        Diagnostics?.Decision?.Invoke(new(Ticks,rear,front,"motion",speed,DecisionReason.ContactGlide));
        return true;
    }
    // The other car of a contact when only it can still give way.
    void HoldAtContact(int i,int other){
        var c=Cars[i];
        double speed=WeekendPolicy<10 || c.Pit>=PitPhase.Inbound || c.Reversing || Cars[other].Reversing?0:
            Math.Min(moves[i].Speed,PaceAfter(c,Cars[other],moves[other].Speed));
        Halt(i);
        if(speed>0)moves[i]=moves[i] with {Speed=speed};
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
