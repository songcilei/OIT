# PDG World 版本记录

## 0.16.0 · 2026-12-03

- 新增世界 XZ Voronoi 灰度图（分区 / 最近点距离）与 Scene 预览；ScatterSurface、ScatterBlackboard 新增独立可选 In2 GrayTex 密度输入。

## 0.15.15 · 2026-12-02

- ScatterBlackboard 分离 In0 Use Layer 与可选 In1 World Mask；在基础层确定散布区域之后排除遮罩命中的世界坐标。旧图不必重接。

## 0.15.14 · 2026-12-02

- 新增 SetLayerFromGeometryBlackboard：将图内几何正投影到接收层的世界 XZ 地图格，支持 Live、Bake All / Layer 和 Debug。

## 0.15.13 · 2026-12-02

- 增加 ScatterBlackboard：直接从黑板遮罩在层内、内边缘或外扩带生成点，无需 Geometry。

## 0.15.12 · 2026-12-02

- Scene SOP 工具栏新增 Create Group，可框选成组、拖动组标题、改名、解组与撤销，随图保存。

## 0.15.11 · 2026-12-02

- PointReplicate 新增可选 World mask 输入；按子点（以及保留父点）的最终世界 XZ 位置筛选，不补点。

## 0.15.10 · 2026-12-02

- CopyToPoints 单节点预览不再截断模型或点球；共享原型线框，剔除视锥外实例。

## 0.15.9 · 2026-12-02

- 三个节点画布支持 Ctrl+C / Ctrl+V 在鼠标位置复制粘贴；支持多选、内部连线、Del 和撤销。

## 0.15.8 · 2026-12-02

- GetAssets 默认输出全部正权重的 Prefab 原型，直接接 CopyToPoints In1 即逐点按源权重选择；不需要 Merge、重复填写权重或重接旧图。Pick Once Per Cook 可恢复旧的整批单选行为。

## 0.15.7 · 2026-12-02

- Scene SOP：编辑器中的 GetAssets、GetAsset 和 GetGeo 可读取关闭 Read/Write 的导入模型；无需修改 FBX 导入设置。独立 Player 中运行时读取仍要求源网格启用 Read/Write。

## 0.15.6 · 2026-12-02

- SetLayerFromMeshBlackBoard 直接在 GlobalBlackboard 的地图格上做 XZ 投影；网格线、手绘和 Mesh 覆盖共用原点和地图格距。Mesh 只要与地图格有正面积重叠就占满该格，GetBlackboard 与 Debug 都读取这份压缩覆盖。旧快照原样保留，重烘对应 Mesh 层后生效。

## 0.15.5 · 2026-12-02

- Scene SOP：CopyToPoints 的原型输入可留空，Generate 与选中预览仅显示目标点的 Scene 球，不生成球体模型。开启 Gizmos，每 Host 最多显示 4000 个球。
- 自动更新只关注输出和显式预览所依赖的节点；脱离流程的实验节点不参与生成。右键 Ignore node 切换黄色外框，保留接线；兼容输入旁路，无兼容输入则输出空。ForEach 两端一起旁路整个循环。

## 0.15.4 · 2026-12-02

- GetBlackboard 支持同一块黑板的多层规则，Any/All 组合、按层取反与独立字典查询，仍然输出一个 World Mask；现有单层节点无需迁移或重接线。

## 0.15.3 · 2026-12-02

- SetLayerBlackboard 笔刷对齐 GlobalBlackboard Debug 的可见大格，点击/擦除覆盖整格，绘制期间不随镜头改变粒度。手绘数据直接由黑板以所在层的颜色填充（包括 Bake 后），不再显示成斜线或仅限鼠标附近的小格。

## 0.15.2 · 2026-12-02

- Scene 绘制直接显示所连 GlobalBlackboard 的当前 XZ 网格；去掉跟随鼠标的局部网格。Paint、Mesh 投射、纹理采样与 Debug 共用坐标换算。手动模式绘制时显示编辑网格，退出后 Debug 仍显示已发布快照。

## 0.15.1 · 2026-12-02

- Scene SOP Graph 的错误节点显示红框与 `!`，悬停标题或选中可读错误。必接线缺失/类型不符实时提示；生成、预览及 Blackboard Bake 按节点 ID 定位，不依赖节点名称。

## 0.15.0 · 2026-12-02

- Scene SOP 的 Preview selected node 改为 Scene 视图临时独览；Exit Preview 恢复场景。点输出新增 Preview point size 屏幕尺寸滑杆，不影响生成数据或实例大小。

## 0.14.2 · 2026-12-02

- 修复 XinPP 示例的遮罩、散点实例与活动 SceneOutput 链路；新增已绑定的 XinPP-Preview 场景。Host 生成时如缺少活动输出，会提示如何连接 SceneOutput。

## 0.14.1 · 2026-12-02

- 修正 GlobalBlackboard 的 Mesh 层 Debug：完整填色显示已发布占用格，不再只画前 256 格。显示使用快照原点及粒度，并在单层/整板 Bake 后立即刷新。图层面板显示已烘焙的命中格数。

