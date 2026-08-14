Shader "MagicStaff/EclipseLightningStrike"
{
    Properties
    {
        [HDR] _BaseColor ("Color", Color) = (2.5, 3.8, 6.5, 1)
        _ScrollSpeed ("Scroll Speed", Float) = 14
        _NoiseScale ("Noise Scale", Float) = 18
        _EdgeSoftness ("Edge Softness", Range(0.05, 1)) = 0.35
        _Intensity ("Intensity", Range(0.5, 4)) = 2.2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+100"
            "RenderType" = "Transparent"
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _ScrollSpeed;
                float _NoiseScale;
                float _EdgeSoftness;
                float _Intensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float Noise1D(float x)
            {
                float i = floor(x);
                float f = frac(x);
                float u = f * f * (3.0 - 2.0 * f);
                return lerp(Hash11(i), Hash11(i + 1.0), u);
            }

            float ElectricNoise(float along, float time)
            {
                float n1 = Noise1D(along * _NoiseScale + time * _ScrollSpeed);
                float n2 = Noise1D(along * _NoiseScale * 2.7 - time * _ScrollSpeed * 1.35);
                float n3 = Noise1D(along * _NoiseScale * 5.1 + time * _ScrollSpeed * 2.1);
                return n1 * 0.55 + n2 * 0.3 + n3 * 0.15;
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float along = input.uv.x;
                float across = abs(input.uv.y - 0.5) * 2.0;

                float flicker = ElectricNoise(along, _Time.y);
                flicker = lerp(0.35, 1.0, flicker);

                float core = 1.0 - smoothstep(0.0, _EdgeSoftness, across);
                float tipFade = smoothstep(0.0, 0.08, along) * (1.0 - smoothstep(0.92, 1.0, along));

                half3 color = _BaseColor.rgb * _Intensity * flicker * input.color.rgb;
                half alpha = core * tipFade * flicker * _BaseColor.a * input.color.a;
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
