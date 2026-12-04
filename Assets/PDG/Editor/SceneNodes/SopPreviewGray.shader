Shader "Hidden/PDG/SopPreviewGray" {
    Properties { _MainTex ("Density", 2D) = "white" {} }
    SubShader { Pass {
        ZTest Always ZWrite Off Cull Off
        CGPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        struct Out { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        Out vert(float4 pos : POSITION,float2 uv : TEXCOORD0){Out o;o.pos=UnityObjectToClipPos(pos);o.uv=uv;return o;}
        fixed4 frag(Out i):SV_Target {fixed g=tex2D(_MainTex,i.uv).r;return fixed4(g,g,g,1);}
        ENDCG
    } }
}
