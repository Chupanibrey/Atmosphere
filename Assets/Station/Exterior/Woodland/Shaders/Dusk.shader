Shader "Stillday/Evening sky"
{
    Properties
    {
        _Clouds ("Cloud field", 2D) = "gray" {}
        _Zenith ("Upper sky", Color) = (.20,.30,.48,1)
        _Haze ("Horizon", Color) = (.72,.72,.76,1)
        _Sunset ("Sunset", Color) = (1,.56,.36,1)
        _SunDirection ("Direction to sun", Vector) = (.97,.21,.03,0)
        _Coverage ("Cloud cover",Range(0,1)) = .51
        _Exposure ("Brightness",Range(.1,2)) = 1
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Clouds); SAMPLER(sampler_Clouds);
            CBUFFER_START(UnityPerMaterial)
            float4 _Zenith, _Haze, _Sunset, _SunDirection;
            float _Coverage, _Exposure;
            CBUFFER_END
            struct Varyings { float4 positionCS : SV_POSITION; float3 ray : TEXCOORD0; };
            Varyings Vert(float4 vertex : POSITION)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(vertex.xyz);
                o.ray = vertex.xyz;
                return o;
            }
            float Field(float2 p)
            {
                float4 a = SAMPLE_TEXTURE2D(_Clouds, sampler_Clouds, p);
                float4 b = SAMPLE_TEXTURE2D(_Clouds, sampler_Clouds, p.yx * 2.14 + float2(.33,.04));
                return a.r * .6 + b.g * .26 + a.b * .14;
            }
            half4 Frag(Varyings IN) : SV_Target
            {
                float3 d = normalize(IN.ray);
                float3 sun = normalize(_SunDirection.xyz);
                float h = max(0,d.y);
                float facing = saturate(dot(d,sun));
                float separation = length(d-sun);
                float rim = pow(facing,4);
                float3 horizon = lerp(_Haze.rgb, _Sunset.rgb, .7*rim);
                float3 sky = lerp(horizon, _Zenith.rgb, 1-exp(-h*3.9));
                sky += _Sunset.rgb * (pow(facing,21)*.21 + pow(facing,105)*.55);
                sky += float3(1,.87,.61) * (1-smoothstep(.011,.0135,separation))*3.6;
                // Два слоя рваных облаков с разной перспективой и тонкой светлой кромкой.
                float2 p = d.xz * float2(.088,.054) / (h+.115) + float2(.36,.073);
                float high = Field(p * float2(2.4,.74) + .25);
                float main = Field(p + high*.036);
                float lit = Field(p + high*.036 + sun.xz*.012 + float2(.004,.003));
                float edge = saturate((main-lit)*4.7);
                float mass = smoothstep(.415,.607,main+_Coverage-.5);
                float3 cloud = lerp(_Zenith.rgb*.66,_Haze.rgb*.56,exp(-h*3.2));
                cloud = lerp(cloud, _Sunset.rgb*.57 + .05, rim*exp(-h*1.35));
                cloud *= .69 + .51*(1-main);
                cloud += lerp(_Haze.rgb*.32,_Sunset.rgb*.67,rim)*edge;
                float wisps = smoothstep(.46,.76,high)*smoothstep(.035,.28,h);
                sky = lerp(sky,lerp(_Haze.rgb*.72,_Sunset.rgb*.96,rim),wisps*.37);
                sky = lerp(sky,cloud,mass*smoothstep(.012,.13,h)*.95);
                sky += _Sunset.rgb*.39*exp(-separation*8);
                return half4(sky*_Exposure,1);
            }
            ENDHLSL
        }
    }
}
