using System;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public enum Compound { Medium, Soft, Hard }

public sealed class TyreSet
{
    public Compound Compound {get;set;}
    // Billionths consumed: deterministic accumulation and exact save/load.
    public int Used {get;set;}
    public long QualifyingWear {get;set;}
    internal bool FixedFresh;
    internal void UseQualifyingRule(){
        // An older active qualifying save carries measured wear in Used.
        QualifyingWear+=Used;Used=0;Compound=Compound.Soft;FixedFresh=true;
    }
    [JsonIgnore] public double Remaining=>1-Used/1e9;
    [JsonIgnore] public double Grip=>GripAt(Compound,Used/1e9);
    internal static double ForecastGrip(Compound compound,double used,double additionalWear)=>GripAt(compound,Math.Clamp(used+additionalWear,0,1));
    internal static double GripAt(Compound compound,double wear){
            return compound switch {
                Compound.Soft=>1.09-0.23*wear*wear,
                Compound.Hard=>0.96-0.055*wear,
                _=>1.02-0.12*wear*(0.5+0.5*wear)
            };
    }
    internal static double Life(Compound compound)=>compound switch {Compound.Soft=>2200,Compound.Hard=>4300,_=>2750};
    public void Roll(double metres,double longitudinal,double lateral,double available,DriverState driver=null,double contest=0){
        double load=Math.Clamp(Math.Sqrt(longitudinal*longitudinal+lateral*lateral)/available,0,1);
        double life=Life(Compound);
        double extra=.9*load*load;
        if(driver!=null){
            // Load-dependent scrub and corrective steering consume tread. Rolling wear is common.
            extra*=1.48-.96*driver.Profile.TyreManagement+.45*Math.Abs(driver.Form)+.32*contest;
        }
        int delta=(int)Math.Round(1e9*metres*(0.45+extra)/life);
        if(FixedFresh){QualifyingWear+=delta;return;}
        Used=Math.Min(1000000000,Used+delta);
    }
}
