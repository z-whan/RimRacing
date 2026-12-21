using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// The soft dark patch under a car, as IsoRim puts under animals (GroundShadows.Blob), in the shape of a car. The sun's
// shadow comes from IsoRim itself while its screen-space shadows are on, since the car is in the depth they read. With
// that option off the same patch is drawn once more, drawn out along the sun.
[Verse.StaticConstructorOnStartup]
static class CarShadow
{
    const float Dark=.5f;          // under the floor; about half of it shows at the car's edge
    const float CasterHeight=.35f; // cells, the body's height as far as its shadow goes
    static Mesh mesh;
    static Material contact,sun;
    static int frame=-1;
    static bool contactOn,sunOn;
    static Vector3 slide;

    internal static void Draw(Vector3 pos,Quaternion rotation)
    {
        if(frame!=Time.frameCount){frame=Time.frameCount;Refresh();}
        if(!contactOn && !sunOn)return;
        var at=new Vector3(pos.x,AltitudeLayer.Shadows.AltitudeFor(),pos.z);
        if(contactOn)Graphics.DrawMesh(mesh,IsoRim.Api.DrawnMatrix(Matrix4x4.TRS(at,rotation,Vector3.one)),contact,0);
        if(!sunOn)return;
        // From under the car to where the roof's shadow falls: the patch drawn out along the sun's direction.
        float length=slide.magnitude;
        var along=length>1e-3f?slide/length:Vector3.forward;
        float reach=.5f*Mathf.Abs(Vector3.Dot(along,rotation*Vector3.right))+1.5f*Mathf.Abs(Vector3.Dot(along,rotation*Vector3.forward));
        var turn=Quaternion.LookRotation(along,Vector3.up);
        var stretch=Matrix4x4.Rotate(turn)*Matrix4x4.Scale(new Vector3(1,1,1+length*.5f/reach))*Matrix4x4.Rotate(Quaternion.Inverse(turn)*rotation);
        Graphics.DrawMesh(mesh,IsoRim.Api.DrawnMatrix(Matrix4x4.Translate(at+slide*.5f)*stretch),sun,0);
    }

    // Once a frame: the options are read by reflection.
    static void Refresh()
    {
        if(mesh==null)Build();
        contactOn=IsoRim.Api.GetOption("groundShadows") is not false;
        sunOn=false;
        if(IsoRim.Api.GetOption("screenSunShadows") is not false)return;
        // The game darkens the ground to this colour; white means no shadows now.
        var c=MatBases.SunShadow.color;
        float strength=1-(c.r+c.g+c.b)/3;
        var cast=Shader.GetGlobalVector(ShaderPropertyIDs.MapSunLightDirection);
        float wall=IsoRim.Api.GetOption("wallHeight") is float h?Mathf.Max(.5f,h):1.2f;
        slide=new Vector3(cast.x,0,cast.z)*(CasterHeight/wall);
        sunOn=strength>.01f;
        if(sunOn)sun.color=new Color(1,1,1,Mathf.Clamp01(strength/Dark));
    }

    static void Build()
    {
        var shader=DefDatabase<ShaderDef>.GetNamedSilentFail("IsoRimBlend")?.Shader??throw new InvalidOperationException("IsoRimBlend");
        // 2420: IsoRim's own ground shadows, after the ground and before everything see-through.
        contact=new Material(shader){name="RimRacing 3D contact shadow",renderQueue=2420};
        sun=new Material(shader){name="RimRacing 3D sun shadow",renderQueue=2420};
        // Rounded rectangles one inside the other, fading outwards. Half sizes in cells; the car is 1 x 3.
        var rings=new[]{(x:.34f,z:1.30f,r:.10f,a:Dark),(x:.50f,z:1.48f,r:.20f,a:Dark*.5f),(x:.70f,z:1.70f,r:.34f,a:0f)};
        const int Corner=5;
        int n=Corner*4;
        var points=new List<Vector3>{Vector3.zero};
        var colours=new List<Color>{new(0,0,0,Dark)};
        var index=new List<int>();
        foreach(var ring in rings)for(int i=0;i<n;i++)
        {
            int quarter=i/Corner;
            float a=(quarter+(i%Corner)/(Corner-1f))*Mathf.PI/2;
            float sx=quarter is 0 or 3?1:-1,sz=quarter<2?1:-1;
            points.Add(new Vector3(sx*(ring.x-ring.r)+ring.r*Mathf.Cos(a),0,sz*(ring.z-ring.r)+ring.r*Mathf.Sin(a)));
            colours.Add(new Color(0,0,0,ring.a));
        }
        for(int i=0;i<n;i++)
        {
            int j=(i+1)%n;
            index.AddRange(new[]{0,1+j,1+i});
            for(int k=0;k+1<rings.Length;k++)
            {
                int a=1+k*n+i,b=1+k*n+j;
                index.AddRange(new[]{a,b,b+n,a,b+n,a+n});
            }
        }
        mesh=new Mesh{name="RimRacing 3D car shadow",vertices=points.ToArray(),colors=colours.ToArray(),triangles=index.ToArray()};
        mesh.RecalculateBounds();
    }
}
