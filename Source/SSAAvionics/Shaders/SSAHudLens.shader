// Combiner glass. A film laminated into the lens reflects the green of the symbols, so the world behind it turns a little
// rose, warmer at a slant. The film stops short of the clear polished rim. Reflections stay well below those of the windows.
Shader "SSA/HudLens"
{
    Properties { _Mirror ("reflections by day, by night, bare glass, bloom", Vector) = (.24, .50, .006, 1) }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "DisableBatching"="True" }
        ZWrite Off Cull Back
        CGINCLUDE
        #pragma target 3.0
        #include "SSAGlass.cginc"
        float4 _Mirror;
        Glass vert(appdata_base v) { return GlassVert(v, v.vertex.xy); }
        // distance to the rim in metres: superellipse halves of SSAAvionicsHardwareKit (LensA, LensBT, LensBB, LensNT, LensNB, LensYW)
        float Rim(float2 l)
        {
            float y = l.y - .0105, b = y > 0 ? .084 : .105, n = y > 0 ? 5 : 2.6;
            float f = pow(pow(abs(l.x) / .130 + 1e-5, n) + pow(abs(y) / b + 1e-5, n), 1 / n);
            return (1 - f) * length(float2(l.x, y)) / max(f, .05);
        }
        float Film(float d) { return smoothstep(.0062, .0074, d); }
        ENDCG
        Pass
        {
            Blend DstColor Zero
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(Glass i) : SV_Target
            {
                float d = Rim(i.uv), c = abs(dot(normalize(i.eye - i.p), normalize(i.n)));
                float3 film = lerp(float3(.993, .955, .910), float3(.985, .940, .976), smoothstep(.55, .95, c));
                film = pow(film, 1 + .35 * smoothstep(-.06, .09, i.uv.y));
                float3 t = lerp(float3(.955, .986, .978), film, Film(d));
                t *= 1 - .15 * exp(-pow((d - .0066) / .0005, 2));         // border of the film
                t *= lerp(.79, 1, smoothstep(0, .0022, d));               // bevel
                return float4(t, 1);
            }
            ENDCG
        }
        Pass
        {
            Blend OneMinusDstColor One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(Glass i) : SV_Target
            {
                float d = Rim(i.uv), film = Film(d);
                float3 n = normalize(i.n), v = normalize(i.p - i.eye), r = reflect(v, n);
                float c = abs(dot(v, n)), square = smoothstep(.55, .95, c);
                float3 green = lerp(float3(.06, .34, .62), float3(.10, .62, .30), smoothstep(.45, .95, c));     // green square on, blue at a slant
                float3 sum = Room(i.p, r, 1.6) * (Mirrored(c, _Mirror.z) * .35 + film * green * lerp(.10, .04, square));
                float out_ = _SSASky.a;
                float3 col = Show(sum) * lerp(_Mirror.y, _Mirror.x, out_);
                col += film * _Mirror.w * float3(.006, .020, .014) * (.2 + .8 * smoothstep(-.10, .09, i.uv.y)) * out_;      // bloom of the film
                col += float3(.55, .80, .72) * (.10 + .45 * out_) * smoothstep(.0016, .0003, abs(d - .0011)) * .60;           // polished bevel
                return float4(col, 0);
            }
            ENDCG
        }
    }
    Fallback Off
}
