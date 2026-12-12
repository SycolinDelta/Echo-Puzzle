// 突刺强化用的发光片：纯加色（Blend SrcAlpha One），只认顶点色和 _Color，
// 不依赖任何 uv —— 突刺的菱形网格只有 position + color 两路数据。
Shader "EchoPuzzle/ThrustGlow"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0, 0, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType"      = "Transparent"
            "Queue"           = "Overlay"
            "RenderPipeline"  = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ThrustGlow"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color      : COLOR;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;

                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.color      = IN.color * _Color;

                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                if (IN.color.a <= 0.001) discard;

                return half4(IN.color.rgb, IN.color.a);
            }
            ENDHLSL
        }
    }

    Fallback Off
}