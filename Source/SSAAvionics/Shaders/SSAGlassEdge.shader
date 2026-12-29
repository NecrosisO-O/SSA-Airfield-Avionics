// The cut edges of the three panes and the gaskets between them, seen through the inner pane. uv.x: along the edge in metres,
// uv.y: depth / 66 mm. Glass is dark in the core and bright on its arrises.
Shader "SSA/GlassEdge"
{
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "DisableBatching"="True" }
        Pass
        {
            Cull Back
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "SSAGlass.cginc"
            Glass vert(appdata_base v) { return GlassVert(v, v.texcoord.xy); }
            // light coming out of the edge at one depth: m from outside, glint of the sun, fill 0..1 at slanting angles
            float3 Layer(float mm, float3 m, float glint, float fill, float glow)
            {
                float deep = mm < 15 ? 0 : mm < 44 ? .5 : 1, from = mm < 15 ? 0 : mm < 44 ? 19 : 48, thick = mm > 15 && mm < 44 ? 22 : 12;
                float y = (mm - from) / thick;                          // 0..1 through the pane, beyond 1: gasket
                float bead = sin(3.14159 * saturate((mm - from - thick) / (deep > .75 ? 6 : 7)));
                float3 seal = lerp(float3(.003, .0035, .004), float3(.012, .013, .014), bead * bead * bead) * lerp(.8, 1.5, deep) * glow;
                float3 col = m * lerp(float3(.017, .046, .042), float3(.115, .215, .195), saturate(pow(saturate(y), 2.4) * .8 + fill));
                col *= lerp(.75, 1.25, deep);                           // the outer panes stand in more light
                float outer = smoothstep(.055, .012, 1 - y), inner = smoothstep(.045, .010, y);
                col += (m + glint) * (float3(.40, .47, .45) * outer + float3(.20, .26, .25) * inner);
                return y > 1 ? seal : col;
            }
            float4 frag(Glass i) : SV_Target
            {
                float3 n = normalize(i.n), v = normalize(i.p - i.eye), r = reflect(v, n);
                float graze = 1 - abs(dot(v, n)), mm = i.uv.y * 66, w = min(fwidth(mm), 12);
                float3 m = Outside(r);
                m = lerp(m, dot(m, .333).xxx, .30);
                float flow = .5 + .5 * sin(i.uv.x * 23 + sin(i.uv.x * 9) * 1.7);        // light runs unevenly along a ground edge
                float fill = graze * graze * .11 + flow * .09, glow = .10 + .90 * _SSASky.a;
                float glint = pow(saturate(dot(r, _SSASun.xyz)), 40) * _SSASun.w * .6;
                // samples stay on the band of this pixel; the borders between the bands are real edges of the mesh
                float2 band = mm < 12 ? float2(0, 12) : mm < 19 ? float2(12, 19) : mm < 41 ? float2(19, 41) : mm < 48 ? float2(41, 48) : mm < 60 ? float2(48, 60) : float2(60, 66);
                float3 sum = 0;
                [unroll] for (int k = -3; k <= 3; k++)                  // the bands are drawn here, so they are smoothed here
                    sum += Layer(clamp(mm + k * w / 5.5, band.x + .01, band.y - .01), m, glint, fill, glow);
                return float4(Show(sum / 7), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
