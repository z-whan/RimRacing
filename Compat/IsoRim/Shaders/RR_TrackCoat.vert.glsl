#version 450
layout(location = 0) in vec3 inPosition; // @vertex Position required
layout(location = 1) in vec3 inNormal;   // @vertex Normal required
layout(location = 3) in vec4 inUv0;      // @vertex TexCoord0 required
layout(location = 0) out vec3 coatNormal;
layout(location = 1) out vec3 coatPoint;
layout(push_constant) uniform Push { mat4 modelMatrix; } push;
layout(set = 0, binding = 0) uniform VertexUniforms { mat4 ViewProj; } uVertex;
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
    // Cars3D allocates 16..272 of each 320 px slot to paint. The other
    // regions use the constant swatches or mirror glass from 288 onward.
    vec4 p = push.modelMatrix * vec4(inPosition, 1.0);
    gl_Position = inUv0.x < 0.875 ? uVertex.ViewProj * p : vec4(2.0,2.0,0.5,1.0);
    vec3 restoreHeight = vec3(1.0, uMaterial._IsoView.w, 1.0);
    coatNormal = (mat3(push.modelMatrix) * inNormal) * restoreHeight;
    coatPoint = p.xyz;
}
