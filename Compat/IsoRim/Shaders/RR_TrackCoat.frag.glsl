#version 450
// Use the public IsoRim figure contract, keeping all existing colour and lighting passes.
layout(location = 0) in vec3 coatNormal;
layout(location = 1) in vec3 coatPoint;
layout(location = 0) out vec4 outColor;
layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _IsoView;
    vec4 _IsoEye;
    vec4 _IsoSun;
    vec4 _IsoSky;
    float _RRFinish; // @default = 1.0
} uMaterial;

void main()
{
    vec4 view = uMaterial._IsoView;
    vec4 eye = uMaterial._IsoEye;
    vec3 v = eye.w > 0.5 ? (eye.xyz-coatPoint) * vec3(1.0,view.w,1.0) : view.xyz;
    float gloss = uMaterial._RRFinish;
    vec3 n = normalize(coatNormal);
    vec3 r = reflect(-normalize(v),n);
    vec3 sun = uMaterial._IsoSun.xyz;
    float sky = smoothstep(0.06,0.90,r.y);
    float band = exp2(-abs(r.y-0.21)*mix(5.0,12.0,gloss));
    float light = exp2((min(dot(r,sun),1.0)-1.0)*mix(12.0,40.0,gloss));
    float high = exp2(-abs(r.y-0.76)*mix(6.0,16.0,gloss));
    float shine = mix(0.40,1.0,gloss)*(0.025*sky+0.16*band+0.18*high+0.32*light);
    float day = smoothstep(0.10,0.82,uMaterial._IsoSky.g);
    float shade = mix(0.026,0.064,gloss);
    vec3 tint = vec3(0.90,0.96,1.0) * (shine/(shine+shade));
    outColor = vec4(tint,(shine+shade)*day*smoothstep(-0.25,0.1,n.y));
}
