Shader "Hidden/PDG/SopPreviewWire" {
    SubShader { Pass {
        ZTest Always ZWrite Off Cull Off
        CGPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"
        float4 vert(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }
        fixed4 frag() : SV_Target { return fixed4(1,1,0,1); }
        ENDCG
    } }
}
