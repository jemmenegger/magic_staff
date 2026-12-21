Shader "MageStaffVR/Tutorial Ghost"
{
    Properties
    {
        _Color ("Spectral Tint", Color) = (0.18, 0.8, 1, 0.78)
        _SpecterOrigin ("Specter Origin", Vector) = (0, 0, 0, 0)
        _SpecterScale ("Specter Scale", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            float4 _SpecterOrigin;
            float _SpecterScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            float Hash(float2 cell)
            {
                float3 p = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float FlowNoise(float2 coordinates)
            {
                float2 cell = floor(coordinates);
                float2 t = frac(coordinates);
                t = t * t * (3.0 - 2.0 * t);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), t.x),
                            lerp(Hash(cell + float2(0, 1)), Hash(cell + 1), t.x), t.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 local = (input.positionWS - _SpecterOrigin.xyz) / max(_SpecterScale, 0.01);
                float time = _Time.y;
                float2 flow = float2((local.x + local.z * 0.61) * 7.0, local.y * 2.8 - time * 2.6);
                float sway = sin(local.y * 5.2 - time * 2.3) * 0.65;
                half broad = FlowNoise(flow + float2(sway, 0.0));
                half fine = FlowNoise(flow * float2(2.4, 1.45) + float2(broad * 2.2, -time * 1.2));
                half flame = saturate(broad * 0.62h + fine * 0.38h);
                half wisps = smoothstep(0.32h, 0.69h, flame);
                half hottest = smoothstep(0.59h, 0.84h, flame);

                half3 normal = normalize(input.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half rim = 1.0h - saturate(dot(normal, view));
                rim *= rim;
                half lightSide = saturate(dot(normal, half3(-0.404h, 0.751h, 0.520h)));
                half footFade = smoothstep(-0.04, 0.50 + broad * 0.24, local.y);
                half edgeFlame = rim * lerp(0.25h, 1.0h, wisps);
                half breakup = lerp(0.43h, 1.0h, smoothstep(0.20h, 0.53h, flame));

                half alpha = saturate((0.25h + 0.26h * lightSide + 0.24h * wisps + 0.58h * edgeFlame)
                    * _Color.a * footFade * breakup);
                half3 body = lerp(half3(0.07h, 0.12h, 0.40h), _Color.rgb, lightSide * 0.66h + wisps * 0.23h);
                half3 cyan = lerp(_Color.rgb, half3(0.78h, 1.0h, 1.0h), max(hottest, edgeFlame));
                half3 emission = cyan * (wisps * 0.7h + hottest * 2.2h + edgeFlame * 2.4h);
                return half4((body + emission) * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
