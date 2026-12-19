Shader "Stillday/Faceted woodland"
{
    Properties
    {
        _Tint ("Tint", Color) = (1,1,1,1)
        _Shade ("Skylight", Color) = (.57,.64,.78,1)
        _Transmission ("Backlight", Range(0,2)) = .62
        _DistanceTint ("Aerial perspective",Range(.4,2)) = 1
        _Variation ("Grove variation", Range(0,.35)) = .12
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
        half4 _Tint, _Shade;
        float _Transmission, _DistanceTint, _Variation;
        CBUFFER_END
        struct Attributes {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            half4 color : COLOR;
            float fog : TEXCOORD2;
        };
        Varyings Vert(Attributes v)
        {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(v);
            float3 world = TransformObjectToWorld(v.positionOS.xyz);
            o.positionWS = world;
            o.positionCS = TransformWorldToHClip(world);
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            float3 origin = TransformObjectToWorld(float3(0,0,0));
            half k = sin(origin.x*2.35+origin.z*1.83)*_Variation;
            // RGB хранит цвет и затенение ветвей, альфа отделяет хвою от коры и камня.
            o.color = half4(SRGBToLinear(v.color.rgb)*_Tint.rgb*(1+k*half3(1,.7,.27)),v.color.a);
            o.fog = ComputeFogFactor(o.positionCS.z)*_DistanceTint;
            return o;
        }
        ENDHLSL
        Pass
        {
            Name "Woodland"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS),i.positionWS,half4(1,1,1,1));
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half direct = saturate(dot(n,sun.direction)*.85+.15);
                half transmit = pow(saturate(-dot(sun.direction,v)),5)*i.color.a*_Transmission;
                half3 light = _Shade.rgb*(.62+.36*n.y);
                light += sun.color*sun.shadowAttenuation*(direct*.73 + transmit*(.47+.4*n.y));
                half3 c = i.color.rgb*light;
                c += half3(.003,.004,.007)*(1-direct);
                c += sun.color*transmit*sun.shadowAttenuation*.022*pow(1-abs(clamp(dot(n,v),-1,1)),2);
                return half4(MixFog(c,i.fog),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment Empty
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection, _LightPosition;
            float4 ShadowVert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 w=TransformObjectToWorld(v.positionOS.xyz);
                float3 n=TransformObjectToWorldNormal(v.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 l=normalize(_LightPosition-w);
                #else
                float3 l=_LightDirection;
                #endif
                return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(w,n,l)));
            }
            half4 Empty() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask R Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            #pragma multi_compile_instancing
            float Depth(Varyings v) : SV_Target {return v.positionCS.z;}
            ENDHLSL
        }
    }
}
