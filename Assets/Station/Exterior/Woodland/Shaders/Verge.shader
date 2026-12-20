Shader "Stillday/Gravel and forest floor"
{
    Properties
    {
        _Field ("Macro variation", 2D) = "gray" {}
        _Aggregate ("Aggregate and pine litter", 2D) = "gray" {}
        _Earth ("Duff",Color)=(.38,.29,.21,1)
        _Moss ("Moss",Color)=(.32,.37,.19,1)
        _Gravel ("Gravel",Color)=(.47,.42,.36,1)
        _Paving ("Asphalt",Color)=(.28,.29,.31,1)
        _Shade ("Sky light",Color)=(.54,.60,.72,1)
        _Moisture ("Wet areas",Range(0,1))=.56
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Verge"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_Field); SAMPLER(sampler_Field);
            TEXTURE2D(_Aggregate); SAMPLER(sampler_Aggregate);
            CBUFFER_START(UnityPerMaterial)
            half4 _Earth, _Moss, _Gravel, _Paving, _Shade;
            half _Moisture;
            CBUFFER_END
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 road : TEXCOORD2;
                half4 soil : COLOR;
                float fog : TEXCOORD3;
            };
            Varyings Vert(float3 p: POSITION, float3 n: NORMAL, float2 uv:TEXCOORD0, half4 color:COLOR)
            {
                Varyings o;
                o.positionWS=TransformObjectToWorld(p);
                o.positionCS=TransformWorldToHClip(o.positionWS);
                o.normalWS=TransformObjectToWorldNormal(n);
                o.road=uv;o.soil=color;
                o.fog=ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                half4 macro = SAMPLE_TEXTURE2D(_Field,sampler_Field,p*.029);
                half4 f = SAMPLE_TEXTURE2D(_Field,sampler_Field,p.yx*.106);
                half4 s = SAMPLE_TEXTURE2D(_Field,sampler_Field,p*.365);
                half4 grain = SAMPLE_TEXTURE2D(_Aggregate,sampler_Aggregate,p*.414);
                half4 grit = SAMPLE_TEXTURE2D(_Aggregate,sampler_Aggregate,mul(float2x2(.75,.66,-.66,.75),p)*.78);
                float dist=abs(i.road.x+.12*(macro.b-.5));
                float wiggle=(f.g-.5)*.81+(s.r-.5)*.45+(s.b-.5)*.23+(grain.g-.3)*.14;
                // UV.x — поперечник проезда, UV.y — вытоптанная обочина.
                half road=1-smoothstep(1.55,2.77,dist+wiggle+(macro.r-.5)*1.3);
                half path=smoothstep(.04,.96,i.road.y+wiggle*.78);
                half yard=i.soil.a;
                half worn=max(max(road,path*.83),yard);
                half needle=grain.b;
                half moss=smoothstep(.24,.81,i.soil.r*.61+macro.g*.28+f.b*.21+wiggle*.48);
                half3 albedo=lerp(_Earth.rgb,_Moss.rgb,moss);
                albedo*=.64+f.r*.5+s.g*.31+(grain.r-.5)*.4;
                albedo+=needle*half3(.145,.085,.032);
                half track=(1-smoothstep(.12,.49,abs(dist-.88)+wiggle*.29))*road;
                half compact=saturate(track*1.1 + path*.6+yard);
                half fragments=(grain.g*.82+grit.g*.51)*(.43+f.g);
                half aggregate=.69+grain.r*.41+grit.r*.22+fragments*.34;
                half3 base=lerp(_Gravel.rgb,_Paving.rgb,saturate(yard*1.05));
                base*=aggregate*lerp(1,.8,compact)*(.74+f.g*.56);
                base+=half3(.028,.021,.01)*(1-yard)*(1-track)*macro.r;
                albedo=lerp(albedo,base,worn);
                half damp=macro.g*.16+f.r*.53+s.g*.16+s.r*.15+track*.068;
                half wet=saturate((damp-.4)*2.8)*worn;
                half water=smoothstep(.725,.752,damp+(_Moisture-.5)*.36+(.5-grain.g)*.019)*worn*i.soil.b;
                albedo*= (1-wet*.32-water*.39) * (.63+.63*macro.r)*i.soil.g;
                half3 n=normalize(i.normalWS);
                half3 v=GetWorldSpaceNormalizeViewDir(i.positionWS);
                float delta=(grain.r-.5)*.095+(grit.r-.5)*.06;
                n=normalize(n+half3(delta,0,(s.b-.5)*.076)*(1-water));
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.positionWS),i.positionWS,half4(1,1,1,1));
                half3 light = _Shade.rgb*(.43+.46*n.y)+sun.color*sun.shadowAttenuation*saturate(dot(n,sun.direction));
                half3 spec=0;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData=(InputData)0;
                inputData.positionWS=i.positionWS;
                inputData.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.positionCS);
                uint lightCount=GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light local=GetAdditionalLight(lightIndex,i.positionWS);
                    half3 e=local.color*local.distanceAttenuation;
                    light+=e*saturate(dot(n,local.direction));
                    spec+=e*pow(saturate(dot(n,SafeNormalize(local.direction+v))),lerp(14,86,water))*(.02+.1*wet+.51*water);
                LIGHT_LOOP_END
                #endif
                half3 reflection=reflect(-v,normalize(lerp(n,half3((s.r-.5)*.042,1,(f.g-.5)*.024),water)));
                half facing=pow(1-saturate(dot(float3(0,1,0),v)),4);
                half3 reflected=GlossyEnvironmentReflection(reflection,i.positionWS,.21,1,GetNormalizedScreenSpaceUV(i.positionCS));
                half highlight=pow(saturate(dot(reflection,sun.direction)),lerp(85,460,water));
                half3 result=albedo*light+spec+half3(.002,.003,.005);
                half refl=(.023+.43*facing)*(.06*wet+water);
                result+=refl*min(reflected,1.3);
                result+=sun.color*sun.shadowAttenuation*highlight*(.04*wet+.65*water);
                return half4(MixFog(result,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Stillday/Faceted woodland/ShadowCaster"
        UsePass "Stillday/Faceted woodland/DepthOnly"
    }
}
