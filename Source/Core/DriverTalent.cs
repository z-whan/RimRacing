using System;

namespace RimRacing.Core;

internal static class DriverTalent
{
    static double Draw(ref uint state){
        uint z=unchecked(state+=0x9e3779b9u);
        z=unchecked((z^(z>>16))*0x85ebca6bu);
        z=unchecked((z^(z>>13))*0xc2b2ae35u);
        return (z^(z>>16))/4294967296d;
    }
    internal static DriverProfile Generate(int id,int worldSeed){
        uint state=unchecked((uint)worldSeed ^ (uint)id*2654435761u);
        // A binary fraction with ten fractional bits round-trips through the game JSON writer.
        double Rating(double minimum,double range)=>Math.Round((minimum+range*Draw(ref state))*1024)/1024;
        return new(id,Rating(.40,.56),Rating(.38,.58),Rating(.38,.58),Rating(.08,.84));
    }
    internal static DriverProfile Professional(int id,int worldSeed){
        var r=new Random(unchecked(id*997+worldSeed*7919));
        double Major()=>r.Next(85,100)/100d;
        return new(id,Major(),Major(),Major(),r.Next(22,94)/100d){TrainedTyreManagement=r.Next(76,98)/100d};
    }
    internal static DriverProfile Colonist(int id,int worldSeed){
        var original=Generate(id,worldSeed);
        double Centre(double v,double low,double width)=>Math.Round((.47+.26*(v-low)/width)*1024)/1024;
        var profile=original with {Pace=Centre(original.Pace,.40,.56),Consistency=Centre(original.Consistency,.38,.58),
            Racecraft=Centre(original.Racecraft,.38,.58),TrainedTyreManagement=Centre(original.TyreManagement,.40,.56)};
        // One independent roll per person. Preserve all four original draws, including driving style.
        uint state=unchecked((uint)worldSeed*0x9e3779b9u ^ (uint)id*0x85ebca6bu ^ 0x6ae18c93u);
        if(Draw(ref state)>=.01)return profile;
        int skill=(int)(Draw(ref state)*4);
        // The minimum of three draws favours the bottom of the displayed 74..90 band.
        double tail=Math.Min(Draw(ref state),Math.Min(Draw(ref state),Draw(ref state)));
        double rating=Math.Round((.736+.164*tail)*1024)/1024;
        return skill switch {
            0=>profile with {Pace=rating},
            1=>profile with {Consistency=rating},
            2=>profile with {Racecraft=rating},
            _=>profile with {TrainedTyreManagement=rating}
        };
    }
    internal readonly record struct Specialist(double Pace,double Consistency,double Racecraft,double Tyres);
    internal static DriverProfile Effective(DriverProfile talent,double conscious,double hands,double sight,double rest,
        Specialist specialist=default){
        static double Response(double x)=>x<=1?Math.Clamp(x,0,1)-1:(x-1)/(x-.5);
        double c=Response(conscious),m=Response(hands),s=Response(sight);
        double fatigue=Math.Clamp((.5-rest)*2,0,1);
        double Map(double initial,double weighted,double weakest,double budget,double tired,double professional)=>
            Math.Clamp(initial+budget*weighted+.38*Math.Min(0,weakest)-tired*fatigue+
                Math.Clamp(professional,-.04,.04),0,1);
        double tyre=Map(talent.TyreManagement,m,m,.06,.035,specialist.Tyres);
        return talent with {
            Pace=Map(talent.Pace,.65*m+.35*s,Math.Min(m,s),.08,.05,specialist.Pace),
            Consistency=Map(talent.Consistency,.50*c+.50*m,Math.Min(c,m),.08,.09,specialist.Consistency),
            Racecraft=Map(talent.Racecraft,.60*c+.40*s,Math.Min(c,s),.06,.04,specialist.Racecraft),
            TrainedTyreManagement=tyre==talent.TyreManagement?talent.TrainedTyreManagement:tyre,
            ReactionAdjustment=Math.Clamp(talent.ReactionAdjustment+.12*c-.22*fatigue,-.5,.3)
        };
    }
}
