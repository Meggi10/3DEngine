#version 430 core

in vec3 fragCoords;
in vec3 fragNormal;
in vec3 fragTangent;
in vec3 fragBitangent;
in vec2 fragUV;

// Tekstury przypisane na sta³e do slotów 0..4 (zgodnie z pêtl¹ w DrawMap!)
layout(binding = 0) uniform sampler2D      uDiffuseMap; // .rgb.jpg (+ .a.png)
layout(binding = 1) uniform sampler2DArray uNormalMap;  // .n.jpg   (warstwa 0 = U, warstwa 1 = V)
layout(binding = 2) uniform sampler2DArray uOrmMap;     // .orm.jpg (warstwa 0 = AO, 1 = Roughness, 2 = Metallic)
layout(binding = 3) uniform sampler2DArray uFlowMap;    // .f.jpg   (warstwa 0 = Flow X, 1 = Flow Y)
layout(binding = 4) uniform sampler2D      uHdrMap;     // .hdr.jpg lub .hdr.png

// Parametry opcjonalne (domyœlne wartoœci, jeœli nie wysy³asz ich z C#)
uniform bool  uHasFlow;
uniform float uTime;
uniform float uFlowSpeed;
uniform float uFlowStrength;
uniform float uHdrIntensity;
uniform bool  uIsHdrGrayscale;

// --- TWOJE BLOKI UBO Z TGLContext ---
struct Light
{
    vec4 Position;
    vec3 AmbientLight;
    vec3 DiffuseLight;
    vec3 SpecularLight;
    vec3 AttCoeff;
};

layout(location = 5) uniform int uOIT;

layout(std140, binding = 0) uniform Camera
{
    mat4 ViewProjectionMatrix;
    vec3 CameraPos;
};

const int MAX_LIGHTS = 10;
layout(std140, binding = 2) uniform Lights
{
    Light lights [MAX_LIGHTS];
    float LightsCount;
};

// --- TWOJE WYJŒCIA WBOIT ---
layout(location = 0) out vec4 accum;
layout(location = 1) out float reveal;

const float PI = 3.14159265359;

vec3 decodeHemiOctNormal(vec2 uv)
{
    float u = texture(uNormalMap, vec3(uv, 0.0)).r;
    float v = texture(uNormalMap, vec3(uv, 1.0)).r;
    vec2 f = vec2(u, v) * 2.0 - 1.0;
    vec2 p = vec2(f.x + f.y, f.x - f.y) * 0.5;
    float z = 1.0 - abs(p.x) - abs(p.y);
    return normalize(vec3(p.x, p.y, z));
}

float distributionGGX(vec3 N, vec3 H, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float NdotH = max(dot(N, H), 0.0);
    float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
    return a2 / max(PI * denom * denom, 0.000001);
}

float geometrySchlickGGX(float NdotV, float roughness)
{
    float r = (roughness + 1.0);
    float k = (r * r) / 8.0;
    return NdotV / (NdotV * (1.0 - k) + k);
}

float geometrySmith(vec3 N, vec3 V, vec3 L, float roughness)
{
    return geometrySchlickGGX(max(dot(N, V), 0.0), roughness) *
           geometrySchlickGGX(max(dot(N, L), 0.0), roughness);
}

