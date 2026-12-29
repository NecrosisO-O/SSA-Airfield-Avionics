Shader "SSA/CollimatedHUD"
{
    Properties
    {
        _MainTex ("MAS symbology", 2D) = "black" {}
        _Color ("MAS brightness", Color) = (1,1,1,1)
        _Halo ("soft light round the symbols", Float) = .30
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "DisableBatching"="True" }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Back
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Color;
            float _Halo;
            float4x4 _LensToDeck;
            float4 _Eye, _Projection;
            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 ray : TEXCOORD0;
                float illumination : TEXCOORD1;
            };
            Varyings vert(float4 vertex : POSITION)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(vertex);
                // Use the camera that is actually drawing this glass. No dependence on the
                // update rate of the MAS monitor or the reference part selected for flight.
                float3 eyeLocal = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos,1)).xyz;
                float3 eye = mul(_LensToDeck,float4(eyeLocal,1)).xyz;
                float3 d = abs(eye - _Eye.xyz);
                float pupil = length(d.xy / float2(.110,.094));
                o.illumination = (1-smoothstep(.42,1,pupil)) * (1-smoothstep(.08,.22,d.z));
                // Internal space has +X to port and -Z forward. Interpolate the ray
                // before dividing so even a tilted or asymmetrical lens is perspective correct.
                o.ray = (mul(_LensToDeck,vertex).xyz - eye) * float3(-1,1,-1);
                return o;
            }
            float4 frag(Varyings i) : SV_Target
            {
                clip(min(i.ray.z-.01, i.illumination-.001));
                float2 uv = _Projection.xy + _Projection.zw * (i.ray.xy / i.ray.z);
                float2 edge = min(uv,1-uv);
                clip(min(edge.x,edge.y));
                float aperture = smoothstep(0,.018,min(edge.x,edge.y));
                float4 ink = tex2D(_MainTex,uv);
                // Transparent page pixels must never tint the world outside the glyphs: the soft light is only added,
                // and it ends 4 mrad from the line.
                float3 soft = 0;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float2 o; sincos(k * .7854, o.y, o.x); o.y *= 1.37;
                    soft += tex2Dlod(_MainTex,float4(uv + o * .0016,0,0)).rgb * .080 + tex2Dlod(_MainTex,float4(uv + o * .0040,0,0)).rgb * .045;
                }
                ink.rgb += soft * _Halo * (1 - .6 * ink.a);
                clip(max(ink.a, max(ink.r, max(ink.g, ink.b))) - .001);
                return ink * _Color * (i.illumination * aperture);
            }
            ENDCG
        }
    }
    Fallback Off
}
