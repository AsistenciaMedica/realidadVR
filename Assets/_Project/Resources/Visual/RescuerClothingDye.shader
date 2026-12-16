// One-off blit used by RescuerBody: re-dyes the Rocketbox paramedic jacket for the learner's own body (first person),
// so it does not read as one of the blue ambulance crew. Luminance is kept (folds, seams, pockets, black cuffs and boots),
// the hue becomes _Target and the bright reflective bands are compressed to a lighter shade of the same colour.
Shader "Hidden/VITAL VR/Rescuer clothing dye"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Target ("Target colour (linear)", Color) = (0.05, 0.18, 0.14, 1)
        _Reference ("Luminance of the source cloth (linear)", Float) = 0.13
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
        CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Target;
            float _Reference;

            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                float k = dot(c.rgb, float3(0.2126, 0.7152, 0.0722)) / _Reference;
                k = k < 1 ? k : 1 + (k - 1) * 0.22;
                return float4(saturate(_Target.rgb * k), c.a);
            }
        ENDCG
        }
    }
}
