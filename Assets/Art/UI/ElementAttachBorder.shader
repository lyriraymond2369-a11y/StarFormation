Shader "UI/ElementAttachBorder"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Primary Color", Color) = (0.220, 0.741, 0.973, 1.0)
        _SecondaryColor ("Secondary Flow Color", Color) = (0.729, 0.902, 0.992, 1.0)
        _BorderWidth ("Border Width", Range(0.005, 0.25)) = 0.055
        _AnimSpeed ("Animation Speed", Range(0.0, 10.0)) = 1.6
        _PatternMode ("Pattern Mode (0:Breath 1:Hydro 2:Electro 3:Pyro 4:Cryo)", Float) = 0

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 2.0

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct Attributes
            {
                float4 position : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 localPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            half4 _Color;
            half4 _SecondaryColor;
            half4 _TextureSampleAdd;
            float4 _ClipRect;
            float _BorderWidth;
            float _AnimSpeed;
            float _PatternMode;

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.position);
                output.localPosition = input.position.xy;
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                float edgeDist = min(min(uv.x, 1.0 - uv.x), min(uv.y, 1.0 - uv.y));
                float bw = max(0.005, _BorderWidth);

                // Rectangular border ring mask; interior remains completely transparent.
                float outerBand = 1.0 - smoothstep(bw * 0.50, bw, edgeDist);
                float innerGlow = (1.0 - smoothstep(bw * 0.55, bw * 1.45, edgeDist)) * 0.42;
                float borderMask = saturate(outerBand + innerGlow);

                // Early out for strictly transparent center.
                if (borderMask <= 0.001)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float2 centered = uv - 0.5;
                float angle01 = atan2(centered.y, centered.x) * 0.15915494 + 0.5; // [0, 1]
                float t = _Time.y * _AnimSpeed;

                int mode = (int)floor(_PatternMode + 0.5);
                float blendFactor = 0.0;
                float alphaMod = 1.0;

                if (mode == 1)
                {
                    // Mode 1: Hydro - smooth flowing water current around perimeter
                    float wave1 = sin(angle01 * 18.849556 - t * 3.1) * 0.5 + 0.5;
                    float wave2 = sin(angle01 * 31.415927 + t * 2.0 + edgeDist * 18.0) * 0.5 + 0.5;
                    float crest = pow(saturate(wave1 * 0.65 + wave2 * 0.35), 2.0);
                    blendFactor = crest * 0.85;
                    alphaMod = 0.68 + 0.32 * (wave1 * 0.7 + wave2 * 0.3);
                }
                else if (mode == 2)
                {
                    // Mode 2: Electro - high-frequency lightning pulses & jagged arcs
                    float stepTime = floor(t * 12.0);
                    float seg = floor(angle01 * 28.0);
                    float arcNoise = Hash11(seg + stepTime * 19.37);
                    float pulse = pow(abs(sin(t * 6.5 + angle01 * 25.13274)), 3.0);
                    float spark = step(0.68, arcNoise) * (0.65 + 0.35 * sin(t * 24.0 + seg));
                    blendFactor = saturate(pulse * 0.55 + spark * 0.85);
                    alphaMod = saturate(0.55 + 0.45 * max(pulse, spark));
                }
                else if (mode == 3)
                {
                    // Mode 3: Pyro - rising ember shimmer & warm breathing pulse
                    float ember1 = sin(uv.x * 20.0 + t * 2.2) * sin(uv.y * 16.0 - t * 3.8);
                    float ember2 = sin(angle01 * 25.13274 - t * 2.6) * 0.5 + 0.5;
                    float breath = sin(t * 2.8) * 0.5 + 0.5;
                    float hotSpot = saturate((ember1 * 0.5 + 0.5) * 0.6 + ember2 * 0.4);
                    blendFactor = saturate(hotSpot * 0.75 + (1.0 - saturate(edgeDist / bw)) * 0.25);
                    alphaMod = 0.66 + 0.34 * saturate(breath * 0.65 + hotSpot * 0.35);
                }
                else if (mode == 4)
                {
                    // Mode 4: Cryo / Frozen - static crystalline frost facets
                    float facetA = abs(sin((uv.x + uv.y) * 26.0));
                    float facetB = abs(sin((uv.x - uv.y) * 26.0));
                    float crystal = smoothstep(0.35, 0.92, facetA * 0.5 + facetB * 0.5);
                    float rimFrost = 1.0 - smoothstep(0.0, bw * 0.65, edgeDist);
                    blendFactor = saturate(crystal * 0.65 + rimFrost * 0.35);
                    alphaMod = 0.86 + 0.14 * crystal;
                }
                else
                {
                    // Mode 0: Dendro / Default - soft organic breathing pulse
                    float breath = sin(t * 2.2) * 0.5 + 0.5;
                    float drift = sin(angle01 * 12.566371 - t * 1.3) * 0.5 + 0.5;
                    blendFactor = saturate(breath * 0.45 + drift * 0.35);
                    alphaMod = 0.58 + 0.38 * breath;
                }

                half4 texSample = tex2D(_MainTex, uv) + _TextureSampleAdd;
                half3 borderRgb = lerp(_Color.rgb, _SecondaryColor.rgb, (half)blendFactor) * input.color.rgb * texSample.rgb;
                half finalAlpha = (half)(borderMask * alphaMod) * _Color.a * input.color.a * texSample.a;

                #ifdef UNITY_UI_CLIP_RECT
                finalAlpha *= UnityGet2DClipping(input.localPosition, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(finalAlpha - 0.001);
                #endif

                return half4(saturate(borderRgb), saturate(finalAlpha));
            }
            ENDCG
        }
    }
}
