// Unlit vertex colour (no lighting): the starfield behind the globe and the treatment rings.
// _Side keeps the rings of a plan to its side of the before/after divider (Swipe.hlsl).
Shader "CoolCairo/VertexColorUnlit"
{
    Properties
    {
        _Side ("Swipe side (0 both, 1 right, -1 left)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Swipe.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Side;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.color = input.color;
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                SwipeClip(input.positionCS, _Side);
                return half4(SRGBToLinear(input.color.rgb), 1);
            }
            ENDHLSL
        }
    }
}
