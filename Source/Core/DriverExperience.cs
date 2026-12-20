using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public sealed class DriverExperience
{
    public long PracticeMetres {get;set;}
    public long RaceMetres {get;set;}
    public Dictionary<string,long> Courses {get;set;}=new();
    // Missing weighted totals in pre-career saves represent learning at 1x.
    public double? LearnedPractice {get;set;}
    public double? LearnedRace {get;set;}
    // Capture once, on the first new colony credit. A read (including a preview)
    // must never rebase a veteran or consume any of the old weighted distance.
    public sealed record StartingMileage(double Practice,double Race);
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public StartingMileage TrainingStart {get;set;}
    // Save the slider as tenths. Only the rate for new mileage depends on this option.
    internal const int MinGrowth=5,NormalGrowth=10,MaxGrowth=50,QuickGrowth=50;
    internal const double MaxLearning=2*MaxGrowth/10d;
    internal static double Learning(double factor,int tenths)=>
        Learning(factor)*(Math.Clamp(tenths,MinGrowth,MaxGrowth)/10d);
    public static double Learning(double factor){
        double speed=Math.Max(0,factor);
        return 2*(speed/(1+speed));
    }
    public void Credit(string course,long practice,long race,double practiceRate=1,double raceRate=1)=>
        Add(course,practice,race,practiceRate,raceRate,true);
    internal void LogProfessional(string course,long practice,long race)=>Add(course,practice,race,1,1,false);
    void Add(string course,long practice,long race,double practiceRate,double raceRate,bool training){
        if(practice<0 || race<0)throw new ArgumentOutOfRangeException();
        if(practice==0 && race==0)return;
        ArgumentNullException.ThrowIfNull(course);
        if(training)TrainingStart??=new(LearnedPractice??PracticeMetres,LearnedRace??RaceMetres);
        LearnedPractice=(LearnedPractice??PracticeMetres)+practice*practiceRate;
        LearnedRace=(LearnedRace??RaceMetres)+race*raceRate;
        PracticeMetres+=practice;RaceMetres+=race;
        Courses.TryGetValue(course,out var old);Courses[course]=old+practice+race;
    }
    public long Known(string course,string venue=null){
        long known=course==null?0:Courses.GetValueOrDefault(course);
        if(venue!=null){
            string prefix=venue+"/";
            foreach(var entry in Courses)
                if(entry.Key!=course && entry.Key.StartsWith(prefix,StringComparison.Ordinal))known+=entry.Value;
        }
        return known;
    }
    public DriverProfile Apply(DriverProfile talent,string course,double backgroundPractice=0,double backgroundRace=0,string venue=null){
        static double Gain(long metres,double scale)=>metres/(metres+scale);
        long known=Known(course,venue);
        double local=Gain(known,4000);
        double p=(LearnedPractice??PracticeMetres)+backgroundPractice,r=(LearnedRace??RaceMetres)+backgroundRace;
        if(p==0 && r==0 && known==0)return talent;
        double p0=TrainingStart==null?p:TrainingStart.Practice+backgroundPractice;
        double r0=TrainingStart==null?r:TrainingStart.Race+backgroundRace;
        double pace=Grow(talent.Pace,p+.65*r,p0+.65*r0,32000);
        double consistency=Grow(talent.Consistency,p+.85*r,p0+.85*r0,22000);
        return talent with{
            Pace=pace+(1-pace)*.03*local,
            Consistency=consistency+(1-consistency)*.04*local,
            Racecraft=Grow(talent.Racecraft,r,r0,21000),
            TrainedTyreManagement=Grow(talent.TyreManagement,.75*p+r,.75*p0+r0,23500),
            ReactionAdjustment=.14*(r/(r+18000))
        };
    }

    // The original learning curve closes 60% of the remaining gap at 1.5
    // scales. Beyond that point the marginal distance credit tends smoothly
    // to 30..70% depending on this ability alone. It never reaches zero.
    static double Grow(double initial,double metres,double credited,double scale){
        static double Taper(double m,double k){
            double x=Math.Max(0,m-1.5*k);
            return x*x/(x+k);
        }
        if(metres>credited && metres>1.5*scale){
            double discount=Math.Clamp(1.4-1.5*initial,.30,.70);
            metres-=discount*(Taper(metres,scale)-Taper(credited,scale));
        }
        return initial+(1-initial)*(metres/(metres+scale));
    }
}
