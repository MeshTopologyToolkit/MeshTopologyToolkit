// Viewer uber shader, vertex stage. GLSL 1.20 style; ShaderSource rewrites it for other dialects.
attribute vec3 aPos;
attribute vec3 aNormal;
attribute vec2 aUv0;
attribute vec2 aUv1;
attribute vec4 aTangent;
attribute vec4 aColor;
attribute vec4 aJoints;
attribute vec4 aWeights;

uniform mat4 uModel;
uniform mat4 uViewProj;
#ifdef SKINNED
// Three rows per bone: world = vec3(dot(vec4(p,1), r0), dot(vec4(p,1), r1), dot(vec4(p,1), r2)).
uniform vec4 uBones[MAX_BONES * 3];
#endif

varying vec3 vWorldPos;
varying vec3 vNormal;
varying vec2 vUv0;
varying vec2 vUv1;
varying vec4 vColor;
#ifdef HAS_TANGENTS
varying vec4 vTangent;
#endif

void main()
{
    vec4 p = vec4(aPos, 1.0);
    vec3 worldPos;
    vec3 worldNormal;
    vec3 worldTangent = aTangent.xyz;

#ifdef SKINNED
    float weightSum = dot(aWeights, vec4(1.0));
    if (weightSum > 0.0001)
    {
        int i0 = int(aJoints.x + 0.5) * 3;
        int i1 = int(aJoints.y + 0.5) * 3;
        int i2 = int(aJoints.z + 0.5) * 3;
        int i3 = int(aJoints.w + 0.5) * 3;
        vec4 r0 = uBones[i0] * aWeights.x + uBones[i1] * aWeights.y + uBones[i2] * aWeights.z + uBones[i3] * aWeights.w;
        vec4 r1 = uBones[i0 + 1] * aWeights.x + uBones[i1 + 1] * aWeights.y + uBones[i2 + 1] * aWeights.z + uBones[i3 + 1] * aWeights.w;
        vec4 r2 = uBones[i0 + 2] * aWeights.x + uBones[i1 + 2] * aWeights.y + uBones[i2 + 2] * aWeights.z + uBones[i3 + 2] * aWeights.w;
        worldPos = vec3(dot(p, r0), dot(p, r1), dot(p, r2));
        vec4 n = vec4(aNormal, 0.0);
        worldNormal = vec3(dot(n, r0), dot(n, r1), dot(n, r2));
        vec4 t = vec4(aTangent.xyz, 0.0);
        worldTangent = vec3(dot(t, r0), dot(t, r1), dot(t, r2));
    }
    else
    {
        worldPos = p.xyz;
        worldNormal = aNormal;
    }
#else
    worldPos = (uModel * p).xyz;
    worldNormal = mat3(uModel[0].xyz, uModel[1].xyz, uModel[2].xyz) * aNormal;
    worldTangent = mat3(uModel[0].xyz, uModel[1].xyz, uModel[2].xyz) * aTangent.xyz;
#endif

    vWorldPos = worldPos;
    vNormal = worldNormal;
    vUv0 = aUv0;
    vUv1 = aUv1;
    vColor = aColor;
#ifdef HAS_TANGENTS
    vTangent = vec4(worldTangent, aTangent.w);
#endif
    gl_Position = uViewProj * vec4(worldPos, 1.0);
}
