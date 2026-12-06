// Minimal URP shader: vertex colour x (ambient + main directional light).
// Lets the whole district be one mesh / one draw call while recolouring per block.
// Supports GPU instancing (used by the placeholder trees).
// Before/after swipe: uv3 carries the left state's colour (alpha 1 where set); _Side keeps an
// object to one side of the divider (Swipe.hlsl).
Shader "CoolCairo/VertexColorLit"
{
    Properties
    {
        _Ambient ("Ambient", Range(0, 1)) = 0.45
        _Side ("Swipe side (0 both, 1 right, -1 left)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Swipe.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Ambient;
                float _Side;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float4 leftColor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                half4 color : COLOR;
                half4 leftColor : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.color = input.color;
                o.leftColor = input.leftColor;
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                SwipeClip(input.positionCS, _Side);
                Light light = GetMainLight();
                half ndl = saturate(dot(normalize(input.normalWS), light.direction));
                half3 color = SwipeLeft(input.positionCS) > 0.5 && input.leftColor.a > 0.5 ? input.leftColor.rgb : input.color.rgb;
                // Vertex colours are authored in sRGB; convert for the linear colour space.
                half3 albedo = SRGBToLinear(color);
                half3 lit = albedo * (_Ambient + (1 - _Ambient) * ndl * light.color);
                return half4(lit, 1);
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
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Swipe.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Ambient;
                float _Side;
            CBUFFER_END

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 vert(DepthAttributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return TransformObjectToHClip(input.positionOS.xyz);
            }

            half frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                SwipeClip(positionCS, _Side);
                return 0;
            }
            ENDHLSL
        }
    }
}