vec3 fresnelSchlick(float cosTheta, vec3 F0)
{
    return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

void main()
{
    vec2 uv = fragUV;

    // 1. Albedo (+ opcjonalny Flow)
    vec4 albedoSample;
    if (uHasFlow)
    {
        float fx = texture(uFlowMap, vec3(uv, 0.0)).r;
        float fy = texture(uFlowMap, vec3(uv, 1.0)).r;
        vec2 flow = (vec2(fx, fy) * 2.0 - 1.0) * uFlowStrength;
        float cycle = uTime * uFlowSpeed;
        float phase0 = fract(cycle);
        float phase1 = fract(cycle + 0.5);
        float blend = abs(0.5 - phase0) * 2.0;
        albedoSample = mix(texture(uDiffuseMap, uv - flow * phase1), texture(uDiffuseMap, uv - flow * phase0), blend);
    }
    else
        albedoSample = texture(uDiffuseMap, uv);

    if (albedoSample.a < 0.05)
        discard;

    vec3 albedo = albedoSample.rgb;
    float alpha = albedoSample.a;

    // 2. ORM (AO, Roughness, Metallic)
    float ao = texture(uOrmMap, vec3(uv, 0.0)).r;
    float roughness = clamp(texture(uOrmMap, vec3(uv, 1.0)).r, 0.04, 1.0);
    float metallic = texture(uOrmMap, vec3(uv, 2.0)).r;

    // 3. Normal mapping z zabezpieczeniem przed zerowymi tangentami!
    vec3 Nv = normalize(fragNormal);
    vec3 N;
    if (dot(fragTangent, fragTangent) < 1e-8 || dot(fragBitangent, fragBitangent) < 1e-8)
    {
        N = Nv;
    }
    else
    {
        vec3 tangentNormal = decodeHemiOctNormal(uv);
        mat3 TBN = mat3(normalize(fragTangent), normalize(fragBitangent), Nv);
        N = normalize(TBN * tangentNormal);
    }
    if (!gl_FrontFacing) N = -N;

    // 4. Oœwietlenie PBR dla wszystkich œwiate³ z UBO Lights
    vec3 V = normalize(CameraPos - fragCoords);
    vec3 F0 = mix(vec3(0.04), albedo, metallic);
    vec3 finalColor = vec3(0.0);

    for (int i = 0; i < int(LightsCount); i++)
    {
        Light light = lights[i];
        vec3 L = light.Position.xyz;
        float attenuation = 1.0;

        if (light.Position.w > 0.0)
        {
            L -= fragCoords;
            float d = length(L);
            attenuation = light.AttCoeff.x + light.AttCoeff.y * d + light.AttCoeff.z * d * d;
        }
        L = normalize(L);
        vec3 H = normalize(V + L);

        float NDF = distributionGGX(N, H, roughness);
        float G = geometrySmith(N, V, L, roughness);
        vec3 F = fresnelSchlick(max(dot(H, V), 0.0), F0);

        vec3 specular = (NDF * G * F) / (4.0 * max(dot(N, V), 0.0) * max(dot(N, L), 0.0) + 0.0001);
        vec3 kD = (vec3(1.0) - F) * (1.0 - metallic);
        float NdotL = max(dot(N, L), 0.0);

        vec3 radiance = light.DiffuseLight / max(attenuation, 0.0001);
        vec3 Lo = (kD * albedo / PI + specular) * radiance * NdotL;
        vec3 ambient = light.AmbientLight * albedo * ao;

        finalColor += ambient + Lo;
    }

    // 5. Emisja HDR
    vec3 hdrSample = texture(uHdrMap, uv).rgb;
    vec3 emissive = uIsHdrGrayscale ? (albedo * hdrSample.r * uHdrIntensity) : (hdrSample * uHdrIntensity);
    finalColor += emissive;

    // Mapowanie tonalne Reinhard (bez pow 1/2.2, bo masz w³¹czone GL_FRAMEBUFFER_SRGB!)
    finalColor = finalColor / (finalColor + vec3(1.0));

    // 6. Zapis do WBOIT (zgodnie z DrawView w TGLContext)
    float weight = clamp(pow(min(1.0, alpha * 10.0) + 0.01, 3.0) * 1e8 * pow(1.0 - gl_FragCoord.z * 0.9, 3.0), 1e-2, 3e3);
    if (uOIT == 0)
    {
        accum = vec4(finalColor, 1.0);
    }
    else
    {
        accum = vec4(finalColor * alpha, alpha) * weight;
        reveal = alpha;
    }
}