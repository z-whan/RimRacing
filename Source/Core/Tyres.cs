using System;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public enum Compound { Medium, Soft, Hard }
public enum StintPace { Normal, Push, Conserve }

public sealed class TyreSet
{
    public Compound Compound {get;set;}
    // Billionths consumed: deterministic accumulation and exact save/load.
    public int Used {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int FittedLap {get;set;}
    public long QualifyingWear {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int AtLine {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public StintPace LineMode {get;set;}
    internal bool FixedFresh;
    // Like FixedFresh this is derived from the session on restore.
    internal bool Endurance;
    internal static TyreSet Fresh(SimulationVersion version,Compound tyre=Compound.Medium)=>
        new(){Endurance=version>=SimulationVersion.Endurance,Compound=tyre};
    internal void UseQualifyingRule(){
        // An older active qualifying save carries measured wear in Used.
        QualifyingWear+=Used;Used=0;Compound=Compound.Soft;FixedFresh=true;
    }
    // The dashboard measures usable tread. Below zero tread the internal
    // counter still integrates distance until grip reaches its flat minimum.
    [JsonIgnore] public double Remaining=>Math.Max(0,1-Used/1e9);
    internal static int WearLimit(SimulationVersion version)=>version>=SimulationVersion.Endurance?EnduranceLimit:1000000000;
    internal static int EnduranceLimit=>
#if S8_LAB
        LabSettings.Current.CappedWear?1000000000:
#endif
        2000000000;
    [JsonIgnore] public double Grip=>GripAt(Compound,Used/1e9,Endurance);
    internal static double ForecastGrip(Compound compound,double used,double additionalWear)=>GripAt(compound,Math.Clamp(used+additionalWear,0,1));
    // One bounded track-wide dampness input. The cooler, slick surface
    // penalises the harder compounds and a worn set a little more. The
    // strategist samples this same curve, without predicting the weather.
    internal static double GripAt(Compound compound,double wear,bool endurance=false,int water=0){
            if(endurance){
                // Progressive loss followed by a smooth late drop. The tyre
                // remains driveable after the usable tread is exhausted.
                double excess=wear-1;
                if(excess>0)wear=1;
                double w2=wear*wear,w4=w2*w2,w8=w4*w4;
#if S8_LAB
                // In alternate allocations the middle three compounds keep
                // their original grip and life, regardless of their slot.
                int grade=LabSettings.Current.Grade(compound);
                compound=LabSettings.Curve(grade);
#endif
                double grip=compound switch {
                    Compound.Soft=>1.09-.014*wear-.074*w2-.180*w8,
                    Compound.Hard=>.983-.014*wear-.053*w2-.104*w8,
                    _=>1.02-.013*wear-.052*w2-.135*w8
                };
#if S8_LAB
                var profile=LabSettings.Current.Profile(compound);
                if(profile!=null)grip=profile.Grip(wear,w2,w8);
                if(grade==1)grip-=.023;
                if(grade==5)grip+=.035;
#endif
                if(excess>0){
                    // Match value and slope at nominal end of life. The
                    // slope reaches zero at the physical minimum (2x life).
                    double slope=compound switch {Compound.Soft=>1.602,Compound.Hard=>.952,_=>1.197};
#if S8_LAB
                    if(profile!=null)slope=profile.EndSlope;
#endif
                    double fall=grip-.70;
                    double tail=Math.Max(0,1-excess);
                    grip-=fall*slope*excess/(fall*tail*tail+slope*excess);
                }
#if S8_LAB
                grip*=LabSettings.Current.Grip;
#endif
                if(water>0){
                    double loss=compound switch {Compound.Hard=>.060,Compound.Soft=>.040,_=>.050};
                    grip*=1-(loss+.02*wear)*water/600d;
                }
                return grip;
            }
            return
#if S8_LAB
                LabSettings.Current.Grip *
#endif
                (compound switch {
                Compound.Soft=>1.09-0.23*wear*wear,
                Compound.Hard=>0.96-0.055*wear,
                _=>1.02-0.12*wear*(0.5+0.5*wear)
            });
    }
    internal static double Life(Compound compound,bool endurance=false,bool grandPrix=false)=>
#if S8_LAB
        grandPrix && LabSettings.Current.Allocation!=0 ? LabSettings.Current.Tread(compound) :
        LabSettings.Current.Life * (endurance?LabSettings.Current.Profile(compound)?.LifeFactor??1:1) *
#endif
        (grandPrix ? compound switch {Compound.Soft=>2250,Compound.Hard=>4250,_=>3140} :
            endurance ? compound switch {Compound.Soft=>2110,Compound.Hard=>4470,_=>3140} :
            compound switch {Compound.Soft=>2200,Compound.Hard=>4300,_=>2750});
    internal const double Rolling=.36;
    internal static double Scrub(StintPace pace)=>pace switch {
        StintPace.Push=>1.38,StintPace.Conserve=>.71,_=>1
    };
    internal static double ScrubFactor(double ability,bool grandPrix)=>
        grandPrix?1.85-1.08*ability:1.48-.96*ability;
    public void Roll(double metres,double longitudinal,double lateral,double available,DriverState driver=null,double contest=0,
        StintPace pace=StintPace.Normal,bool grandPrix=false,int scrubPercent=0){
        double load=Math.Clamp(Math.Sqrt(longitudinal*longitudinal+lateral*lateral)/available,0,1);
        double life=Life(Compound,Endurance,grandPrix);
        // Mode approximates slip and surface temperature under combined
        // load. It changes neither free rolling wear nor the force ceiling.
        double extra=(Endurance?1.11*Scrub(pace):.9)*load*load;
        if(driver!=null){
            // Load-dependent scrub and corrective steering consume tread. Rolling wear is common.
            extra*=ScrubFactor(driver.Profile.TyreManagement,grandPrix)+.45*Math.Abs(driver.Form)+.32*contest;
        }
        if(grandPrix)extra*=1+scrubPercent*.01;
        int delta=(int)Math.Round(1e9*metres*((Endurance?Rolling:.45)+extra)/life);
        if(FixedFresh){QualifyingWear+=delta;return;}
        Used=(int)Math.Min(Endurance?EnduranceLimit:1000000000,(long)Used+delta);
    }
}
