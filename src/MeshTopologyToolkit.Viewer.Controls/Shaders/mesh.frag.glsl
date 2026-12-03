// Viewer uber shader, fragment stage: per-pixel Blinn-Phong with one light and a hemispheric ambient term.
varying vec3 vWorldPos;
varying vec3 vNormal;
varying vec2 vUv0;
varying vec2 vUv1;
varying vec4 vColor;
#ifdef HAS_TANGENTS
varying vec4 vTangent;
#endif
//DECLAREGLFRAG

uniform vec4 uBaseColor;
uniform vec3 uEmissive;
uniform float uMetallic;
uniform float uRoughness;
uniform float uNormalScale;
uniform float uAlphaCutoff;

uniform vec3 uCamPos;
uniform vec4 uLightVec;      // xyz: direction toward the light (w == 0) or position (w == 1)
uniform vec3 uLightColor;    // black when the light is disabled
uniform float uPointAtten;
uniform vec3 uAmbientSky;
uniform vec3 uAmbientGround;

#ifdef HAS_BASE_TEX
uniform sampler2D uBaseTex;
#endif
#ifdef HAS_NORMAL_MAP
uniform sampler2D uNormalTex;
#endif
#ifdef HAS_EMISSIVE_TEX
uniform sampler2D uEmissiveTex;
#endif
#ifdef HAS_MR_TEX
uniform sampler2D uMRTex;
#endif
#ifdef HAS_LIGHTMAP
uniform sampler2D uLightTex;
#endif

#ifdef BASE_UV1
#define BASE_UV vUv1
#else
#define BASE_UV vUv0
#endif
#ifdef NORMAL_UV1
#define NORMAL_UV vUv1
#else
#define NORMAL_UV vUv0
#endif
#ifdef EMISSIVE_UV1
#define EMISSIVE_UV vUv1
#else
#define EMISSIVE_UV vUv0
#endif
#ifdef MR_UV1
#define MR_UV vUv1
#else
#define MR_UV vUv0
#endif

vec3 toLinear(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }
vec3 toGamma(vec3 c) { return pow(max(c, vec3(0.0)), vec3(1.0 / 2.2)); }

#if defined(HAS_NORMAL_MAP) && !defined(HAS_TANGENTS)
// Cotangent frame from screen-space derivatives (Schuler), used when the mesh has no tangents.
mat3 cotangentFrame(vec3 N, vec3 p, vec2 uv)
{
    vec3 dp1 = dFdx(p);
    vec3 dp2 = dFdy(p);
    vec2 duv1 = dFdx(uv);
    vec2 duv2 = dFdy(uv);
    vec3 dp2perp = cross(dp2, N);
    vec3 dp1perp = cross(N, dp1);
    vec3 T = dp2perp * duv1.x + dp1perp * duv2.x;
    vec3 B = dp2perp * duv1.y + dp1perp * duv2.y;
    float invmax = 1.0 / sqrt(max(max(dot(T, T), dot(B, B)), 1e-12));
    return mat3(T * invmax, B * invmax, N);
}
#endif

void main()
{
    vec4 base = uBaseColor;
#ifdef HAS_BASE_TEX
    vec4 texel = texture2D(uBaseTex, BASE_UV);
    base *= vec4(toLinear(texel.rgb), texel.a);
#else
    base.rgb = toLinear(base.rgb);
#endif
#ifdef HAS_COLOR
    // Vertex color is a linear multiplier (glTF), applied after the base color is linearized so it behaves the same with and without a texture.
    base *= vColor;
#endif
#ifdef ALPHA_MASK
    if (base.a < uAlphaCutoff)
        discard;
#endif

#ifdef HAS_LIGHTMAP
    // Baked light replaces dynamic lighting: classic base * lightmap modulation (done in linear space).
    vec3 baked = toLinear(texture2D(uLightTex, vUv1).rgb);
    vec3 bakedEmissive = uEmissive;
#ifdef HAS_EMISSIVE_TEX
    bakedEmissive *= toLinear(texture2D(uEmissiveTex, EMISSIVE_UV).rgb);
#endif
    gl_FragColor = vec4(toGamma(base.rgb * baked + bakedEmissive), base.a);
#elif defined(UNLIT)
    gl_FragColor = vec4(toGamma(base.rgb), base.a);
#else
    vec3 N = normalize(vNormal);
    if (!gl_FrontFacing)
        N = -N;

#ifdef HAS_NORMAL_MAP
    vec3 tn = texture2D(uNormalTex, NORMAL_UV).xyz * 2.0 - 1.0;
    tn.xy *= uNormalScale;
#ifdef HAS_TANGENTS
    vec3 T = normalize(vTangent.xyz - N * dot(vTangent.xyz, N));
    vec3 B = cross(N, T) * vTangent.w;
    if (!gl_FrontFacing)
        B = -B;
    N = normalize(mat3(T, B, N) * tn);
#else
    N = normalize(cotangentFrame(N, vWorldPos, NORMAL_UV) * tn);
#endif
#endif

    float roughness = uRoughness;
    float metallic = uMetallic;
#ifdef HAS_MR_TEX
    vec4 mr = texture2D(uMRTex, MR_UV);
    roughness *= mr.g;
    metallic *= mr.b;
#endif
    float gloss = 1.0 - clamp(roughness, 0.0, 1.0);
    float shininess = mix(8.0, 256.0, gloss * gloss);

    vec3 V = normalize(uCamPos - vWorldPos);
    vec3 L;
    float atten = 1.0;
    if (uLightVec.w < 0.5)
    {
        L = normalize(uLightVec.xyz);
    }
    else
    {
        vec3 d = uLightVec.xyz - vWorldPos;
        float dist2 = dot(d, d);
        L = d * (1.0 / sqrt(max(dist2, 1e-8)));
        atten = 1.0 / (1.0 + dist2 * uPointAtten);
    }

    float NoL = max(dot(N, L), 0.0);
    vec3 H = normalize(L + V);
    float NoH = max(dot(N, H), 0.0);
    float specular = pow(NoH, shininess) * (shininess + 8.0) / 25.1327 * NoL;

    vec3 specColor = mix(vec3(0.04), base.rgb, metallic);
    vec3 diffuseColor = base.rgb * (1.0 - metallic * 0.5);
    vec3 ambient = mix(uAmbientGround, uAmbientSky, N.y * 0.5 + 0.5);

    vec3 lit = diffuseColor * (ambient + uLightColor * NoL * atten)
             + uLightColor * atten * specColor * specular * (0.25 + 0.75 * gloss);

    vec3 emissive = uEmissive;
#ifdef HAS_EMISSIVE_TEX
    emissive *= toLinear(texture2D(uEmissiveTex, EMISSIVE_UV).rgb);
#endif
    gl_FragColor = vec4(toGamma(lit + emissive), base.a);
#endif
}
