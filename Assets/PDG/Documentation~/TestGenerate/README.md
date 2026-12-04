# TestGenerate · Scene SOP Graph · 0.5.0

对应 `D:/HoudiniProject/TestGenerate.hip` 正本第 1 帧。不是早期“副本”或 Road World。输入与依赖见上一级的 `TestGenerate-Unity节点需求.md` 和 `TestGenerate-node-audit.json`。示例图有 75 个参与输出的 Unity 节点；不是逐个翻译 75 个 Houdini SOP，有些 VEX/建线步骤合并，另有显式几何视图、曲线转点和场景输出。位置由输入和 Seed 产生，图中不存本帧生成的摆放结果。

## 在 Unity 打开、编辑、生成

1. 选择 **Tools → PDG → Open TestGenerate Demo**。这会打开 `Assets/PDG/Samples/TestGenerate/TestGenerate.unity` 和关联的 `TestGenerate.asset`，无需安装 Houdini 或访问 D 盘。单独双击图也能编辑；需要生成时请确认右侧 **Scene host** 是要使用的场景 Host。
2. **Find node** 按操作跳到指定节点，例如 **Merge → merge3**（四个山体原型）、**FilterByDistance → ROVM**（村庄避让）或 **ScatterSurface → scatter5**（两片湖的位置）。右侧改字段后点 **Generate / Update**，在 Game 视图看示例相机结果。在 Scene 视图启用 Gizmos，选节点点 **Preview selected node** 可看点、线或几何线框和计数。预览限制 4000 个标记，不改变整图参数。
3. 从 Project 将 FBX / 模型 Prefab / Mesh 拖到画布会创建 **GetAsset**。从 Hierarchy 拖对象会创建 **GetGeo**；场景绑定在当前 Host，不把场景引用写进图。编辑器生成可读取关闭 **Read/Write** 的导入模型；仅当独立 Player 运行时需要读取这些源模型，才须在模型导入面板启用 **Read/Write**。场景几何需 MeshFilter。画布右键 **Create SOP** 可创建下列任一节点；可以缩放、平移、框选、接线、断线。**New** 创建另一张图。**Clear** 只清除这个 Host 的临时预览和输出，不删除节点、原始资产或场景输入。
4. 自建最小图：`Primitive(Grid) → ScatterSurface → CopyToPoints`，把 `GetAsset` 接到 Copy 的第二个端口，再连 `SceneOutput`。Copy 第一个输入永远是目标点，第二个才是原型。多个 GetAsset 先接 `Merge(Prototypes)`；在 AssignPiece 或 Copy 中选 Cycle 或 Weighted。要在复制出的表面再放东西，直接从该 Copy 的输出再连一个 Scatter。Merge 最多 16 路，面板可看来源与数量并调整顺序。

| 用途 | 节点（24 种） |
|---|---|
| 来源、变换、合并 | GetGeo、GetAsset、Primitive、Transform、Merge（Prototypes / Points / Scene） |
| 放置、采样和点属性 | CopyToPoints、ScatterSurface（固定总数 / 面积密度）、ClusterPoints、PointAttributes、AssignPiece |
| 点筛选、派生 | FilterByDistance、FilterByAttribute、ExtractCentroid、PointReplicate |
| 多条独立道路 | ConnectNearest、ResampleCurve、NoiseOffset、SmoothCurve、SweepRibbon、CurvePoints |
| 几何级处理和输出 | GeometryView、DeleteNearVertices、ClipPlane、SceneOutput |

## 正本第 1 帧 vs. Unity 示例实测

| 分支 | Houdini | Unity |
|---|---:|---:|
| 湖面件数；两片湖上合计撒点（每条 1000 点分支） | 2；1000 | 2；1000 |
| 原始群落 → 避让后 → 每个存活点派生 4 个 | 15 → 8 → 32 | 15 → 15 → 60 |
| 锥体候选 → 存活；山候选 → 存活 | 12 → 10；6 → 6 | 12 → 10；6 → 6 |
| `merge6` = 湖点 + 原始群落；`merge5` = 原始锥体 + 投影山面 + `merge6` | 1015；2027 | 1015；2027 |
| 村庄候选 → 存活村庄和有向道路；平滑曲线采样点 | 56 → 31；566 | 56 → 25；515 |
| `merge2` = 12 + 平滑曲线采样点 + 1000 | 1578 | 1527 |
| 密集柱候选 → 存活；球候选 → 存活 | 416 → 311；11 → 5 | 416 → 322；11 → 5 |
| 先复制小方块，再按**顶点**删 | 640 个候选 | 640 个候选；保留部分或全部面的 321 件、3790 三角形 |
| 最终 11 路 → 单侧裁切（不封口） | 裁后 11188 个 Houdini primitive | 25650 → 25582 个有效三角形，最低 Z = −5 |

