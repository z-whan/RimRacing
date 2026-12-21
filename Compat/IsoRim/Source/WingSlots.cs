using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RimRacing.IsoRimCompat;

// Wings are too fine for the map view. Three repairs, to the map's meshes only: showroom.mesh and the Car Studio keep all.
// 1. The slots between the flaps of the cascade front wing are under .03 cells wide: less than a pixel, so the ground showed
//    through in dark specks. Close paints them shut from just below.
// 2. Wing faces are lit by the model's own smooth normals (Cars3D.SmoothFace); the shader's usual guess from neighbouring
//    pixels made streaks of them.
// 3. Drop front undersides to prevent stray pixels. Keep the rear surfaces visible in chase view.
static class WingSlots
{
    const float Step=.01f, Widest=.03f, Lap=.01f, Drop=.005f, Level=.03f;

    internal static void Repair(List<Cars3D.Face> faces)
    {
        foreach(var f in faces.Where(f=>f.Module is "F1" or "F2" or "F3"))
        {
            var keep=Enumerable.Range(0,f.P.Length/3).Where(t=>Vector3.Cross(f.P[t*3+1]-f.P[t*3],f.P[t*3+2]-f.P[t*3]).normalized.y<.3f)
                .SelectMany(t=>new[]{t*3,t*3+1,t*3+2}).ToArray();
            f.P=keep.Select(i=>f.P[i]).ToArray();f.N=keep.Select(i=>f.N[i]).ToArray();f.Uv=keep.Select(i=>f.Uv[i]).ToArray();
        }
        var flaps=faces.Where(f=>f.Module=="F1" && f.Region==1).ToArray();
        var p=flaps.SelectMany(f=>f.P).ToArray();var n=flaps.SelectMany(f=>f.N).ToArray();
        var above=Enumerable.Range(0,p.Length).Where(i=>n[i].y>.2f).ToArray();
        var fill=Close(p);
        if(fill.Count==0)return;
        // Lit as the nearest flap. The livery is laid on from above, one picture to 1 x 3 cells.
        faces.Add(new Cars3D.Face{Module="F1",Region=1,P=fill.ToArray(),N=fill.Select(q=>n[above.MinBy(i=>(p[i]-q).sqrMagnitude)]).ToArray(),
            Uv=fill.Select(q=>new Vector2(q.x+.5f,q.z/3+.5f)).ToArray()});
    }

    // Takes and returns triangles in the file's winding, which runs clockwise seen from outside.
    static List<Vector3> Close(IReadOnlyList<Vector3> p)
    {
        var upper=new List<Vector3[]>();
        for(int i=0;i+2<p.Count;i+=3)
            if(Vector3.Cross(p[i+1]-p[i],p[i+2]-p[i]).normalized.y<-.2f)upper.Add(new[]{p[i],p[i+1],p[i+2]});
        var result=new List<Vector3>();
        if(upper.Count==0)return result;
        void Add(Vector3 a,Vector3 b,Vector3 c)
        {
            if(Vector3.Cross(b-a,c-a).y>0)(b,c)=(c,b);
            result.AddRange(new[]{a,b,c});
        }
        // Cut the wing lengthways every Step. A slot is a short gap between two surfaces at about the same height.
        float from=upper.Min(t=>t.Min(v=>v.x)),to=upper.Max(t=>t.Max(v=>v.x));
        var last=new List<(Vector3 front,Vector3 back)>();
        for(int k=Mathf.FloorToInt(from/Step);k<=Mathf.CeilToInt(to/Step);k++)
        {
            float x=k*Step+1e-5f;
            var cuts=new List<(Vector3 a,Vector3 b)>();
            foreach(var t in upper)
            {
                var ends=new List<Vector3>(2);
                for(int i=0;i<3;i++)
                {
                    var q=t[i];var r=t[(i+1)%3];
                    if(q.x<x!=r.x<x)ends.Add(Vector3.Lerp(q,r,(x-q.x)/(r.x-q.x)));
                }
                if(ends.Count==2)cuts.Add(ends[0].z<=ends[1].z?(ends[0],ends[1]):(ends[1],ends[0]));
            }
            cuts.Sort((a,b)=>a.a.z.CompareTo(b.a.z));
            var now=new List<(Vector3 front,Vector3 back)>();
            for(int i=1;i<cuts.Count;i++)
            {
                var end=cuts[0].b;
                for(int j=1;j<i;j++)if(cuts[j].b.z>end.z)end=cuts[j].b;
                var next=cuts[i].a;
                float gap=next.z-end.z,rise=Math.Abs(next.y-end.y);
                if(gap>-.004f && gap<=Widest && rise<Level && Math.Abs(gap)+rise>.001f)
                    now.Add((new(x,end.y-Drop,end.z-Lap),new(x,next.y-Drop,next.z+Lap)));
            }
            foreach(var n in now)
            {
                float Away((Vector3 front,Vector3 back) q)=>Math.Abs(q.front.z+q.back.z-n.front.z-n.back.z);
                var near=last.Where(q=>Away(q)<.04f).OrderBy(Away).Take(1).ToArray();
                if(near.Length==0)continue;
                Add(near[0].front,n.front,n.back);Add(near[0].front,n.back,near[0].back);
            }
            last=now;
        }
        return result;
    }
}
