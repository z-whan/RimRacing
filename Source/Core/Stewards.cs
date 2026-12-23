using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public enum ConductRule { BrakingMove=1, SecondDefence, CarWidth }

// Circumstances under which a move is not an offence. EarlyMove is a borderline case:
// the car was already changing line when it began to brake. Straight means that it kept its
// place on the road and the racing line moved away from it.
[Flags]
public enum ConductExcuse { None=0, EarlyMove=1, CarAhead=2, Emergency=4, Marshals=8, Recovery=16, Straight=32 }

public sealed class ConductCase {
    public int Tick {get;set;}
    public int Lap {get;set;}
    // Number of the bend ahead, counted from the start line.
    public int Bend {get;set;}
    public ConductRule Rule {get;set;}
    public int Car {get;set;}
    public int Rival {get;set;}
    // Metres moved away from the racing line, or metres of road left to the rival.
    public double Metres {get;set;}
    // Seconds between the two cars.
    public double Gap {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public ConductExcuse Excuse {get;set;}
}

// What the referee remembers of a car between two looks.
public sealed class ConductWatch {
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double LastY {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Seen {get;set;}
    // Braking: since when (0 is not braking), last seen on the brakes, looks taken.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Since {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Braked {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Looks {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Rival {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double FromY {get;set;}
    // The same point measured on the road, not from the racing line.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double FromRoad {get;set;}
    // Side of the rival when the move began, 0 for right behind.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Side {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Swerved {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Moved {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Gap {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public ConductExcuse Excuse {get;set;}
    // Between two bends while attacked: the present sideways run and defences so far.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Attacked {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Until {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double RunFrom {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double RunTo {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int RunSide {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Counted {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Defences {get;set;}
    // Station at which the last case about room was opened.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double RoomCase {get;set;}
}

// Weekend policy 11. Reads the race after a step and keeps a log. It never writes to the
// race, uses no random numbers, and no result depends on it.
public sealed class Stewards {
    internal const int Every=3,Limit=600;
    public List<ConductCase> Cases {get;set;}=new();
    public ConductWatch[] Watches {get;set;}
#if S8_LAB || RULES_LAB
    internal static bool Off;
#endif

    internal static Stewards For(int cars)=>new(){Watches=Enumerable.Range(0,cars).Select(_=>new ConductWatch()).ToArray()};
    internal bool Valid(int cars)=>Watches?.Length==cars && Watches.All(w=>w!=null && w.Rival>=0 && w.Rival<cars) && Cases!=null && Cases.Count<=Limit &&
        Cases.All(c=>c!=null && c.Car>=0 && c.Car<cars && c.Rival>=0 && c.Rival<cars && Enum.IsDefined(c.Rule) && double.IsFinite(c.Metres+c.Gap));

    static bool Racing(RaceEntry c)=>!c.Inactive && c.Pit is PitPhase.Track or PitPhase.Requested;

    internal void Observe(PackRace run,bool caution){
        if(run.Ticks%Every!=0)return;
        for(int i=0;i<Watches.Length;i++){
            var c=run.Cars[i];var w=Watches[i];
            if(c.Inactive || !Racing(c) || run.Ticks<=c.Launch){Close(run,c,w);w.Attacked=w.Seen=false;w.LastY=0;continue;}
            bool brake=c.Speed>6 && run.BrakeInput(i)>(w.Since==0?.25:.10);
            RaceEntry rival=null;double behind=Math.Max(6,c.Speed),front=Math.Max(6,.6*c.Speed);RaceEntry leader=null;
            foreach(var o in run.Cars){
                if(o==c || !Racing(o))continue;
                double gap=run.Gap(c.S-o.S);
                if(gap>0 && gap<behind){behind=gap;rival=o;}
                else if(gap<0 && -gap<front){front=-gap;leader=o;}
            }
            if(w.Since==0 && !brake && rival==null && !w.Attacked){w.LastY=0;w.Seen=false;continue;}
            double y=run.LineOffset(c);
            bool attacked=rival!=null && rival.BlueFor==0 && c.BlueFor==0;
            if(w.Since==0 && brake && attacked && !c.Disturbed && rival.NextGate>=c.NextGate-3){
                w.Since=run.Ticks;w.Braked=run.Ticks;w.Rival=rival.Id;w.FromY=y;w.FromRoad=run.RoadOffset(c);w.Looks=0;w.Moved=w.Gap=0;
                bool moving=w.Seen && Math.Abs(y-w.LastY)>.025 || run.Ticks-c.LastDecision<45;
                w.Excuse=moving?ConductExcuse.EarlyMove:0;
            }
            if(w.Since!=0)Braking(run,c,w,y,brake,leader,caution);
            Defending(run,c,w,y,attacked && !caution && !c.Disturbed?rival:null,behind);
            w.LastY=y;w.Seen=true;
            Room(run,c,w);
        }
    }

