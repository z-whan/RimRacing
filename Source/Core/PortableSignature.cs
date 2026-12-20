using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RimRacing.Core;

public sealed partial class PackRace {
    // v2 signs the inputs to planning. Never round integrator state or the
    // frozen vehicle. Derived centre lines and timing planes use micrometres.
    long? portable;
    internal long PortableSignature=>portable??=ComputePortable();
    internal int WeekendPolicy;
    internal bool Revised=>WeekendPolicy>=1;
    internal int ServiceOffset(int crew)=>Version<SimulationVersion.GrandPrix?0:
        Revised?Engineering.ServiceShift(crew):crew is >=1 and <=5?(3-crew)*3:0;

    long ComputePortable(){
        using var bytes=new MemoryStream();
        using var w=new BinaryWriter(bytes,Encoding.UTF8,true);
        void Metric(double x)=>w.Write(checked((long)Math.Round(x*1000000)));
        void Point(V p){Metric(p.X);Metric(p.Z);}
        void Cells(IEnumerable<Cell> cells){
            var sorted=cells.OrderBy(p=>p.X).ThenBy(p=>p.Z).ToArray();
            w.Write(sorted.Length);
            foreach(var p in sorted){w.Write(p.X);w.Write(p.Z);}
        }
        var t=Course.Track;
        w.Write(2);w.Write((int)Version);
        Metric(t.BodyLength);Metric(t.BodyWidth);Metric(Course.GridOrigin);
        Cells(t.Surface.Cells);Cells(Course.Gravel?.Cells??Enumerable.Empty<Cell>());
        w.Write(t.Controls.Length);
        foreach(var p in t.Controls)Point(p);
        foreach(var plane in t.TimingPlanes){Point(plane.Point);Point(plane.Normal);}
        w.Write(Course.Slots.Count);
        foreach(var slot in Course.Slots){Metric(slot.S);Point(slot.Pose.P);Point(slot.Pose.F);}
        w.Write(Course.Pit!=null);
        if(Course.Pit is {} pit){
            Metric(pit.Entry);Metric(pit.Box);Metric(pit.Exit);
            Cells(pit.PitSurface.Cells);
            int n=checked((int)Math.Round((pit.Exit-pit.Entry)*4));
            w.Write(n);
            for(int k=0;k<=n;k++)Point(pit.Frame(pit.Entry+(pit.Exit-pit.Entry)*k/Math.Max(n,1)).P);
            w.Write(pit.Bays.Count);
            foreach(var b in pit.Bays){w.Write(b.Id);Point(b.Module.Facing);Metric(b.Station);}
        }
        w.Write(Models.Length);
        foreach(var m in Models){
            var car=FrozenCar.From(m);
            w.Write(car.Id);w.Write(car.Crew);w.Write(car.StrategyBias);w.Write(car.ScrubPercent);
            foreach(long bits in car.Bits)w.Write(bits);
        }
        // Optional suffix preserves the exact identity of unmodified cars.
        for(int i=0;i<Models.Length;i++)if(Models[i].LoadedBraking)w.Write(i);
        // The previous optional suffix contained only non-negative seat indices.
        for(int i=0;i<Models.Length;i++)if(Models[i].TrimIdentity!=0){
            w.Write(-1-i);w.Write(Models[i].TrimIdentity);
        }
        w.Flush();
        return System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(bytes.GetBuffer().AsSpan(0,(int)bytes.Length)));
    }
}
