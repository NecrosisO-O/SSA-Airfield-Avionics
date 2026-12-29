// Polished rim of the combiner: two cemented plates, the film shows as one fine line in the middle.
Shader "SSA/HudLensEdge"
{
    SubShader
    {
        Tags { "Queue"="Transparent+4" "RenderType"="Transparent" "DisableBatching"="True" }
        Pass
        {
            Cull Back
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "SSAGlass.cginc"
            Glass vert(appdata_base v) { return GlassVert(v, v.texcoord.xy); }
            float4 frag(Glass i) : SV_Target
            {
                float3 n = normalize(i.n), v = normalize(i.p - i.eye);
                float y = abs(i.uv.y - .5) * 2, out_ = _SSASky.a;
                float3 col = lerp(float3(.06, .19, .15), float3(.26, .45, .39), smoothstep(.55, 1, y)) * (.05 + .85 * out_);
                col += float3(.55, .16, .36) * smoothstep(.12, .03, y) * .45 * (.08 + .92 * out_);
                col += Room(i.p, reflect(v, n), 1) * .10;
                return float4(Show(col), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
