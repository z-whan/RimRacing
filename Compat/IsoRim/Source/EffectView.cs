using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// Capture only camera properties used to generate world-space effects. In the orthographic
// map view the same mesh remains valid while the user pans.
internal readonly record struct EffectView(bool Near,Vector3 Eye,Vector3 Forward,float Reach,float Cosine)
{
    internal static EffectView Read()
    {
        bool near=IsoRim.View3D.Perspective;
        float height=Mathf.Max(1,Screen.height);
        float half=near?Mathf.Tan(IsoRim.View3D.FieldOfView*Mathf.Deg2Rad/2):Find.CameraDriver.RootSize;
        float aspect=Screen.width/height;
        float cosine=near?1/Mathf.Sqrt(1+half*half*(1+aspect*aspect)):0;
        return new(near,near?IsoRim.View3D.EyePosition:Vector3.zero,IsoRim.View3D.Forward,2*half/height,cosine);
    }

    // Only reject a whole sphere outside the cone through all four screen corners.
    // Moving by radius can change depth and distance each by at most radius.
    internal bool Outside(Vector3 fromEye,float distance,float radius)=>
        Near && Vector3.Dot(Forward,fromEye)+2*radius<distance*Cosine;
}
