using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace RimRacing.Core;

// Ten looks a second at an official Grand Prix, for its replay. The film reads the race and
// never writes to it, and playing it needs neither the physics nor the rules of that day.
public sealed class RaceFilm {
    // Per car. Append only: the number is part of the format.
    enum Track { X,Z,Heading,Distance,Speed,Pedals,Place,Lap,Tyre,Used,Pit,Status }
    const int Tracks=12,Shared=3,Format=1;
    public const int Every=6; // race steps between looks, 60 steps make a second
    public sealed record Seat(string Key,string Name,string Team,string TeamName,string Code,int Color,int Paint,int Driver,string Car);

    public string Course {get;private set;} // CircuitTemplates.Find understands it, version suffix included
    public int Laps {get;private set;}
    public Seat[] Seats {get;private set;}
    public int Length=>looks.Length==0?0:(Looks-1)*Every;
    int Looks=>looks[^1].Count;
    int step;
    List<int>[] looks=Array.Empty<List<int>>();
    RaceFilm(){}
    internal RaceFilm(string course)=>Course=course;

    // After every step of the weekend. The first look opens the film, the last one closes it.
    internal void Look(RaceWeekend w){
        if(!w.Data.RaceSession)return;
        var run=w.Run;int cars=run.Cars.Length;
        if(looks.Length==0){
            Laps=w.Data.RaceLaps;
            Seats=w.Data.Seats.Select(s=>new Seat(s.CompetitorKey,s.DriverLabel,s.TeamId,s.TeamName,s.TeamCode,s.TeamColor??0x85919a,s.PaintIndex,s.Driver.Id,w.Data.Models[s.Model].Id)).ToArray();
            looks=Enumerable.Range(0,cars*Tracks+Shared).Select(_=>new List<int>()).ToArray();
        }
        if(step++%Every!=0 && w.Active)return;
        foreach(var c in run.Cars){
            int at=c.Id*Tracks;
            void Put(Track t,double v)=>looks[at+(int)t].Add((int)Math.Round(v));
            Put(Track.X,c.Pose.P.X*100);Put(Track.Z,c.Pose.P.Z*100);
            double turn=Math.Atan2(c.Pose.F.X,c.Pose.F.Z)*2048/Math.PI;
            var past=looks[at+(int)Track.Heading];
            Put(Track.Heading,past.Count==0?turn:turn+4096*Math.Round((past[^1]-turn)/4096)); // no jump at half a turn
            Put(Track.Distance,c.S*100);Put(Track.Speed,c.Speed*10);
            var pedals=run.LiveInputs?[c.Id]??default;
            Put(Track.Pedals,Math.Round(Math.Clamp(pedals.Throttle,0,1)*15)*16+Math.Round(Math.Clamp(pedals.Brake,0,1)*15));
            Put(Track.Lap,c.Laps);Put(Track.Tyre,c.Tyre==null?-1:(int)c.Tyre.Compound);Put(Track.Used,(c.Tyre?.Used??0)/1e7);
            Put(Track.Pit,(int)c.Pit);Put(Track.Status,(int)w.Data.Seats[c.Id].Status);
        }
        int place=1;foreach(var c in w.Order())looks[c.Id*Tracks+(int)Track.Place].Add(place++);
        looks[^3].Add((int)w.Flag);looks[^2].Add(w.RedLights);looks[^1].Add(w.Data.Water);
    }

