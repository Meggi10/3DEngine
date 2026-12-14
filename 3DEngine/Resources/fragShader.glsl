#version 430 core

in vec3 fragCoords;
in vec3 fragNormal;
in vec3 fragTangent;
in vec3 fragBitangent;
in vec2 fragUV;

struct Material
{
    sampler2D DiffuseMap; // .rgb.jpg (+ opcjonalnie .a.png jako RGBA)
    sampler2DArray NormalMap;  // .n.jpg   (warstwa 0 = U, warstwa 1 = V)
    sampler2DArray OrmMap;     // .orm.jpg (warstwa 0 = AO, 1 = Roughness, 2 = Metallic)
    sampler2DArray FlowMap;    // .f.jpg   (warstwa 0 = Flow X, 1 = Flow Y)
    sampler2D HdrMap;     // .hdr.jpg lub .hdr.png
    float HdrIntensity;
    int IsHdrGrayscale; // 1 dla .hdr.png, 0 dla .hdr.jpg
    int HasFlow;        // 1 gdy istnieje .f.jpg, 0 w przeciwnym razie
};

struct Light
{
    vec4 Position;
    vec3 AmbientLight;
    vec3 DiffuseLight;
    vec3 SpecularLight;
    vec3 AttCoeff;
};

layout(location = 1) uniform Material material;
layout(location = 9) uniform int uOIT;
layout(location = 10) uniform float uTime;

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

// Dwa wyjœcia dla WOIT (Multiple Render Targets)
layout(location = 0) out vec4 accum;
layout(location = 1) out float reveal;

vec3 decodeHemiOctNormal(vec2 uv)
{
    float u = texture(material.NormalMap, vec3(uv, 0.0)).r;
    float v = texture(material.NormalMap, vec3(uv, 1.0)).r;

    vec2 f = vec2(u, v) * 2.0 - 1.0;
    vec2 p = vec2(f.x + f.y, f.x - f.y) * 0.5;
    float z = 1.0 - abs(p.x) - abs(p.y);

    return normalize(vec3(p.x, p.y, z));
}

void main()
{
    vec2 uv = fragUV;

    // --- 0. OPOCJONALNA MAPA PRZEP£YWU (FLOW MAP) ---
    vec4 matDiffuse;
    if (material.HasFlow != 0)
    {
        float fx = texture(material.FlowMap, vec3(uv, 0.0)).r;
        float fy = texture(material.FlowMap, vec3(uv, 1.0)).r;
        vec2 flow = (vec2(fx, fy) * 2.0 - 1.0) * 0.03;

        float cycle = uTime * 0.15;
        float phase0 = fract(cycle);
        float phase1 = fract(cycle + 0.5);
        float blend = abs(0.5 - phase0) * 2.0;

        vec4 c0 = texture(material.DiffuseMap, uv - flow * phase0);
        vec4 c1 = texture(material.DiffuseMap, uv - flow * phase1);
        matDiffuse = mix(c1, c0, blend);
    }
    else
    {
        matDiffuse = texture(material.DiffuseMap, uv);
    }

    // Odczyt warstw ORM (.orm.jpg)
    float ao = texture(material.OrmMap, vec3(uv, 0.0)).r;
    float roughness = clamp(texture(material.OrmMap, vec3(uv, 1.0)).r, 0.05, 1.0);
    float metallic = texture(material.OrmMap, vec3(uv, 2.0)).r;

    // --- 1. NORMAL MAPPING (HEMIOKTAEDRYCZNY) ---
    vec3 Nv = normalize(fragNormal);
    vec3 N;
    vec3 normal = decodeHemiOctNormal(uv);

    if (dot(fragTangent, fragTangent) < 1e-8 || dot(fragBitangent, fragBitangent) < 1e-8)
        N = Nv;
    else
    {
        mat3 TBN = mat3(normalize(fragTangent), normalize(fragBitangent), Nv);
        N = normalize(TBN * normal);
    }

    if (!gl_FrontFacing) N = -N;

    // --- 2. MODEL OŒWIETLENIA Z PARAMETRAMI ORM ---
    // Przeliczenie Roughness -> wyk³adnik po³ysku (Shininess) oraz Metallic -> kolor odbicia
    float shininess = mix(256.0, 4.0, roughness * roughness);
    vec3 diffuseColor = matDiffuse.rgb * (1.0 - metallic);
    vec3 specularColor = mix(vec3(0.04), matDiffuse.rgb, metallic) * (1.0 - roughness * 0.7);

    vec3 finalColor = vec3(0.0);
    vec3 V = normalize(CameraPos - fragCoords);

    for (int i = 0; i < LightsCount; i++)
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

        // Blinn-Phong (H zamiast reflect) daje g³adsze i bardziej realistyczne odbicia dla PBR Roughness
        vec3 H = normalize(V + L);

        // Sk³adowa otoczenia (Ambient z uwzglêdnieniem AO)
        vec3 ambient = light.AmbientLight * matDiffuse.rgb * ao;

        // Sk³adowa rozproszona (Diffuse)
        float diff = max(dot(N, L), 0.0);
        vec3 diffuse = light.DiffuseLight * diff * diffuseColor;

        // Sk³adowa lustrzana (Specular)
        float spec = pow(max(dot(N, H), 0.0), shininess);
        vec3 specular = light.SpecularLight * spec * specularColor;

        finalColor += ambient + (diffuse + specular) / attenuation;
    }

    // --- 3. SAMOŒWIECENIE HDR (.hdr.jpg / .hdr.png) ---
    vec3 hdrSample = texture(material.HdrMap, uv).rgb;
    vec3 emissive = (material.IsHdrGrayscale != 0)
        ? (matDiffuse.rgb * hdrSample.r * material.HdrIntensity)
        : (hdrSample * material.HdrIntensity);
    finalColor += emissive;

    float alpha = matDiffuse.a;

    // --- 4. OBLICZENIA WOIT (McGuire & Bavoil) ---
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