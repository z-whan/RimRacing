using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum SimulationVersion { Legacy, NaturalPower, Corridor, Racecraft, RaceStart, DriverStyles, DriverBalance, DriverCareers, ModularPits, PitLane2, PitMerge, RaceDynamics, Endurance, GrandPrix }

// Distances in metres (one model metre per map cell), time in simulated seconds.
public sealed record CarSpec(string Id, double Mass, double MaximumSpeed, double DriveForce,
    double BrakeForce, double LateralGrip, double Drag, double Downforce, double MaxYawRate)
{
    public SimulationVersion Version {get;init;} = SimulationVersion.RaceDynamics;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool LoadedBraking {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int GearTrim {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool HalfBrake {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int Crew {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int StrategyBias {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int ScrubPercent {get;init;}
    // Nine-field chassis migrate once, when constructed. Setups never recalculate power from a speed.
    public double WheelPower {get;init;} = MigrationPower(DriveForce,Drag,MaximumSpeed);
    internal static double MigrationPower(double force,double drag,double speed) =>
        Math.Min(force,drag>0 ? drag*speed*speed : force)*speed;
#if S8_LAB
    internal double TrialGear {get;init;}
    internal bool BroadRange {get;init;}
#endif
    // Preserve the launch and terminal envelopes. In between, taller
    // gearing trades available wheel power on exit for top-end power.
    // F=P(v)/v remains non-increasing for every allowed ratio.
    public double EngineForce(double speed){
        if(Legacy)return DriveForce;
        double power=WheelPower;
#if S8_LAB
        if(TrialGear!=0)power*=1-TrialGear*(BroadRange?.046*Math.Clamp((28-speed)/14,0,1):.036*Math.Clamp((25-speed)/13,0,1));
#endif
        if(GearTrim!=0 && speed<25)power*=1-.036*GearTrim*Math.Min(1,(25-speed)/13);
        return Math.Min(DriveForce,power/Math.Max(.001,speed));
    }
    public double PredictedTopSpeed {
        get {
            if(Legacy)return MaximumSpeed;
            if(Drag<=0)return double.PositiveInfinity;
            double top=Math.Min(Math.Sqrt(DriveForce/Drag),Math.Cbrt(WheelPower/Drag));
            if(GearTrim==0 || top>=25)return top;
            // Unusually high drag can put the equilibrium inside the transition.
            double lo=0,hi=25;
            for(int i=0;i<45;i++){
                double v=(lo+hi)*.5;
                if(EngineForce(v)>Drag*v*v)lo=v;else hi=v;
            }
            return lo;
        }
    }
    // Nonzero extensions only. Preserve the exact signatures of older sessions.
    internal int TrimIdentity=>GearTrim+(HalfBrake?8:0);
    internal double IntegrateSpeed(double value)=>Legacy ? Math.Clamp(value,0,MaximumSpeed) : Math.Max(0,value);
    public bool Legacy => Version==SimulationVersion.Legacy;

    public void Validate(double surface)
    {
        double[] positive = { Mass, MaximumSpeed, WheelPower, DriveForce, BrakeForce, LateralGrip, MaxYawRate, surface };
        // FinalTrajectory also evaluates a modern car with the older line
        // solver. Enforce generation compatibility at input boundaries.
        if (GearTrim is <-2 or >2 || HalfBrake && !LoadedBraking ||
            Crew is <0 or >5 || StrategyBias is <-1 or >1 || ScrubPercent is <-30 or >30 || Array.Exists(positive, v => !double.IsFinite(v) || v <= 0) ||
            !double.IsFinite(Drag + Downforce) || Drag < 0 || Downforce < 0)
            throw new ArgumentException("Invalid car specification or surface grip: " + Id);
    }

    // Same longitudinal pedal law for pack execution and short-horizon traffic forecasts.
    internal double RequestedWheel(double speed,double target,double feedForward=0,FollowingAir air=default) =>
        Mass*(feedForward+3*(target-speed)+DragDeceleration(speed,air));

    internal double ForecastSpeed(double speed,double curvature,double target,double dt){
        double wheel=RequestedWheel(speed,target);
        return IntegrateSpeed(speed+dt*Forces(speed,curvature,wheel/EngineForce(speed),-wheel/BrakeForce).Longitudinal);
    }

    public double Grip(double speed,double surface)=>Grip(speed,surface,default);
    internal double Grip(double speed, double surface,FollowingAir air) =>
        surface * LateralGrip * (9.81 + Downforce * (1-air.DownforceLoss) * speed * speed / Mass);

    public double DragDeceleration(double speed)=>DragDeceleration(speed,default);
    internal double DragDeceleration(double speed,FollowingAir air) => Drag * (1-air.DragLoss) * speed * speed / Mass;

    // Pedals are dimensionless [0,1]. Lateral force has priority; unused tyre
    // force is available to the driven or braked wheels. Drag acts on the body.
    public (double Longitudinal, double Lateral) Forces(double speed, double curvature,
        double throttle,double brake,double surface=1)=>Forces(speed,curvature,throttle,brake,surface,default);
    internal (double Longitudinal,double Lateral) Forces(double speed,double curvature,
        double throttle,double brake,double surface,FollowingAir air)
    {
        // A rival may be reversing during a traffic forecast. The forward
        // tyre model takes a speed magnitude; reversing has its own actuator.
        if(Version>=SimulationVersion.Corridor)speed=Math.Abs(speed);
        double grip = Grip(speed, surface,air);
        double lateralLimit = Math.Min(grip, speed * MaxYawRate);
        double lateral = Math.Clamp(speed * speed * curvature, -lateralLimit, lateralLimit);
        double available = Math.Sqrt(Math.Max(0, grip * grip - lateral * lateral));
        double wheel = (Math.Clamp(throttle, 0, 1) * EngineForce(speed) - Math.Clamp(brake, 0, 1) * BrakeForce) / Mass;
        double net = Math.Clamp(wheel, -available, available) - DragDeceleration(speed,air);
        if (speed <= 0) net = Math.Max(0, net);
        return (net, lateral);
    }

    internal double CornerSpeed(double k, double surface)
    {
        // At constant speed the driven wheels must also balance aerodynamic drag.
        double mu = surface * LateralGrip;
        double denominator = Math.Sqrt(k * k + Math.Pow(Drag / Mass, 2)) - mu * Downforce / Mass;
        double cap = PredictedTopSpeed;
        if (denominator > 0) cap = Math.Min(cap, Math.Sqrt(mu * 9.81 / denominator));
        if (k > 0) cap = Math.Min(cap, MaxYawRate / k);
        if (Legacy && Drag > 0) cap = Math.Min(cap, Math.Sqrt(DriveForce / Drag));
        return cap;
    }

    internal SpeedLimitSource CornerLimitSource(double k,double surface)
    {
        if(!Legacy)return CornerSpeed(k,surface)>=PredictedTopSpeed?SpeedLimitSource.PowerBalance:SpeedLimitSource.Curvature;
        if(CornerSpeed(k,surface)>=MaximumSpeed)return SpeedLimitSource.ConfiguredCeiling;
        if(Drag>0 && CornerSpeed(k,surface)>=Math.Sqrt(DriveForce/Drag))return SpeedLimitSource.PowerBalance;
        return SpeedLimitSource.Curvature;
    }

    // A control constraint only. A straight has no lateral speed restriction.
    internal double LateralSpeed(double k,double surface){
        if(k<=0)return double.PositiveInfinity;
        double mu=surface*LateralGrip;
        double denominator=k-mu*Downforce/Mass;
        return Math.Min(MaxYawRate/k,denominator>0 ? Math.Sqrt(mu*9.81/denominator) : double.PositiveInfinity);
    }

    // A lower bound on available longitudinal acceleration for every speed in the interval.
    internal double Available(double low, double high, double k, double surface, bool driving)
    {
        double ratio = k * high * high / Grip(high, surface);
        double tyre = Grip(low, surface) * Math.Sqrt(Math.Max(0, 1 - ratio * ratio));
        return driving ? Math.Min(EngineForce(high) / Mass, tyre) - DragDeceleration(high)
                       : Math.Min(BrakeForce / Mass, tyre) + DragDeceleration(low);
    }
}

public sealed class SpeedPlan
{
    public readonly Circuit Track;
    public readonly CarSpec Car;
    public readonly double Surface,PredictedTopSpeed;
    public readonly int Laps;
    internal readonly double[] Distance, Speed, Curvature;
    private readonly double[] acceleration, brakingSpeed;
    private readonly SpeedLimitSource[] limitSources;
    internal readonly int[] Sector;
    internal int Finish { get; }
    public SpeedPlan(Circuit track, CarSpec car, int laps, double surface = 1, bool sectorStops = false,
        bool recordLimits = false)
    {
        car.Validate(surface);
        if (laps < 1) throw new ArgumentOutOfRangeException(nameof(laps));
        Track = track;
        Car = car;
        Surface = surface;
        PredictedTopSpeed=car.PredictedTopSpeed;
        Laps = laps;
        var bands = track.DynamicsBands();
        var marks = bands.Select(b => b.Start).Concat(track.Checkpoints).Append(track.Length)
            .Distinct().OrderBy(s => s).ToArray();
        // Merge roundoff-sized intervals next to a timing line while retaining the line itself.
        var nodes = new List<double>();
        foreach (double s in marks)
        {
            if (nodes.Count == 0 || s - nodes[^1] > 1e-8) nodes.Add(s);
            else if (track.Checkpoints.Contains(s) || s == track.Length) nodes[^1] = s;
        }
        int n = nodes.Count - 1;
        Finish = laps * n;
        // One extra horizon lap allows normal braking beyond the final timing line.
        int total = (laps + 1) * n;
        Distance = new double[total + 1];
        Speed = new double[total + 1];
        Curvature = new double[total];
        Sector = new int[total + 1];
        if(recordLimits){
            limitSources=new SpeedLimitSource[total+1];
            if(!car.Legacy)Array.Fill(limitSources,SpeedLimitSource.PowerBalance);
        }
        Array.Fill(Speed, double.IsFinite(PredictedTopSpeed) ? PredictedTopSpeed : Math.Sqrt(2*car.DriveForce/car.Mass*(laps+1)*track.Length));
        if(!car.Legacy){brakingSpeed=new double[total+1];Array.Fill(brakingSpeed,double.PositiveInfinity);}
        int band = -1;
        for (int i = 0; i < n; i++)
        {
            while (band + 1 < bands.Length && bands[band + 1].Start <= nodes[i]) band++;
            double k = bands[band < 0 ? bands.Length - 1 : band].MaxCurvature;
            // Include any additional band consumed by a merged interval.
            for (int j = band + 1; j < bands.Length && bands[j].Start < nodes[i + 1]; j++)
                k = Math.Max(k, bands[j].MaxCurvature);
            double cap = car.CornerSpeed(k, surface);
            int gate = Array.IndexOf(track.Checkpoints, nodes[i]);
            for (int lap = 0; lap <= laps; lap++)
            {
                int edge = lap * n + i;
                if(brakingSpeed!=null){
                    double corner=car.LateralSpeed(k,surface);
                    brakingSpeed[edge]=Math.Min(brakingSpeed[edge],corner);
                    brakingSpeed[edge+1]=Math.Min(brakingSpeed[edge+1],corner);
                    if(sectorStops && gate>=0)brakingSpeed[edge]=0;
                }
                Distance[edge] = lap * track.Length + nodes[i];
                Curvature[edge] = k;
                if(limitSources!=null && (cap<Speed[edge] || cap<Speed[edge+1]))
                {
                    var source=car.CornerLimitSource(k,surface);
                    if(cap<Speed[edge])limitSources[edge]=source;
                    if(cap<Speed[edge+1])limitSources[edge+1]=source;
                }
                Speed[edge] = Math.Min(Speed[edge], cap);
                Speed[edge + 1] = Math.Min(Speed[edge + 1], cap);
                if (gate >= 0)
                {
                    Sector[edge] = gate == 0 ? 3 : gate;
                    if (sectorStops)
                    {
                        Speed[edge] = 0;
                        if(limitSources!=null)limitSources[edge]=SpeedLimitSource.StartingOrSectorStop;
                    }
                }
            }
        }
        Distance[total] = (laps + 1) * track.Length;
        if(brakingSpeed!=null){
            if(sectorStops)brakingSpeed[total]=0;
            double brake=.72*Math.Min(car.BrakeForce/car.Mass,car.Grip(0,surface));
            for(int i=total-1;i>=0;i--){
                double next=brakingSpeed[i+1], ds=Distance[i+1]-Distance[i];
                // Positive brake setup can plan against the downforce at the
                // slower end of the interval. Retain the same steering reserve.
                double bound=car.LoadedBraking && double.IsFinite(next)
                    ? .72*Math.Min(car.BrakeForce/car.Mass,car.Grip(next,surface)):brake;
                if(car.HalfBrake)bound=(bound+brake)*.5;
                double hi=Math.Min(brakingSpeed[i],Math.Sqrt(next*next+2*bound*ds));
                if(car.Version>=SimulationVersion.Corridor && hi>next && double.IsFinite(hi)){
                    double lo=next;
                    // Under the curvature bound reserve tyre force for steering.
                    for(int j=0;j<18;j++){
                        double mid=(lo+hi)*.5;
                        if((mid-next)*(mid+next)<=2*ds*.72*car.Available(next,mid,Curvature[i],surface,false))lo=mid;
                        else hi=mid;
                    }
                    hi=lo;
                }
                brakingSpeed[i]=hi;
            }
        }
        Speed[0] = 0;
        if (sectorStops) Speed[total] = 0;
        if(limitSources!=null)
        {
            limitSources[0]=SpeedLimitSource.StartingOrSectorStop;
            if(sectorStops)limitSources[total]=SpeedLimitSource.StartingOrSectorStop;
        }
        for (int pass = 0; ; pass++)
        {
            bool changed = false;
            for (int i = 0; i < total; i++) changed |= Limit(i, i + 1, i, true);
            for (int i = total - 1; i >= 0; i--) changed |= Limit(i + 1, i, i, false);
            if (!changed) break;
            if (pass == 63) throw new InvalidOperationException("Speed envelope did not converge");
        }
        acceleration = new double[total];
        for (int i = 0; i < total; i++)
        {
            double requested = (Speed[i+1] - Speed[i]) * (Speed[i+1] + Speed[i]) /
                (2 * (Distance[i+1] - Distance[i]));
            // An ideal speed controller compensates the changing drag so the
            // net acceleration stays constant over this short spatial interval.
            double PedalResponse(double speed)
            {
                double wheel = car.Mass * (requested + car.DragDeceleration(speed));
                return car.Forces(speed, Curvature[i], wheel / car.EngineForce(speed),
                    -wheel / car.BrakeForce, surface).Longitudinal;
            }
            acceleration[i] = PedalResponse(Speed[i]);
            // At a zero-speed arrival, use the moving-side limit for braking.
            if (Math.Abs(acceleration[i] - requested) > 1e-7 ||
                (Speed[i+1] > 0 && Math.Abs(PedalResponse(Speed[i+1]) - requested) > 1e-7))
                throw new InvalidOperationException("Speed plan exceeded actuator or tyre limits");
        }
    }

    private bool Limit(int from, int to, int edge, bool driving)
    {
        double low = Speed[from], high = Speed[to];
        if (high <= low) return false;
        double twiceDistance = 2 * (Distance[edge + 1] - Distance[edge]);
        bool Reachable(double v) => (v - low) * (v + low) <=
            twiceDistance * Car.Available(low, v, Curvature[edge], Surface, driving);
        if (Reachable(high)) return false;
        double left = low, right = high;
        for (int j = 0; j < 38; j++)
        {
            double mid = (left + right) / 2;
            if (Reachable(mid)) left = mid; else right = mid;
        }
        Speed[to] = left;
        if(limitSources!=null)limitSources[to]=driving?SpeedLimitSource.ForwardAcceleration:SpeedLimitSource.ForwardBraking;
        return high - left > 1e-10;
    }

    // Interpolate the backwards-only safety envelope in squared speed.
    // The forward power/reachability pass remains available for lap predictions.
    internal (double Speed,double Acceleration) BrakingProfile(int edge,double station){
        double a=brakingSpeed[edge],b=brakingSpeed[edge+1];
        if(!double.IsFinite(a) || !double.IsFinite(b))return (Math.Min(a,b),0);
        double gradient=(b-a)*(b+a)/(2*(Distance[edge+1]-Distance[edge]));
        return (Math.Sqrt(Math.Max(0,a*a+2*gradient*(station-Distance[edge]))),Math.Min(0,gradient));
    }
    internal double Acceleration(int edge) => acceleration[edge];

    internal SpeedLimitSource LimitSource(double station)
    {
        if(limitSources==null)return SpeedLimitSource.Unattributed;
        int found=Array.BinarySearch(Distance,station);
        int edge=Math.Clamp(found<0?~found-1:found,0,acceleration.Length-1);
        return found>=0?limitSources[found]:limitSources[acceleration[edge]>0?edge+1:edge];
    }

    // For time trials, bind the chosen line and sector timing to the
    // exact frozen car without signing the numerical integration results.
    internal long TrialSignature(){
        long h=1469598103934665603L;
        void Mix(long x)=>h=unchecked((h^x)*1099511628211L);
        void Metric(double value)=>Mix(checked((long)Math.Round(value*1e6)));
        Mix(2);Mix((int)Car.Version);Mix(Laps);Mix(Finish);Metric(Surface);
        foreach(char ch in Car.Id)Mix(ch);
        foreach(var bits in FrozenCar.From(Car).Bits)Mix(bits);
        Mix(Car.Crew);Mix(Car.StrategyBias);Mix(Car.ScrubPercent);
        if(Car.LoadedBraking)Mix(1);
        if(Car.TrimIdentity!=0)Mix(32+Car.TrimIdentity);
        Metric(Track.BodyWidth);Metric(Track.BodyLength);
        foreach(var p in Track.Controls){Metric(p.X);Metric(p.Z);}
        foreach(var p in Track.TimingPlanes){
            Metric(p.Point.X);Metric(p.Point.Z);Metric(p.Normal.X);Metric(p.Normal.Z);
        }
        foreach(var cell in Track.Surface.Cells.OrderBy(c=>c.X).ThenBy(c=>c.Z)){Mix(cell.X);Mix(cell.Z);}
        return h;
    }
    internal long Signature()
    {
        long hash = 1469598103934665603L;
        if(!Car.Legacy){
            hash=unchecked((hash^(long)Car.Version)*1099511628211L);
            foreach(double value in new[]{Car.Mass,Car.WheelPower,Car.DriveForce,Car.BrakeForce,Car.LateralGrip,Car.Drag,Car.Downforce,Car.MaxYawRate})
                hash=unchecked((hash^BitConverter.DoubleToInt64Bits(value))*1099511628211L);
        }
        if(Car.TrimIdentity!=0)hash=unchecked((hash^(long)(32+Car.TrimIdentity))*1099511628211L);
        if(Car.Version>=SimulationVersion.Corridor){
            foreach(var point in Track.Controls){
                hash=unchecked((hash^BitConverter.DoubleToInt64Bits(point.X))*1099511628211L);
                hash=unchecked((hash^BitConverter.DoubleToInt64Bits(point.Z))*1099511628211L);
            }
            foreach(var plane in Track.TimingPlanes)
                foreach(double value in new[]{plane.Point.X,plane.Point.Z,plane.Normal.X,plane.Normal.Z})
                    hash=unchecked((hash^BitConverter.DoubleToInt64Bits(value))*1099511628211L);
        }
        for (int i = 0; i <= Finish; i++)
        {
            hash = unchecked((hash ^ BitConverter.DoubleToInt64Bits(Distance[i])) * 1099511628211L);
            hash = unchecked((hash ^ BitConverter.DoubleToInt64Bits(Speed[i])) * 1099511628211L);
        }
        return hash;
    }
}

// The controller requests one feasible net acceleration per distance interval.
// Integrate it analytically inside a fixed tick; a tick can cross several intervals.
public sealed class TimeTrial : ITrial
{
    public const double StepSeconds = 1d / 60;
    public SpeedPlan Plan { get; }
    public int Edge { get; private set; }
    public double EdgeTime { get; private set; }
    public int Steps { get; private set; }
    public List<double> Splits { get; } = new(); // cumulative interpolated crossing times
    public bool Finished => Edge == Plan.Finish;
    public double Elapsed => Finished ? Splits[^1] : Steps * StepSeconds;
    public double Acceleration => Finished ? 0 : Plan.Acceleration(Edge);
    public double Speed => Plan.Speed[Edge] + Acceleration * EdgeTime;
    public double Distance => Plan.Distance[Edge] + EdgeTime * (Plan.Speed[Edge] + Acceleration * EdgeTime / 2);
    public Station Pose => Plan.Track.Sample(Distance);

    public TimeTrial(SpeedPlan plan) => Plan = plan;

    public void Step()
    {
        if (Finished) return;
        double remaining = StepSeconds;
        while (remaining > 0 && !Finished)
        {
            double sum = Plan.Speed[Edge] + Plan.Speed[Edge + 1];
            if (sum <= 0) throw new InvalidOperationException("Immobile speed interval");
            double duration = 2 * (Plan.Distance[Edge + 1] - Plan.Distance[Edge]) / sum;
            double toBoundary = duration - EdgeTime;
            if (remaining < toBoundary)
            {
                EdgeTime += remaining;
                break;
            }
            remaining -= toBoundary;
            Edge++;
            EdgeTime = 0;
            if (Plan.Sector[Edge] != 0) Splits.Add((Steps + 1) * StepSeconds - remaining);
        }
        Steps++;
    }

    public void Restore(int edge, double edgeTime, int steps, IEnumerable<double> splits)
    {
        if (edge < 0 || edge > Plan.Finish || edgeTime < 0 || !double.IsFinite(edgeTime) || steps < 0)
            throw new ArgumentException("Invalid time trial snapshot");
        Edge = edge;
        EdgeTime = edgeTime;
        Steps = steps;
        Splits.Clear();
        Splits.AddRange(splits);
    }
}
