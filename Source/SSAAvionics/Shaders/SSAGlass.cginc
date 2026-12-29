// Shared by the window panes, the glass edges and the HUD lens. Everything is worked out in cabin coordinates
// (+x port, +y up, -z forward); the plugin hands over the light once per frame (SSAGlassView.cs).
// KSP runs in gamma space. Glass is added up in linear light here and turned back with Show(); look at it in the studio
// project CabinGamma, never in KSPAirfield, which is linear.
#include "UnityCG.cginc"
#include "SSAAmbient.cginc"
samplerCUBE _MirrorA, _MirrorB;      // the cabin seen from between the pilots. A: own light rgb, daylight a. B: lamps r, map lights g
samplerCUBE _MirrorC;                // C: the cabin in the ambient light, eight times as bright as at the knob's default
float4x4 _SSADeck;                   // world -> cabin
float4 _SSALight;                    // daylight in the cabin, lamps, map lights, screens and legends
float4 _SSAUp;                       // away from the ground; w: sine of the horizon's height
float4 _SSASky, _SSAGround;          // colours outside; _SSASky.a: how bright it is out there, 0..1
float4 _SSASun;                      // towards the sun; w: its strength
struct Glass { float4 pos : SV_POSITION; float3 p : TEXCOORD0; float3 n : TEXCOORD1; centroid float2 uv : TEXCOORD2; float3 eye : TEXCOORD3; };
Glass GlassVert(appdata_base v, float2 uv)
{
    Glass o;
    o.pos = UnityObjectToClipPos(v.vertex);
    o.p = mul(_SSADeck, mul(unity_ObjectToWorld, v.vertex)).xyz;
    o.n = mul((float3x3)_SSADeck, UnityObjectToWorldNormal(v.normal));
    o.eye = mul(_SSADeck, float4(_WorldSpaceCameraPos, 1)).xyz;
    o.uv = uv;
    return o;
}
float3 Show(float3 lin) { return pow(max(lin, 0), .4545); }
// What a ray that starts on the glass meets inside the cabin (linear light). The room is a box, so near things stay where they are.
float3 Room(float3 p, float3 r, float lod)
{
    const float3 lo = float3(-1.25, .30, -1.00), hi = float3(1.25, 1.75, 1.20), at = float3(0, 1.10, -.30);
    p = clamp(p, lo + .01, hi - .01);
    r = abs(r) < 1e-4 ? 1e-4 : r;
    float3 t = max((hi - p) / r, (lo - p) / r);
    float4 d = float4(p + r * min(t.x, min(t.y, t.z)) - at, lod);
    float4 a = texCUBElod(_MirrorA, d);
    float2 b = texCUBElod(_MirrorB, d).rg;
    return pow(a.rgb * _SSALight.w + float3(.95, .98, 1.02) * (a.a * _SSALight.x + b.r * _SSALight.y) + float3(1.0, .93, .80) * b.g * _SSALight.z + texCUBElod(_MirrorC, d).rgb * pow(AmbientLines(_SSAWarm).x / (8 * AmbientLines(.55).x), .4545), 2.2);
}
float3 Outside(float3 d)
{
    float h = dot(d, _SSAUp.xyz) - _SSAUp.w;
    float3 sky = _SSASky.rgb * lerp(float3(1.32, 1.24, 1.13), .72, smoothstep(0, .55, h));
    return lerp(_SSAGround.rgb, sky, smoothstep(-.10, .05, h));
}
float Mirrored(float c, float f0) { return f0 + (1 - f0) * pow(1 - saturate(c), 5); }
