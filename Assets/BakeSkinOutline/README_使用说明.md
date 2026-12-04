# 描边法线到顶点色 · Blender 5.0.1

## 用途
写入外描边所需的方向，不是采样一张细节法线纹理。工具在同一个原始 Mesh 内按三角面角度加权，相同坐标的拆点默认共用物体空间平滑方向；再以各面角自身的着色法线、第一套 UV 的切线及镜像符号编码到 RGB（-1…1 映射为 0…1，A=1）。不同 UV 岛上的 RGB 可能不同，这是正确的：解码后它们应该指向同一方向。原有表面法线、UV、模型拓扑、形态键、骨架和顶点权重均不改写，不取当前姿势或应用修改器。

## Blender
1. 编辑 → 偏好设置 → 插件 → 从磁盘安装：选择内层 outline_normal_baker-1.0.0.zip 并启用。3D 视图按 N → **描边工具**。
2. 对象模式选中角色的 **Mesh**（可多选），点 **烘焙描边方向到顶点色**。目标为面角浮点颜色层 `OutlineNormalTS`，自动设为活动颜色层。重复烘焙同一层需勾选“允许覆盖已有同名颜色层”。其他颜色层保留。如果网格被未选中的实例使用，先一并选择或将网格单用户化。
3. 默认“平滑同位置拆点”只匹配同一 Mesh 中完全重合的位置。不应一起平滑的重叠壳层可关闭该选项，仅沿同一顶点平滑。未焊合且位置不一致的接缝、独立 Mesh 之间的接缝、相反面法线彼此抵消，不属于自动修复范围。
4. 先定稿 UV0、硬边、三角化和法线后再烘焙。镜像 UV 支持；零面积 UV、退化三角形会报错。修改器如果改变拓扑或着色法线，先在备份上固定最终网格（不要应用骨架修改器）；改完再烘焙。

## FBX → Unity
- 导出 Mesh 和骨架，确保用于 UV0 的 UV 在第一层。Geometry → 勾选 Tangent Space；Vertex Colors / Colors 选 **Linear**，勾选 **Prioritize Active Color**。不要按 sRGB 导出，这是方向数据。
- Unity Model Importer → Normals: **Import**，Tangents: **Import**；验证阶段关闭 Mesh Compression。若原角色 Shader 已用 COLOR0 做遮罩，先规划通道——Blender 中没有删原颜色，不意味着导入的 Unity Mesh 有两套 COLOR0。
- `Unity/OutlinePreview.shader` 是 Built-in 管线的纯色模型 + 描边测试材质；与 `Unity/OutlineNormal.hlsl` 放在同一目录。URP 或 PaiPai 自定义管线不要直接替换整套材质；把 HLSL 函数接入已有 **描边 Pass 的顶点阶段**，用当前蒙皮后的同空间 `NORMAL`、`TANGENT`、`COLOR.rgb` 重建方向，并用它取代原先外拓用的 normal：

```hlsl
float3 directionOS = ONB_OutlineDirectionOS(normalOS, tangentOS, vertexColor.rgb);
positionOS.xyz += directionOS * outlineWidth;
```

此例宽度为物体空间单位；如已有等像素宽描边，只替换方向，保留原有宽度/投影逻辑。自定义 GPU 蒙皮需先对 normal/tangent 应用蒙皮，不能只蒙位置。不要直接把 RGB 当物体空间法线，也不要再做 Gamma 转换或擅自翻转绿通道。

## 边界与验证
本工具解决由硬边、UV 缝和同位置拆点的**外拓方向不同**造成的裂缝。不修复原模型在动画中已分离的位置（例如同位置顶点权重不同、形态键位移不同、服装与身体原本分离）；大幅非刚性变形仍应检查实际动作。不修改任何 Unity 工程的角色或材质。

测试：Blender 5.0.1 用拆点硬边立方体、镜像 UV、两根骨骼混合权重、已有颜色层，验证解码方向、换姿势重烘、拒绝覆盖和坏 UV；FBX 导入 Unity 2022.3.62f3，通过 SkinnedMeshRenderer.BakeMesh 在旋转骨骼后对比同位置拆点的解码方向。样例在 Tests/OutlineRig.fbx。
