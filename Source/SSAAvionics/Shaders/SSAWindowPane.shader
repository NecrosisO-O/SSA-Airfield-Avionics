// The inner face of a window: three panes in one sheet. Pass 1 filters what KSP has drawn outside, pass 2 adds the reflections.
// Every face carries an anti-reflection coating: about 40 % of the reflections of bare glass are left, violet and green square
// on, paler at a slant, and a little more light comes through.
Shader "SSA/WindowPane"
{
    Properties { _Strength ("reflections by day, by night", Vector) = (.62, 1.30, 0, 0) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        ZWrite Off Cull Back
        CGINCLUDE
        #pragma target 3.0
        #include "SSAGlass.cginc"
        float4 _Strength;
        Glass vert(appdata_base v) { return GlassVert(v, v.texcoord.xy); }
        ENDCG
        Pass
        {
            Blend DstColor Zero
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(Glass i) : SV_Target
            {
                float c = abs(dot(normalize(i.eye - i.p), normalize(i.n)));
                float path = 1 / sqrt(1 - (1 - c * c) / 2.13);           // a slanting ray stays longer in the glass (n = 1.46)
                float rim = exp(-i.uv.x * .5 / .022);                    // uv.x: distance to the edge of the pane / 0.5 m
                return float4(pow(float3(.982, .993, .990), path) * lerp(1, float3(.93, .97, .968), rim), 1);
            }
            ENDCG
        }
        Pass
        {
            Blend OneMinusDstColor One                       // faint over a bright sky, plain over dark ground, like real glass
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(Glass i) : SV_Target
            {
                float3 n = normalize(i.n), v = normalize(i.p - i.eye), r = reflect(v, n);
                float c = abs(dot(v, n));
                float3 slide = (v - n * dot(v, n)) / max(c, .12);        // the deeper panes give the same picture a little further on
                float slant = pow(1 - c, 2.2);
                float3 violet = lerp(float3(.105, .055, .190), float3(.36, .20, .22), slant), green = lerp(float3(.050, .150, .075), float3(.30, .26, .18), slant);
                float3 sum = (Room(i.p, r, 1.2) * Mirrored(c, .030) + Room(i.p + slide * .052, r, 2.6) * Mirrored(c, .034)) * violet;
                sum += (Room(i.p + slide * .020, r, 2.0) * Mirrored(c, .030) + Room(i.p + slide * .092, r, 3.2) * Mirrored(c, .026)) * green;
                return float4(Show(sum) * lerp(_Strength.y, _Strength.x, _SSASky.a), 0);
            }
            ENDCG
        }
    }
    Fallback Off
}
