using System;

namespace RimRacing.Core;

// Negative Form asks for more of the car. The reported performance shock
// flips the sign. A single uniform draw picks both side and magnitude.
internal static partial class DriverForm {
    const double Size=4294967296d;
    const int Steps=1024;
    // Integrate the upper tail backwards so rare events retain precision.
    static readonly double[] Tail=Build();
    static double[] Build(){
        var result=new double[8*Steps+1];
        static double Bell(double x)=>Math.Exp(-.5*x*x);
        double high=Bell(8);
        for(int i=result.Length-2;i>=0;i--){
            double low=Bell((double)i/Steps);
            result[i]=result[i+1]+(low+4*Bell((i+.5)/Steps)+high)/(6*Steps);
            high=low;
        }
        double factor=.5/result[0];
        for(int i=0;i<result.Length;i++)result[i]*=factor;
        result[0]=.5;
        return result;
    }
    internal static double Normal(double p){
        double t=Math.Min(p,1-p);
        int a=0,b=Tail.Length-1;
        while(b-a>1){
            int m=(a+b)/2;
            if(Tail[m]>=t)a=m;else b=m;
        }
        return (p<.5?-1:1)*(a+(Tail[a]-t)/(Tail[a]-Tail[b]))/Steps;
    }
    static double Probability(double x){
        double at=Math.Abs(x)*Steps;
        if(at>=Tail.Length-1)return x<0?0:1;
        int i=(int)at;
        double t=Tail[i]+(at-i)*(Tail[i+1]-Tail[i]);
        return x<0?t:1-t;
    }
    // X is positive for a good performance. P(X>0) equals the right
    // scale divided by the sum of both scales. The right scale is fixed.
    internal static double GoodMass(double c){
        double p=c<.8?1/(2+3.5*(.8-c)):.5+.5*(c-.8);
        // Boundaries are whole bins and draws are bin centres. A split
        // cannot hit the zero sentinel used by a driver who hasn't started.
        return Math.Round(p*Size)/Size;
    }
    internal static double Unit(double u)=>(Math.Min(Size-1,Math.Floor(u*Size))+.5)/Size;
    // Map a single midpoint to a half-normal quantile on the selected
    // side. Negative stored values increase the driver's demand.
    internal static double Split(double u,double good){
        bool gain=u<good;
        double mass=gain?good:1-good;
        double half=(gain?u:1-u)*.5/mass;
        return (gain?1:-1)*(.04*mass)*Normal(half);
    }
    // Independent lap innovation from immutable identity, never the
    // mutable stream used for short intervals, hesitations and reaction.
    static double LapUnit(int id,int seed,int lap){
        unchecked{
            ulong x=((ulong)(uint)seed<<32)|(uint)id;
            x+=0x9e3779b97f4a7c15UL*(ulong)lap;
            x=(x^(x>>30))*0xbf58476d1ce4e5b9UL;
            x=(x^(x>>27))*0x94d049bb133111ebUL;
            return ((uint)((x^(x>>31))>>32)+.5)/Size;
        }
    }
    // Correlate the latent normals before mapping to the two-piece
    // distribution. Adding skewed samples would move its mode.
    internal static double Sample(double day,int seed,int id,int lap,double good,double rho){
        if(lap==0 || rho==1)return Split(day,good);
        double z=Math.Sqrt(rho)*Normal(day)+Math.Sqrt(1-rho)*Normal(LapUnit(id,seed,lap));
        return Split(Unit(Probability(z)),good);
    }
    // A fixed conversion keeps the rarest finite quantiles inside the
    // save range without clipping. Scale back only in the driving target.
    internal static double Stored(double day,double p,int seed=0,int id=0,int lap=0)=>
        .6*Sample(day,seed,id,lap,p,.82);
    internal static double Weight(bool qualifying,double p)=>(qualifying?.011:.009)/(.024*p);
}

public sealed partial class DriverState {
    internal void StepPerformance(bool qualifying,bool session,bool shortTerm){
        if(Remaining==0){
            double c=Profile.Consistency,p=DriverForm.GoodMass(c);
            if(session && SessionForm==0)
                SessionForm=DriverForm.Stored(DriverForm.Unit(Draw()),p);
            else if(!session && shortTerm && !MutedSessionSample){Draw();MutedSessionSample=true;}
            Remaining=shortTerm?150+(int)(Draw()*210):150;
            Hesitating=shortTerm && Draw()<.045*(1-c);
            if(Hesitating)Hesitations++;
            // Preserve the short variation and operating margin of the
            // median professional (0.92) for every driver. Low consistency
            // changes the downside, not the neutral car or positive ceiling.
            Target=SessionForm*DriverForm.Weight(qualifying,p)
                +.3376*((shortTerm?(Draw()-.5)*.26:0)+(Hesitating?.14:0));
        }
        Remaining--;
        Form+=(Target-Form)*.018;
        Reserve+=(.006-Reserve)*.026;
    }
    internal void BeginFlyingLap(int seed,int lap){
        // The initial draw is reproducible even after a mid-lap reload.
        // Do not advance the live short-term stream at a timing line.
        double day=DriverForm.Unit(Start(Profile,seed).Draw());
        double p=DriverForm.GoodMass(Profile.Consistency);
        double next=DriverForm.Stored(day,p,seed,Profile.Id,lap);
        Target+=DriverForm.Weight(true,p)*(next-SessionForm);
        SessionForm=next;
    }
}