## 0.14.0 · 2026-12-02

- 新增 `SetLayerFromMeshBlackBoard`：Hierarchy 子树网格投射到 GlobalBlackboard 的 XZ 图层，支持 Bool / Dictionary、单层或整板 Bake、Live 及烘焙覆盖范围 Debug。烘焙数据按行压缩，不持有场景引用。

## 0.13.0 · 2026-12-01

- Transform 新增九通道独立 fx、循环变量显式引用与逐级缓存，ForEach 支持嵌套与外层金色端口；附楼栋/楼层嵌套示例。

## 0.12.0 · 2026-12-01

- ForEach Begin 提供可接线的 Iteration / Count / Value 参数输出；循环区自动分组，可整体拖动。End 可在 Debug Mode 下单独发布选中轮次，示例图改用显式计数连线。

## 0.11.0 · 2026-12-01

- Scene SOP 新增成对的 For Each Piece、整数 class 分组、Transform 平移元数据绑定及单轮预览；配套 SplitFaces、ExplodedView、Connectivity 和六面 ForEach 示例图/场景。

## 0.10.0 · 2026-11-30

- Scene SOP 新增 `GetAssets`：支持批量拖入 Prefab 或递归导入 Project 文件夹；按权重和种子选择一个 Prefab，输出与 `GetAsset` 兼容的几何。

## 0.9.1 · 2026-11-30

- GlobalBlackboard 每层新增 Bake Layer；可首次仅发布一层或独立替换旧层，保留其他已发布层。共享格网参数修改须整板 Bake。

## 0.9.0 · 2026-11-30

- GlobalBlackboard 新增 Bake：按节点保存独立快照（世界网格、层定义、手绘值和纹理通道）。Manual Bake 模式下仅手动发布，重复生成复用读取索引，不采样源纹理。新建黑板默认手动；旧图保持 Live，首次点击 Bake 即迁移。

## 0.8.2 · 2026-11-30

- GlobalBlackboard 新增 Scene Debug 开关，显示世界 XZ 网格、输入范围、单格尺寸和图层信息；仅编辑器显示，不触发生成。

## 0.8.1 · 2026-11-30

- Scene SOP 创建菜单将五个黑板节点集中到 `Create SOP → Blackboard`；拖线创建时，兼容的黑板节点也单独分组。

## 0.8.0 · 2026-11-30

- Scene SOP 新增 GlobalBlackboard、TextureBlackboard、SetLayerBlackboard、GetBlackboard、FilterPointsByBlackboard。支持世界 XZ 网格、逐层输入口、图片通道映射、Scene 手绘与 Bool/Dictionary 查询。
- ScatterSurface 可选接世界遮罩，支持固定数量与密度两种行为；提供 BlackboardScatter 示例图，不改变旧图节点枚举和原有无掩码采样。

## 0.7.0 · 2026-11-30

- Scene SOP 的 `FilterByAttribute` 支持选择位置、顶点色、旋转、缩放及单通道，并选择六种比较条件；保留旧图红色通道阈值语义。
- `PointAttributes` 可写入三轴欧拉角和非均匀缩放；`CopyToPoints` 使用过滤后保留的完整点变换。

## 0.6.1 · 2026-11-30

- GetGeo 的 Live World Mesh 改为操作结束后刷新一次：合并同一轮变换的输出与预览更新；持续运动或 Scene 手柄未释放时保留旧结果。

## 0.6.0 · 2026-11-28

- GetGeo 新增 **Live World Mesh**，支持世界变换烘入与 Host 侧按需刷新已生成或预览的分支；不改旧图默认行为，不改分页格式。

## 0.5.4 · 2026-11-28

- Scene SOP Host 的 Inspector 新增 **Open Scene SOP Graph**；多个场景 Host 共用同一图时，从哪个 Host 打开，生成与清除就作用于哪个 Host。

## 0.5.3 · 2026-11-28

- Scene SOP 节点预览改为 Scene 视图前景叠加，保留 Gizmos 显隐开关和 4000 个预览元素上限，不改动场景几何、材质或 Game 相机。

## 0.5.2 · 2026-11-28

- Scene SOP Graph 新增 `autoUpdate` 开关，按当前图和 Host 的编辑修订自动合并触发生成；可随时关闭或清除待执行的更新。

## 0.5.1 · 2026-11-28

- Scene SOP Graph 端口拖到空画布可搜索、创建并自动连接兼容节点；支持双向接线、Primitive 形状与 Merge 模式、键盘选择和一次 Undo。

## 0.5.0 · 2026-11-28

- 新增独立 Scene SOP 图、场景输出 Host 和节点编辑器：24 种操作，可从 Project/Hierarchy 拖入几何，组合原型池、点集和场景，复制结果可再次采样。保留原 World/Geometry 图与旧数据格式。
- 交付正本 TestGenerate 的 75 节点示例、五个 FBX、场景、10 项新增 EditMode 测试与可重跑的渲染/更新/清除验证。结果见 `Documentation~/TestGenerate/`。

