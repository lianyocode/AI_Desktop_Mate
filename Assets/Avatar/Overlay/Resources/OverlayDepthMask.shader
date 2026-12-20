// An invisible "cut-out": draws nothing (no colour, alpha stays 0) but fills the depth buffer, so whatever
// is behind it isn't drawn either. In the transparent overlay that lets a real app window show through in
// front of the avatar, as if she were behind it (AvatarPeek puts one over the window she hides behind).
// Lives in a Resources folder so builds include it (Resources.Load<Shader>("OverlayDepthMask")).
Shader "Hidden/Avatar Overlay/Depth Mask"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry-100" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "DepthMask"
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 frag(Varyings input) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
