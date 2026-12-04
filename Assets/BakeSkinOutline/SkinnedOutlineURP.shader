Shader "OutlineNormalBaker/URP/Skinned Outline Unlit"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1,1,1,1)
        [ToggleUI] _OutlineDecodeSRGB("Decode sRGB Vertex Colors", Float) = 0
        _OutlineColor("Outline Color", Color) = (0.04,0.025,0.06,1)
        _OutlineWidth("Outline Width (world units)", Range(0,1)) = 0.008
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "DisableBatching"="True" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "OutlineNormal.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _OutlineColor;
            float _OutlineWidth;
            float _OutlineDecodeSRGB;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        struct Attributes {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 tangentOS : TANGENT;
            float4 color : COLOR;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        Varyings BodyVertex(Attributes input) {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            return o;
        }
        Varyings OutlineVertex(Attributes input) {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            // Vertex attributes are numeric data, so FBX sRGB encoding is not undone by sampling.
            // Apply the exact transfer function even if the project renders in Gamma mode.
            float3 encoded = input.color.rgb;
            if (_OutlineDecodeSRGB > 0.5)
                encoded = lerp(encoded / 12.92, pow((encoded + 0.055) / 1.055, 2.4), step(0.04045, encoded));
            float3 dirOS = ONB_OutlineDirectionOS(input.normalOS, input.tangentOS, encoded);
            float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
            o.positionCS = TransformWorldToHClip(posWS + TransformObjectToWorldNormal(dirOS) * _OutlineWidth);
            return o;
        }
        half4 BodyFragment(Varyings input) : SV_Target {return half4(SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,input.uv).rgb*_BaseColor.rgb,1);}
        half4 OutlineFragment(Varyings input) : SV_Target {return half4(_OutlineColor.rgb,1);}
        ENDHLSL
        Pass {
            Name "Body" Tags { "LightMode"="UniversalForwardOnly" }
            Cull Back ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex BodyVertex
            #pragma fragment BodyFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass {
            Name "Outline" Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front ZWrite Off ZTest LEqual
            HLSLPROGRAM
            #pragma vertex OutlineVertex
            #pragma fragment OutlineFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" }
            Cull Back ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex BodyVertex
            #pragma fragment BodyFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
    FallBack Off
}
