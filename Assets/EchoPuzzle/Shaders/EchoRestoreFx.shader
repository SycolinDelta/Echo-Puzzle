// 恢复特效层：回血「红色加号」/ 回蓝「蓝色四角星」专用。
//
// ★ 叠加规则（当前版本）：
//   不透明度已经是 1，所以不存在"两层 0.5 叠成 0.75"的问题，
//   这一层**不再使用模板缓冲**，改由绘制顺序决定谁在上面：
//     · submesh 0 = 加号，先画
//     · submesh 1 = 四角星，后画
//   后画的直接覆盖先画的像素 —— 于是四角星能干净地把加号盖住，
//   这也符合"星星悬在 y=5、加号悬在 y=4"的层次关系。
//
//   ★ 注意：如果以后把 figureAlpha 调回 1 以下，重叠处会自然叠加变深。
//     真需要"叠加仍保持同一透明度"，再把 Stencil 那段加回来
//     （Ref 1 / Comp NotEqual / Pass Replace），但那样就变成"先画的赢"，
//     星星压不住加号 —— 两者不可兼得。
//
//   其余和 AimOverlay 一致：ZTest Always / ZWrite Off / Overlay 队列，
//   保证特效不会被墙体或实体挡住。
Shader "EchoPuzzle/RestoreFx"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType"      = "Transparent"
            "Queue"           = "Overlay"
            "RenderPipeline"  = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType"     = "Plane"
        }

        Pass
        {
            Name "RestoreFx"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha

            ZWrite Off
            ZTest  Always
            Cull   Off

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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color      : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.color      = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return IN.color;
            }
            ENDHLSL
        }
    }

    FallBack "Unlit/Transparent"
}