## 0.4.2 · 2026-11-28

- 世界图与几何图支持矩形框选、追加/切换选择、全选、选区取景、整组拖动和删除。组移动和组删除各记录一次 Undo；未更改图或烘焙格式。

## 0.4.1 · 2026-11-28

- 移除 `WorldHost` 的 `Scatter Meshes`、`Scatter Materials` 序列化字段和旧槽位面板。自定义散布外观仅来自 `CopyToPoints` 的 Prefab；旧图未配置节点时仍显示内置原型。旧宿主自定义槽位不会自动迁移。
- 未更改图、页或发布包格式。

## 0.4.0 · 2026-11-28

- 世界图增加 `CopyToPoints`（`Points → Points`），支持在点节点后一键插入、选择 Prefab、完整层级分帧实例化或静态单网格 BRG 模式。切换 Prefab 不改变点数据或其缓存键。
- 修正宿主旧 `Scatter Meshes` 的添加流程：显式创建空槽、支持单 Mesh 模型根对象，不将 Prefab 当成 Mesh 默默丢弃。
- Graph 3，Page/Kernel 仍为 2。只有使用新节点的包写格式 3，编辑器烘焙生成 GUID 引用资源；旧图与旧包仍可使用。

## 0.3.1 · 2026-11-28

- 世界图、几何图共享双层背景网格、光标锚定缩放、平移、全图取景、节点自由拖动、双向拖线和上下文菜单。支持替换/断开输入、批量断线、阻止错类型和环路、撤销/重做。几何图资产可双击打开。
- Graph / Page / Kernel 仍为 `2`，已有图和发布包无需迁移或重烘焙。

## 0.3.0 · 2026-11-28

- P0：独立世界包读盘/校验/解码基准、冷驻留提交拆分、首个相机可见地形、分分钟的 30 分钟蛇形往返。提供独立 Player 的 GPU 像素读回验证和原始报告。
- P1：新增可选 `GeometryGraph`；带类型的多输入 DAG、C# 算子及读写/影响范围声明、带参数子图、节点画布、地块可视化。支持样条距离、地形压平、路面、排除与分类散布。`Wrangle` 支持多语句、向量、命名属性和条件选择；`DeleteFaces` 独立处理拓扑。新增 `RoadWorld`、`MeshLab` 示例，原 `ForestDemo` 不变。
- P2：远近地形独立索引、跨分辨率边缘过渡、近景地形碰撞、三类 BRG 原型、磁盘缓存容量淘汰、按世界槽保存的实例添加/替换/删除覆盖。基础世界包保持只读。
- 版本：Tool `0.3.0`，Graph / Page / Kernel 均为 `2`。不改旧 Op 的编号；图 1 按原语义加载、不自动改写。包 1 可读但没有独立粗页；要获得远景 I/O 收益请重烘焙。新缓存使用 v2 命名空间；旧工具不能打开新包。实例覆盖存档单独使用格式 1。
- 验收和复现见 `Documentation~/v0.3.0/RESULTS.md`。

## 0.2.0 · 2026-11-28

- 新增可重复的 Play / Windows Player 诊断：冷驻留、只转镜头、连续拖路、跨块流送；按阶段导出主线程 P95/P99、提交耗时、读盘/生成/失效页和内存采样。
- 调度器复用前一驻留窗口中未变的页指纹。道路移入、移出或形状变化均保留原失效规则；新旧图算法依赖无法证明相同时仍重新计算 SHA-256。
- 工具版本升为 `0.2.0`；Graph、Page、Kernel 仍为 `1`，原有配方、缓存与烘焙包可继续使用。无需迁移或重烘焙。

## 0.1.0 · 2026-11-28

首次可用版本：可编辑节点图、地形/道路禁植带/森林实例示例、小型属性表达式、自定义高度核、增量页缓存、带索引的烘焙包、分块流送、BRG 绘制及 EditMode 测试。

| 版本字段 | 初始值 | 迭代规则 |
|---|---:|---|
| 工具 `PdgVersion.Tool` | `0.1.0` | 每次对外迭代更新，修复增 patch、兼容功能增 minor、不兼容工具 API 增 major；同步追加本记录。显示在窗口，写入世界包 |
| 图结构 `Graph` | `1` | 修改节点持久化语义或序列化结构时升级并提供迁移；已发行 Op 数值禁止重排/复用 |
| 二进制格式 `Page` | `1` | 修改页或包格式时升级，缓存命名空间随之切换；首版拒绝未知格式，保留源图重烘焙 |
| 生成算法 `Kernel` | `1` | 内置算子语义、采样或随机序列改变时升级，使旧结果失效；自定义插件独立升级 `CacheKey` |

地块内容指纹（SHA-256）是页的持久修订标识，不是工具版本；宿主的 Revision 是当前会话的计划修订计数，不写入磁盘。只改界面无需强制清空世界缓存。

