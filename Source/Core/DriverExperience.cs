using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public sealed class DriverExperience
{
    public long PracticeMetres {get;set;}
    public long RaceMetres {get;set;}
    public Dictionary<string,long> Courses {get;set;}=new();
    // Missing weighted totals in pre-career saves represent learning at 1x.
    public double? LearnedPractice {get;set;}
    public double? LearnedRace {get;set;}
    public static double Learning(double factor){
        double speed=Math.Max(0,factor);
        return 2*(speed/(1+speed));
    }
    public void Credit(string course,long practice,long race,double practiceRate=1,double raceRate=1){
        if(practice<0 || race<0)throw new ArgumentOutOfRangeException();
        if(practice==0 && race==0)return;
        ArgumentNullException.ThrowIfNull(course);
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
        double Grow(double initial,double metres,double scale)=>initial+(1-initial)*(metres/(metres+scale));
        double p=(LearnedPractice??PracticeMetres)+backgroundPractice,r=(LearnedRace??RaceMetres)+backgroundRace;
        double pace=Grow(talent.Pace,p+.65*r,32000);
        double consistency=Grow(talent.Consistency,p+.85*r,22000);
        if(p==0 && r==0 && known==0)return talent;
        return talent with{
            Pace=pace+(1-pace)*.03*local,
            Consistency=consistency+(1-consistency)*.04*local,
            Racecraft=Grow(talent.Racecraft,r,21000),
            TrainedTyreManagement=Grow(talent.TyreManagement,.75*p+r,23500),
            ReactionAdjustment=.14*(r/(r+18000))
        };
    }
}
