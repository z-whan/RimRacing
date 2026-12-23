using System;
using System.IO;
using System.Threading;
using RimRacing.Core;

namespace RimRacing.Presentation;

internal readonly record struct EngineTone(int Id, double Rpm, double Load, int Gear, double Level, double Pan, double Doppler, bool Staged=false);
internal readonly record struct SoundCar(CarTelemetry Telemetry, V Forward);
internal readonly record struct EngineListening(double Range, int NearLimit, double StereoWidth) {
    internal const int DefaultRange=120, MinRange=40, MaxRange=200;
    internal static readonly EngineListening Default=new(DefaultRange,EngineScene.Near,1);
}

// One immutable camera selection travels with each plan. Only the render thread owns voice state.
public enum EngineMic { Map, Cockpit, Chase, Trackside }
public readonly record struct EnginePerspective(EngineMic Mic, int? Focus=null);

internal sealed class EnginePlan(EngineTone[] tones, double farShare=0, EnginePerspective perspective=default) {
    internal EnginePerspective Perspective {get;}=perspective;
    internal ReadOnlySpan<EngineTone> Tones=>tones;
    internal double FarShare {get;}=farShare;
}

// The planner owns slot assignment and crossfades. The callback only sees mix targets.
internal sealed class EngineScene {
    internal const int Near=5, Layers=3, Count=Near+Layers;
    // Full volume leaves a lot of room: a whole grid peaks near a quarter of the scale.
    internal const double MaxVolume=3;
    readonly int[] near=new int[Near];
    readonly double[] share=new double[Near];
    internal EngineScene()=>Array.Fill(near,-1);

    internal EnginePlan Plan(ReadOnlySpan<SoundCar> cars, V camera, double viewWidth, double volume,
        EngineListening listening, double seconds, EnginePerspective perspective=default) {
        var mic=perspective.Mic;
        bool follows=mic is EngineMic.Cockpit or EngineMic.Chase;
        if(follows && (perspective.Focus is not int slotId || (uint)slotId>=(uint)cars.Length)){
            perspective=default;mic=EngineMic.Map;follows=false;
        }
        double rolloff=mic switch {EngineMic.Trackside=>.048, EngineMic.Cockpit=>.072, _=>.12};
        double propagation=mic==EngineMic.Trackside?123:170;
        double crowdGain=mic==EngineMic.Trackside?.50:.62;
        var plan = new EngineTone[Count];
        Span<double> priority=stackalloc double[cars.Length];
        Span<double> desired=stackalloc double[cars.Length];
        Span<EngineTone> field=stackalloc EngineTone[cars.Length];
        priority.Clear();desired.Clear();field.Clear();
        double range=listening.Range, height=Math.Max(3,viewWidth*.29);
        double total=0;
        for (int i = 0; i < cars.Length; i++) {
            var t = cars[i].Telemetry;
            if (t.Redline <= 0 || t.State == MotorState.Retired) continue;
            var delta = t.Position - camera;
            double distance = Math.Sqrt(delta.Dot(delta) + height * height);
            double relative=distance/range;
            if(relative>=1)continue;
            double attenuation=relative/rolloff;
            double gain=(1-Smooth(relative,.70,1))/(1+attenuation*attenuation);
            double radial = delta.Dot(cars[i].Forward) * t.Speed / distance;
            if (t.State == MotorState.Reverse) radial = -radial;
            double motion=Math.Clamp(propagation/(propagation+radial),.82,1.22);
            double load = Math.Clamp(t.Load, 0, 1);
            double level = gain * (.33 + .67 * Math.Sqrt(load));
            if(follows)level*=i==perspective.Focus?1.24:(mic==EngineMic.Cockpit?.24:.58);
            if (t.State == MotorState.Launch) level *= .60;
            if (t.State == MotorState.Finished) level *= .48;
            field[i] = new(i,Math.Max(1400,t.Rpm),load,t.Gear,level,
                listening.StereoWidth*Math.Clamp(delta.X/distance,-.94,.94),motion,t.State==MotorState.Launch);
            desired[i]=1-Smooth(relative,.14,.30);
            priority[i]=level*desired[i]*(Array.IndexOf(near,i)>=0?1.22:1);
            total+=level*level;
        }
        Span<bool> chosen=stackalloc bool[cars.Length];
        chosen.Clear();
        for(int n=0;n<listening.NearLimit;n++){
            int best=-1;
            for (int i=0;i<cars.Length;i++)
                if (!chosen[i] && priority[i]>0 && (best<0 || priority[i]>priority[best])) best=i;
            if (best<0) break;
            chosen[best]=true;
        }
        double step=Math.Clamp(seconds/.16,0,1);
        for(int n=0;n<Near;n++){
            int i=near[n];
            if(i<0)continue;
            double target=n<listening.NearLimit && i<cars.Length && chosen[i]?desired[i]:0;
            share[n]+=Math.Clamp(target-share[n],-step,step);
            if(target==0 && share[n]<=0)near[n]=-1;
        }
        for(int i=0;i<cars.Length;i++){
            if(!chosen[i] || Array.IndexOf(near,i)>=0)continue;
            int slot=Array.IndexOf(near,-1,0,listening.NearLimit);
            if(slot<0)break;
            near[slot]=i;share[slot]=Math.Min(desired[i],step);
        }

        Span<double> far=stackalloc double[cars.Length];
        double distant=0;
        int contributors=0;
        for(int i=0;i<field.Length;i++){
            var tone=field[i];
            int slot=Array.IndexOf(near,i);
            double close=slot<0?0:share[slot];
            if(slot>=0)plan[slot]=tone with {Level=tone.Level*Math.Sqrt(close)};
            far[i]=tone.Level*tone.Level*(1-close);
            distant+=far[i];
            if(far[i]>1e-10)contributors++;
        }
        Span<FarLayer> layers=stackalloc FarLayer[Layers];
        layers.Clear();
        for(int i=0;i<field.Length;i++){
            if(far[i]<=0)continue;
            var t=field[i];
            double pitch=Math.Clamp((t.Rpm-2200)/4000,0,Layers-1);
            // Broadening a group also retains independent layers when grid RPMs coincide.
            double spread=contributors>1?.12:0;
            for(int n=0;n<Layers;n++){
                double weight=(1-spread)*Math.Max(0,1-Math.Abs(pitch-n))+spread/Layers;
                layers[n].Add(t,far[i]*weight);
            }
        }
        for(int n=0;n<Layers;n++){
            var l=layers[n];
            if(l.Power<=0)continue;
            double detune=contributors>1?1+.024*(n-1):1;
            plan[Near+n]=new(-2-n,l.Rpm/l.Power*detune,l.Load/l.Power,0,
                crowdGain*Math.Sqrt(l.Power),.66*l.Pan/l.Power,1);
        }
        // The gain depends on the unsplit field. LOD changes cannot change the bus compressor.
        double master=.84*Math.Clamp(volume,0,MaxVolume)/Math.Sqrt(1+Count*total);
        for(int n=0;n<Count;n++)plan[n]=plan[n] with {Level=master*plan[n].Level};
        return new EnginePlan(plan,total>0?Math.Clamp(distant/total,0,1):0,perspective);
    }