    // What a car looked like at a step, between two looks if need be.
    public readonly record struct View(BodyPose Pose,double Distance,double Speed,double Throttle,double Brake,
        int Place,int Lap,Compound? Tyre,double Used,PitPhase Pit,EntryStatus Status);
    public View At(int car,double at){
        double q=Math.Clamp(at/Every,0,Looks-1);int k=(int)q;double t=q-k;
        List<int> L(Track n)=>looks[car*Tracks+(int)n];
        // A car that was put back on the road does not slide there.
        int m=Math.Min(k+1,Looks-1);
        double dx=L(Track.X)[m]-L(Track.X)[k],dz=L(Track.Z)[m]-L(Track.Z)[k];
        bool moved=Math.Sqrt(dx*dx+dz*dz)>Every*100;
        double S(Track n)=>moved?L(n)[t<.5?k:m]:Smooth(L(n),k,t);
        double a=S(Track.Heading)*Math.PI/2048;int p=L(Track.Pedals)[k],tyre=L(Track.Tyre)[k];
        return new(new(new(S(Track.X)/100,S(Track.Z)/100),new(Math.Sin(a),Math.Cos(a))),S(Track.Distance)/100,
            (L(Track.Speed)[k]*(1-t)+L(Track.Speed)[m]*t)/10,(p>>4)/15d,(p&15)/15d,L(Track.Place)[k],L(Track.Lap)[k],
            tyre<0?null:(Compound)tyre,L(Track.Used)[k]/100d,(PitPhase)L(Track.Pit)[k],(EntryStatus)L(Track.Status)[k]);
    }
    public (MarshalFlag Flag,int Lights,int Water) RaceAt(double at){
        int k=Math.Clamp((int)(at/Every),0,Looks-1);
        return ((MarshalFlag)looks[^3][k],looks[^2][k],looks[^1][k]);
    }
    static double Smooth(List<int> v,int k,double t){
        int n=v.Count;double b=v[k];
        if(k+1>=n)return b;
        double c=v[k+1],a=k>0?v[k-1]:2*b-c,d=k+2<n?v[k+2]:2*c-b;
        if(Math.Abs(b-a)>Every*100)a=2*b-c;
        if(Math.Abs(d-c)>Every*100)d=2*c-b;
        return .5*(2*b+(c-a)*t+(2*a-5*b+4*c-d)*t*t+(3*b-a-3*c+d)*t*t*t);
    }

    // Bytes for a file, text for the save of a running race.
    // Smooth tracks keep the change of their change, the others their change.
    static bool Even(int track,int cars)=>track<cars*Tracks && track%Tracks<=(int)Track.Distance;
    public string Pack()=>Convert.ToBase64String(Bytes());
    public byte[] Bytes(){
        using var to=new MemoryStream();
        using(var zip=new ZLibStream(to,CompressionLevel.Optimal,true))
        using(var w=new BinaryWriter(zip)){
            w.Write(Format);w.Write(Course??"");w.Write(step);w.Write(Laps);w.Write(Seats?.Length??0);
            foreach(var s in Seats??Array.Empty<Seat>()){
                foreach(var text in new[]{s.Key,s.Name,s.Team,s.TeamName,s.Code,s.Car})w.Write(text??"");
                w.Write(s.Color);w.Write(s.Paint);w.Write(s.Driver);
            }
            w.Write(looks.Length==0?0:Looks);
            for(int i=0;i<looks.Length;i++){
                int last=0,slope=0;
                foreach(int v in looks[i]){int d=v-last;w.Write7BitEncodedInt(Fold(d-slope));last=v;if(Even(i,Seats.Length))slope=d;}
            }
        }
        return to.ToArray();
    }
    static int Fold(int v)=>v<<1^v>>31;
    // Null when the text is missing, damaged or from a newer version. Never throws.
    public static RaceFilm Unpack(string text){
        if(string.IsNullOrEmpty(text))return null;
        try{return Read(Convert.FromBase64String(text));}catch(FormatException){return null;}
    }
    public static RaceFilm Read(byte[] bytes){
        try{
            using var r=new BinaryReader(new ZLibStream(new MemoryStream(bytes),CompressionMode.Decompress));
            if(r.ReadInt32()!=Format)return null;
            var f=new RaceFilm{Course=r.ReadString(),step=r.ReadInt32(),Laps=r.ReadInt32()};
            int cars=r.ReadInt32();
            if(cars is <0 or >64)return null;
            if(cars>0)f.Seats=new Seat[cars];
            for(int i=0;i<cars;i++){
                var s=Enumerable.Range(0,6).Select(_=>r.ReadString()).ToArray();
                f.Seats[i]=new(s[0],s[1],s[2],s[3],s[4],r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),s[5]);
            }
            int n=r.ReadInt32();
            if(n is <0 or >100000)return null;
            if(cars==0)return r.BaseStream.ReadByte()<0?f:null;
            f.looks=new List<int>[cars*Tracks+Shared];
            for(int i=0;i<f.looks.Length;i++){
                var v=f.looks[i]=new(n);int last=0,slope=0;
                for(int k=0;k<n;k++){int u=r.Read7BitEncodedInt(),d=(u>>>1^-(u&1))+slope;last+=d;v.Add(last);if(Even(i,cars))slope=d;}
            }
            return r.BaseStream.ReadByte()<0?f:null; // reaching the end also checks the sum
        }catch(Exception e) when(e is FormatException or IOException or InvalidDataException or ArgumentException or OverflowException){return null;}
    }
}