    void Braking(PackRace run,RaceEntry c,ConductWatch w,double y,bool brake,RaceEntry leader,bool caution){
        var rival=run.Cars[w.Rival];
        if(brake)w.Braked=run.Ticks;
        if(run.Ticks-w.Braked>4 || run.Ticks-w.Since>240 || !Racing(rival) || w.Until>0 && c.S>=w.Until){Close(run,c,w);return;}
        w.Looks++;
        double lateral=run.LineOffset(rival)-y,gap=run.Gap(c.S-rival.S)/Math.Max(6,c.Speed),move=y-w.FromY;
        if(caution || c.BlueFor!=0)w.Excuse|=ConductExcuse.Marshals;
        if(c.Disturbed)w.Excuse|=ConductExcuse.Recovery;
        if(c.ForcedAt>0 && c.ForcedAt>=w.Since-45)w.Excuse|=ConductExcuse.Emergency;
        if(leader!=null && DrivingCode.Avoids(run.LineOffset(leader)-w.FromY,move))w.Excuse|=ConductExcuse.CarAhead;
        if(Math.Abs(move)<.15)w.Side=Side(lateral);
        if(Math.Abs(run.RoadOffset(c)-w.FromRoad)>DrivingCode.Move)w.Swerved=true;
        if(gap>=0 && gap<DrivingCode.Threat && rival.Speed>c.Speed-1.5 && Math.Abs(move)>DrivingCode.Move &&
            Math.Abs(move)>w.Moved && Math.Abs(y)>Math.Abs(w.FromY)+.3 && Towards(w.Side,lateral+move,move) && !Yields(c,rival)){
            w.Moved=Math.Abs(move);w.Gap=gap;
        }
    }
    // Seen from where the move began, the rival has to be on the side it went to or right
    // behind, both then and now. Making way for a car behind is no defence.
    static int Side(double lateral)=>Math.Abs(lateral)>.3?Math.Sign(lateral):0;
    static bool Towards(int side,double rival,double move)=>(side==0 || side==Math.Sign(move)) && rival*Math.Sign(move)>-.4;
    static bool Yields(RaceEntry c,RaceEntry rival)=>c.YieldingTraffic && c.DefendedAgainst==rival.Id;
    void Close(PackRace run,RaceEntry c,ConductWatch w){
        if(w.Since!=0 && w.Moved>0 && !w.Swerved)w.Excuse|=ConductExcuse.Straight;
        if(w.Since!=0 && w.Moved>0 && w.Looks>=4)Open(run,c,w.Rival,ConductRule.BrakingMove,w.Moved,w.Gap,w.Excuse,w.Since);
        w.Since=w.Braked=w.Looks=w.Rival=w.Side=0;w.Swerved=false;w.FromY=w.FromRoad=w.Moved=w.Gap=0;w.Excuse=0;
    }

