Shader "ArchiveNull/EchoMist"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex MistVertex
            #pragma fragment MistFragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings MistVertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 MistFragment(Varyings input) : SV_Target
            {
                float2 p = input.uv * 2 - 1;
                float edge = saturate(1 - dot(p, p));
                float density = .72 + .28 * sin(p.x * 7 + cos(p.y * 8 + _Time.y) * 1.5);
                return half4(input.color.rgb, input.color.a * edge * edge * density);
            }
            ENDHLSL
        }
    }
}
