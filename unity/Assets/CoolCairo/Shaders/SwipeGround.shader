// The district ground: one texel per block, unlit. Left of the before/after divider it samples
// the left state's texture instead (Swipe.hlsl). With _PhotoMix 1 the ground is the district's
// satellite photo instead (v1.6), and only the buildings carry the layer's colours.
Shader "CoolCairo/SwipeGround"
{
    Properties
    {
        [MainTexture] _BaseMap ("Blocks (current plan)", 2D) = "white" {}
        _LeftMap ("Blocks (left side)", 2D) = "white" {}
        _PhotoMap ("Satellite photo", 2D) = "white" {}
        _PhotoMix ("Photo instead of blocks", Range(0, 1)) = 0
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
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
            #include "Swipe.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_LeftMap); SAMPLER(sampler_LeftMap);
            TEXTURE2D(_PhotoMap); SAMPLER(sampler_PhotoMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _LeftMap_ST;
                float4 _PhotoMap_ST;
                half _PhotoMix;
                half4 _BaseColor;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 c = SwipeLeft(input.positionCS) > 0.5
                    ? SAMPLE_TEXTURE2D(_LeftMap, sampler_LeftMap, input.uv)
                    : SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 photo = SAMPLE_TEXTURE2D(_PhotoMap, sampler_PhotoMap, input.uv).rgb;
                return half4(lerp(c.rgb, photo, _PhotoMix) * _BaseColor.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
