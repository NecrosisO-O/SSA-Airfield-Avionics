// Ambient light of the cabin, laid over what KSP has drawn: the light of three hidden lines (ceiling cove, under the glareshield,
// foot of the consoles) is worked out beforehand per 4 cm cell and six sides, so it has real
// shadows and needs no lamp of the game. Works in cabin coordinates and in KSP's gamma space.
Shader "SSA/CabinLight"
{
    Properties { _MainTex ("", 2D) = "white" {} _Color ("", Color) = (1,1,1,1) _Light ("", 3D) = "black" {} _Gain ("", Float) = 1 }
    SubShader
    {
        Tags { "Queue"="Geometry+400" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="Always" }
            Blend OneMinusDstColor One ZWrite Off ZTest LEqual Offset 0, -1
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "SSAAmbient.cginc"
            sampler2D _MainTex; float4 _MainTex_ST; fixed4 _Color;
            sampler3D _Light;                    // port half of the cabin (it is symmetrical); the six sides stacked along z: +x -x +y -y +z -z
            float4x4 _SSADeck;                   // world -> cabin
            float _Gain;                         // for the mirror picture only
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 p : TEXCOORD1; float3 n : TEXCOORD2; nointerpolation float3 lines : TEXCOORD3; };
            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.p = mul(_SSADeck, mul(unity_ObjectToWorld, v.vertex)).xyz;
                o.n = mul((float3x3)_SSADeck, UnityObjectToWorldNormal(v.normal));
                o.lines = AmbientLines(_SSAWarm) * _Gain;
                return o;
            }
            // cells inside the walls carry next to no weight, so nothing of them gets into the picture
            float3 Side(float3 q, float side) { float4 c = tex3Dlod(_Light, float4(q.xy, (q.z + side) / 6, 0)); return c.rgb / max(c.a, 1e-4); }
            fixed4 frag(v2f i) : SV_Target
            {
                const float3 cells = float3(40, 40, 60), low = float3(.02, .32, -1.16);
                float3 n = normalize(i.n), w = n * n;
                float3 q = i.p + n * .040;                                   // one cell off the surface: the light in front of it
                n.x *= q.x < 0 ? -1 : 1; q.x = abs(q.x);
                q = (q - low) / .04 + .5;
                float inside = saturate(q.y) * saturate(cells.y - q.y) * saturate(q.z) * saturate(cells.z - q.z);
                q = clamp(q, .5, cells - .5) / cells;
                float3 e = w.x * Side(q, n.x > 0 ? 0 : 1) + w.y * Side(q, n.y > 0 ? 2 : 3) + w.z * Side(q, n.z > 0 ? 4 : 5);
                float3 light = pow(max(dot(e, i.lines) * float3(1, .40, .115), 0), .4545);
                light *= inside / (1 + .25 * light);
                return fixed4(tex2D(_MainTex, i.uv).rgb * _Color.rgb * light, 0);
            }
            ENDCG
        }
    }
    Fallback Off
}
