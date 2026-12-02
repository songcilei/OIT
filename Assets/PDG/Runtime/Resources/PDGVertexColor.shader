Shader "PDG/Geometry Vertex Color" {
 SubShader { Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" } Pass {
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct A { float4 pos:POSITION; half3 n:NORMAL; half4 c:COLOR; }; struct V {float4 pos:SV_POSITION; half3 c:TEXCOORD0;};
 V vert(A a){V o;o.pos=TransformObjectToHClip(a.pos.xyz);o.c=a.c.rgb*(0.45h+0.55h*saturate(dot(TransformObjectToWorldNormal(a.n),normalize(half3(.3,.9,.2)))));return o;}half4 frag(V i):SV_Target{return half4(i.c,1);}
 ENDHLSL
 } }
}
