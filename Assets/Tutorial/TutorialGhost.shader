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
                return frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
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
                float2 flow = float2((local.x + local.z * 0.71) * 5.2, local.y * 3.7);
                flow.y -= time * 2.0;
                float broad = FlowNoise(flow + float2(sin(local.y * 5.0 - time * 2.2) * 0.7, 0.0));
                float fine = FlowNoise(flow * float2(2.1, 1.55) + float2(broad * 2.0, -time * 0.8));
                half wisps = smoothstep(0.47, 0.85, broad * 0.68 + fine * 0.32);

                half3 normal = normalize(input.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half rim = 1.0h - saturate(dot(normal, view));
                rim *= rim;
                half lightSide = saturate(dot(normal, normalize(half3(-0.35h, 0.65h, 0.45h))));
                half footFade = smoothstep(-0.02, 0.38 + broad * 0.16, local.y);

                half alpha = saturate((0.19h + 0.28h * lightSide + 0.30h * wisps + 0.50h * rim)
                    * _Color.a * footFade);
                half3 shaded = _Color.rgb * (0.22h + 0.55h * lightSide);
                half3 coldGlow = lerp(_Color.rgb, half3(0.66h, 0.92h, 1.0h), rim * 0.65h);
                half3 glow = coldGlow * (1.25h * wisps + 1.7h * rim);
                return half4((shaded + glow) * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
