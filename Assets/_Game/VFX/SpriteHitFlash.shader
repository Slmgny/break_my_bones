Shader "BreakMyBones/SpriteHitFlash"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [PerRendererData] _FlashAmount ("Flash Amount", Range(0, 1)) = 0
        _FlashColor ("Flash Color", Color) = (1, 0.98, 0.94, 1)
        [PerRendererData] _StripBakedShadow ("Strip Baked Shadow", Range(0, 1)) = 0
        _BakedShadowColor ("Baked Shadow Color", Color) = (0.32549, 0.27059, 0.27059, 1)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Tags { "LightMode" = "Universal2D" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _FlashColor;
                half  _FlashAmount;
                half  _StripBakedShadow;
                half4 _BakedShadowColor;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                if (_StripBakedShadow > 0.5h && tex.a > 0.5h)
                {
                    half3 shadowDiff = abs(tex.rgb - _BakedShadowColor.rgb);
                    if (max(shadowDiff.r, max(shadowDiff.g, shadowDiff.b)) < 0.015h)
                    {
                        return half4(0, 0, 0, 0);
                    }
                }
                half3 baseRgb = tex.rgb * IN.color.rgb;
                half3 finalRgb = lerp(baseRgb, _FlashColor.rgb, saturate(_FlashAmount));
                return half4(finalRgb, tex.a * IN.color.a);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _FlashColor;
                half  _FlashAmount;
                half  _StripBakedShadow;
                half4 _BakedShadowColor;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                if (_StripBakedShadow > 0.5h && tex.a > 0.5h)
                {
                    half3 shadowDiff = abs(tex.rgb - _BakedShadowColor.rgb);
                    if (max(shadowDiff.r, max(shadowDiff.g, shadowDiff.b)) < 0.015h)
                    {
                        return half4(0, 0, 0, 0);
                    }
                }
                half3 baseRgb = tex.rgb * IN.color.rgb;
                half3 finalRgb = lerp(baseRgb, _FlashColor.rgb, saturate(_FlashAmount));
                return half4(finalRgb, tex.a * IN.color.a);
            }
            ENDHLSL
        }
    }
}