    // Leaving the racing line towards the attacker counts once per sideways run. The count
    // starts again after every bend.
    void Defending(PackRace run,RaceEntry c,ConductWatch w,double y,RaceEntry rival,double gap){
        if(w.Until==0 || c.S>=w.Until || w.Until-c.S>run.Course.Track.Length){
            w.Until=run.NextBend(c,out _);w.Defences=0;w.Attacked=false;
        }
        if(rival==null){w.Attacked=false;return;}
        if(!w.Attacked){w.Attacked=true;w.RunFrom=w.RunTo=y;w.RunSide=Side(run.LineOffset(rival)-y);w.Counted=false;return;}
        double run0=w.RunTo-w.RunFrom,step=y-w.RunTo;
        if(run0==0 || step*run0>=0)w.RunTo=y;
        else if(Math.Abs(step)>.6 || Math.Abs(run0)<.6){w.RunFrom=w.RunTo;w.RunTo=y;w.RunSide=Side(run.LineOffset(rival)-w.RunFrom);w.Counted=false;}
        double moved=w.RunTo-w.RunFrom,seconds=gap/Math.Max(6,c.Speed);
        if(w.Counted || (y-w.LastY)*Math.Sign(moved)<.02 || Math.Abs(moved)<.6 || Math.Abs(w.RunTo)<Math.Abs(w.RunFrom)+.3 || seconds>=DrivingCode.Threat || rival.Speed<=c.Speed-1.5)return;
        if(Yields(c,rival) || !Towards(w.RunSide,run.LineOffset(rival)-w.RunFrom,moved))return;
        // Already well past the rival on the other side: the car left the road open.
        if((run.LineOffset(rival)-y)*Math.Sign(moved)<-1)return;
        w.Counted=true;
        if(++w.Defences<2)return;
        var excuse=c.ForcedAt>0 && run.Ticks-c.ForcedAt<90?ConductExcuse.Emergency:0;
        foreach(var o in run.Cars){
            double ahead=o==c || !Racing(o)?-1:run.Gap(o.S-c.S);
            if(ahead>0 && ahead<Math.Max(6,.6*c.Speed) && DrivingCode.Avoids(run.LineOffset(o)-w.RunFrom,moved))excuse|=ConductExcuse.CarAhead;
        }
        Open(run,c,rival.Id,ConductRule.SecondDefence,Math.Abs(moved),seconds,excuse,run.Ticks);
    }

    // From the apex on, a car level with an entitled rival has to leave it a car's width.
    void Room(PackRace run,RaceEntry c,ConductWatch w){
        if(c.RoomWith==0 || c.S>=c.RoomUntil || w.RoomCase==c.RoomUntil)return;
        var o=run.Cars[c.RoomWith-1];
        if(!Racing(o) || o.RoomWith!=c.Id+1 || o.RoomOwed)return;
        double gap=run.Gap(c.S-o.S);
        if(Math.Abs(gap)>=run.Course.Track.BodyLength)return;
        double room=run.RoomBeside(c,o);
        if(room>=run.Course.Track.BodyWidth)return;
        w.RoomCase=c.RoomUntil;
        Open(run,c,o.Id,ConductRule.CarWidth,room,Math.Abs(gap)/Math.Max(6,c.Speed),
            c.Disturbed || o.Disturbed?ConductExcuse.Recovery:0,run.Ticks);
    }

    void Open(PackRace run,RaceEntry c,int rival,ConductRule rule,double metres,double gap,ConductExcuse excuse,int tick){
        if(Cases.Count>=Limit)return;
        run.NextBend(c,out int bend);
        Cases.Add(new(){Tick=tick,Lap=c.Laps+1,Bend=bend,Car=c.Id,Rival=rival,Rule=rule,Metres=Math.Round(metres,2),Gap=Math.Round(gap,2),Excuse=excuse});
    }
}

public sealed partial class PackRace {
    internal double BrakeInput(int car)=>moves[car].Inputs.Brake;
    internal double Gap(double metres)=>Delta(metres);
    internal double LineOffset(RaceEntry c)=>LineOffset(roads[c.Model],c.S,c.Pose.P);
    internal double NextBend(RaceEntry c,out int number){
        var road=roads[c.Model];number=0;
        if(!road.NextApex(c.S+.01,out double apex,out _))return c.S+Course.Track.Length;
        double lap=Course.Track.Length,s=apex-lap*Math.Floor(apex/lap);
        for(int i=0;i<road.Apexes.Length;i++)if(Math.Abs(road.Apexes[i].S-s)<.5 || Math.Abs(road.Apexes[i].S-s)>lap-.5)number=i+1;
        return apex;
    }
    internal double RoadOffset(RaceEntry c){var at=Course.Track.Sample(c.S);return (c.Pose.P-at.Position).Dot(at.Forward.Left);}
    // Road left between a car and the edge on the side where its rival is.
    internal double RoomBeside(RaceEntry c,RaceEntry rival){
        var at=Course.Track.Sample(c.S);
        double own=(c.Pose.P-at.Position).Dot(at.Forward.Left),other=(rival.Pose.P-at.Position).Dot(at.Forward.Left);
        double body=.5*(Course.Track.BodyWidth*Math.Abs(c.Pose.F.Dot(at.Forward))+Course.Track.BodyLength*Math.Abs(c.Pose.F.Cross(at.Forward)));
        return other>own?at.LeftWidth-own-body:at.RightWidth+own-body;
    }
}
