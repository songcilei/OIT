#ifndef ONB_OUTLINE_NORMAL_INCLUDED
#define ONB_OUTLINE_NORMAL_INCLUDED
// Object-space basis: all three inputs must refer to the same (skinned) frame.
// No world transform or negative-object-scale sign is needed at this stage.
float3 ONB_OutlineDirectionOS(float3 normalOS, float4 tangentOS, float3 vertexColorRGB)
{
    float3 N = normalize(normalOS);
    float3 T = normalize(tangentOS.xyz - N * dot(N, tangentOS.xyz));
    float3 B = cross(N, T) * tangentOS.w;
    float3 v = vertexColorRGB * 2.0 - 1.0;
    return normalize(T * v.x + B * v.y + N * v.z);
}
#endif
