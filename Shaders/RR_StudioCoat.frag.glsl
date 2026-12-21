#version 450
// The studio camera is orthographic. Coordinates and lights are in car space.
layout(location = 0) in vec4 vColor;
layout(location = 1) in vec2 vUv;
layout(location = 3) in vec3 vNormal;
layout(location = 4) in vec3 vPosLocal;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color;       // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _MainTex_ST;  // @default = vec4(0.0, 0.0, 1.0, 1.0)
    vec4 _RREye;       // @default = vec4(0.0, 1.0, 0.0, 0.0)
} uMaterial;
layout(set = 2, binding = 1) uniform sampler2D _MainTex;

void main()
{
    vec3 base = texture(_MainTex, vUv*uMaterial._MainTex_ST.zw+uMaterial._MainTex_ST.xy).rgb * vColor.rgb;
    vec3 n = normalize(vNormal);
    vec3 eye = uMaterial._RREye.xyz;
    float polish = uMaterial._RREye.w;
    float edge = 1.0 - abs(dot(eye,n));
    vec3 r = reflect(-eye,n);
    // Two long softboxes above the car and a cool, lower light across the back wall.
    // Their reflection moves as the camera turns. No scene lookup or second pass.
    vec3 h = normalize(r + vPosLocal * 0.16);
    float blur = 1.0 - polish;
    float width = 0.11 + 0.72 * blur * blur;
    float u = dot(h, vec3(0.80, 0.60, 0.0));
    float v = dot(h, vec3(0.64,-0.77, 0.0));
    float left = max(0.0, dot(h, vec3(-0.60,0.80,0.0)));
    float right = max(0.0,dot(h, vec3(0.77,0.64,0.0)));
    float strip = (left * left * exp2(-u*u/(width*width))
                + 0.65 * right * right * exp2(-v*v/(width*width)));
    float back = max(0.0,-h.z);
    float height = (h.y-0.32)/(width*0.76);
    float rim = back * back * exp2(-height*height);
    float shine = (0.066 + 0.39 * polish * polish) * (strip + 0.48 * rim);
    shine += (0.012 + 0.081 * polish) * edge*edge*edge * max(0.0,n.y+0.32);
    vec3 shineColor = vec3(1.04,1.08,1.11);
    outColor = vec4(mix(base*(1.0-polish*(0.095+0.09*max(0.0,0.48-h.y))),shineColor,clamp(shine,0.0,0.62)),1.0);
}