    static double Smooth(double x,double start,double end){
        double t=Math.Clamp((x-start)/(end-start),0,1);
        return t*t*(3-2*t);
    }

    struct FarLayer {
        internal double Power,Rpm,Load,Pan;
        internal void Add(EngineTone tone,double power){
            Power+=power;Rpm+=tone.Rpm*power;Load+=tone.Load*power;Pan+=tone.Pan*power;
        }
    }
}

internal sealed class EngineMix {
    internal const int Rate=32000;
    internal static readonly int[] BandRpm={1800,5400,9600,7200};
    readonly float[][] bank;
    readonly Voice[] voices=new Voice[EngineScene.Count];
    EnginePlan plan=new(new EngineTone[EngineScene.Count]);
    internal void Publish(EnginePlan next)=>Volatile.Write(ref plan,next);
    internal EngineMix(float[][] loops) {
        bank=loops;
        for(int i=0;i<voices.Length;i++)voices[i]=new Voice(i);
    }
    internal static float[][] Load(string folder)=>LoadClips(folder,new[]{"Idle","Pull","Open","Overrun"});

    internal static float[][] LoadClips(string folder,string[] names) {
        var loops=new float[names.Length][];
        for(int i=0;i<names.Length;i++){
            using var r=new BinaryReader(File.OpenRead(Path.Combine(folder,names[i]+".wav")));
            // The four checked-in assets are canonical mono PCM WAVs from GenerateEngines.py.
            r.BaseStream.Position=20;
            if(r.ReadUInt16()!=1 || r.ReadUInt16()!=1 || r.ReadInt32()!=Rate)throw new InvalidDataException(names[i]);
            r.BaseStream.Position=34;
            if(r.ReadUInt16()!=16 || r.ReadUInt32()!=0x61746164)throw new InvalidDataException(names[i]);
            int count=r.ReadInt32()/2;
            loops[i]=new float[count];
            for(int j=0;j<count;j++)loops[i][j]=r.ReadInt16()/32768f;
        }
        return loops;
    }
    internal EnginePlan Render(Span<float> stereo) {
        stereo.Clear();
        var snapshot=Volatile.Read(ref plan);
        var frame=snapshot.Tones;
        int? cab=snapshot.Perspective.Mic==EngineMic.Cockpit?snapshot.Perspective.Focus:null;
        for(int i=0;i<voices.Length;i++)voices[i].Add(stereo,bank,frame[i],i>=EngineScene.Near,cab);
        // Above full volume the loudest peaks bend instead of breaking off.
        for(int i=0;i<stereo.Length;i++){
            float x=Math.Abs(stereo[i]);
            if(x>Knee)stereo[i]=MathF.CopySign(Knee+(1-Knee)*MathF.Tanh((x-Knee)/(1-Knee)),stereo[i]);
        }
        return snapshot;
    }
    const float Knee=.75f;
    internal int ActiveNear {
        get{
            int count=0;
            for(int i=0;i<EngineScene.Near;i++)if(voices[i].Active)count++;
            return count;
        }
    }
    sealed class Voice {
        int id=int.MinValue,gear;
        double rpm,load,level,pan,doppler=1,cut,blip,filter;
        double seconds, shaft, hiss, rumble, smoothCut;
        uint random=13871;
        readonly double[] phase=new double[4];
        internal Voice(int slot){random+=(uint)slot*123457;for(int i=0;i<4;i++)phase[i]=((slot+1)*6371+i*1103)%32000;}
        internal bool Active=>level>=.00025;
        internal void Add(Span<float> output,float[][] bank,EngineTone t,bool crowd,int? cockpitCar) {
            bool replace=t.Level>0 && id!=t.Id;
            if(replace && level<.00025) {
                id=t.Id;gear=t.Gear;rpm=t.Rpm;load=t.Load;pan=t.Pan;doppler=t.Doppler;cut=blip=0;replace=false;
            }
            if(!replace && t.Level>0 && gear!=t.Gear){
                if(gear>0 && t.Gear>0){if(t.Gear>gear)cut=1;else blip=1;}
                gear=t.Gear;
            }
            if(level<.00001 && t.Level<=0)return;
            bool cab=id==cockpitCar;
            // Control interpolation per 32 samples, keeps the PCM callback independent of the simulation tick rate.
            for(int p=0;p+1<output.Length;) {
                int frames=Math.Min(32,(output.Length-p)/2);
                double dt=frames/(double)Rate;
                level+=( (replace?0:t.Level)-level)*(1-Math.Exp(-dt/(replace?.012:.035)));
                if(t.Level>0 && !replace) {
                    double follow=1-Math.Exp(-dt/.027);
                    rpm+=(t.Rpm-rpm)*follow;load+=(t.Load-load)*follow;
                    pan+=(t.Pan-pan)*follow;doppler+=(t.Doppler-doppler)*follow;
                }
                cut*=Math.Exp(-dt/.063);blip*=Math.Exp(-dt/.082);
                seconds+=dt;
                // Each staged engine feathers its throttle independently. Keep dash RPM as the centre.
                double feather=t.Staged?Math.Sin(seconds*(4.2+.19*(id%7))+id*1.7)
                    + .4*Math.Sin(seconds*(9.4+.13*(id%5))+id):0;
                double rev=Math.Max(1300,rpm*(1+.14*blip-.045*cut+.030*feather));
                int low=rev<BandRpm[1]?0:1,high=low+1;
                double blend=Math.Clamp((rev-BandRpm[low])/(BandRpm[high]-BandRpm[low]),0,1);
                double coast=Math.Clamp((1-load)*.64-.45*blip,0,.68)*Math.Clamp((rev-2200)/2500,0,1);
                smoothCut+=(cut-smoothCut)*.38;
                double gap=Math.Clamp(1.63*smoothCut,0,.94);
                double gain=level*(1+.08*feather)*(1+.30*blip);
                double spin=rev*doppler/60/Rate;
                double whine=(cab?.092:.029)*load;
                double wind=(cab?.13:.05)*Math.Min(1,rev/9800);
                double thump=gap*(1-gap)*2.4;
                double left=gain*Math.Sqrt((1-pan)*.5),right=gain*Math.Sqrt((1+pan)*.5);
                for(int end=p+2*frames;p<end;p+=2){
                    double sample=(1-coast)*((1-blend)*Next(bank,low,rev)+blend*Next(bank,high,rev));
                    sample+=coast*Next(bank,3,rev);
                    if(crowd){filter+=.095*(sample-filter);sample=filter;}
                    else {
                        shaft+=spin; if(shaft>=1)shaft--;
                        random=unchecked(random*1664525u+1013904223u);
                        double noise=random/2147483648.0-1;
                        hiss+=.33*(noise-hiss);rumble+=.032*(noise-rumble);
                        sample=sample*(1-gap)+whine*Math.Sin(shaft*(2*Math.PI*10))
                            +wind*(hiss+rumble*3)+thump*(.35*hiss+rumble*2.2);
                        filter+=(cab?.45:.78)*(sample-filter);
                        sample=filter;
                    }
                    output[p]+=(float)(sample*left);output[p+1]+=(float)(sample*right);
                }
            }
        }
        double Next(float[][] bank,int i,double rev){
            var wave=bank[i];double pos=phase[i];int index=(int)pos;
            int next=index+1==wave.Length?0:index+1;
            double sample=wave[index]+(wave[next]-wave[index])*(pos-index);
            pos+=Math.Clamp(rev*doppler/BandRpm[i],.33,3.5);
            phase[i]=pos>=wave.Length?pos-wave.Length:pos;
            return sample;
        }
    }
}