**实测环境**：Unity 2022.3.62f3，URP 14.0.12，D3D11，RTX 3080。使用隔离工程的 Unity Editor，校对交付的代码、图、场景及 `.meta`，不更改用户打开的场景。`EditMode.xml` 是 PDG 组件测试，不代表整个 OIT 项目的所有测试。相机渲染截图 `TestGenerate.png`；`TestGenerate.json` 包含逐节点输入标签、计数、输出网格指纹和生命周期检查。

- EditMode：47 项通过（新增 10 项，既有 37 项），覆盖拖入资产/场景对象的编辑器回调、创建菜单、接线/断线、恢复错误后保留上一版输出、点编号和选型、固定/密度散点、弧长重采样、顶点删面、开口 Clip，以及原世界图和几何图回归。未逐个手动点击所有控件。
- 实际打开示例图/场景并生成：示例以顶点色显示，输出按材质合成 **1 个 Mesh，76746 个渲染顶点、25582 个三角形**。800×600 相机画面与隐藏生成根后的背景对照，139251 个像素明显不同；在截图中可见两片湖、山、道路、村庄和细小散布物。
- 同参数再生成一次，顶点、法线、颜色、UV 和索引的 SHA-256 相同；旧根、旧 Mesh 被释放，只有一个新根。Clear 后无生成根或生成 Mesh，场景 Host、相机和无关对象仍在。该验证区间无 Unity Error / Assert / Exception。首次生成和第二次更新分别约 **143 ms / 117 ms**；是单次编辑器测量，不是性能保证。
- 重跑：用独立工程副本启动 Unity，测试参数 `-batchmode -force-d3d11 -runTests -testPlatform EditMode -testFilter PdgWorld.Tests -testResults <xml>`；另一进程使用 `-batchmode -quit -force-d3d11 -executeMethod PdgWorld.Editor.TestGenerateVerification.Batch`。两次均加 `-projectPath <工程根路径>`；不要使用 `-nographics` 验证实际渲染。证据默认写到工程根目录 `SopEvidence`，也可以用环境变量 `PDG_SOP_REPORT` 指定输出目录。

## 有意保留的差异与边界

- 示例测量导入后 FBX 的包围盒，补偿单位后再应用 HIP 缩放，不重复进行厘米换算。模型文件与原始 5 个 FBX 字节相同。默认示例用顶点色区分类别，不追求逐像素复刻 Houdini 视口材质。
- Unity 使用自己的随机序列、候选择优式松弛、簇密度近似与 Perlin 噪声；因此距离筛选后的点数、近邻配对与轮廓可以不同。同一输入的 Unity 重复更新才要求一致。近邻线不是最小生成树，曲线采样点而不是路带顶点进入 `merge2`。
- 数据与绘制分离限于这条场景工作流：每次执行 DAG 的每个依赖至多计算一次，复制共享原型与变换，采样/裁切/渲染才展开几何。**这是同步场景生成，不是流式大世界跑分**：无跨次增量缓存或分页调度，近邻搜索有二次复杂度，裁切后按三角角点输出。大范围驻留、后台生成和 BRG 仍走已有 World/Geometry 路径。本次未测试百万实例、独立 Player 或非 URP 渲染管线。
- GetAsset/GetGeo 读取网格与材质，不复制脚本、碰撞体或骨骼动画。Scene SOP 的属性预设不是 VEX 解释器，示例只需绕 Y 的朝向；Clip 可反转保留侧，目前只实现正本用到的**不封口**裁切。最终平面在 Host 局部空间，示例 Host 为单位变换。
