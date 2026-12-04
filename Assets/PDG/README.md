# Unity PDG World · v0.16.0

Unity 2022.3.62f3 / URP 14，桌面优先。可以把高度场、曲线、点集和导入的 Mesh 接入同一张几何图，后台生成带版本的分页数据，由 Unity 主线程分别提交地形、附加网格和 BRG 实例。Player 可以不携带图引用，只读发布包。

**Scene SOP 手动分组：** 框选至少两个节点，点击 `Generate / Update` 左边的 `Create Group`。拖动绿色标题栏可整体移动；选中组内节点后可在右侧改名或 `Ungroup`。仅整理画布，不新增循环或修改接线。

**Voronoi 密度图：** 第一个 Scatter 的 Points → `Voronoi` → 第二个 `ScatterSurface` 或 `ScatterBlackboard` 的 **In2 GrayTex**。不能把结果接回种子节点本身。世界 XZ，Cell Value 按最近种子分区赋灰，Nearest Distance 按最近点距离 / Gray Distance 从黑到白，可 Invert。默认范围是种子包围框加 Gray Padding，也可指定世界原点与尺寸。Preview selected node 在世界 Y=0 显示图像。黑色和图外不出点，白色保持原密度；固定 Count 会有限补采，Density 按灰度减量。

**从黑板直接散点：** `Create SOP / Blackboard / ScatterBlackboard`，将用于散布的 `GetBlackboard` 接入 **In0 `Use Layer`**。可选的 **In1 `World Mask`** 接另一个 `GetBlackboard`：命中的世界位置不出点，遮罩不参与基础层边缘的计算。固定数量在剩余区域有限补采，密度模式不补点；旧图的 In0 接线不变。`Interior` 在命中区域散布，`Inner Edge` 只取有空邻居的内侧地图格，`Outer Band` 在向外 1 到 N 格的新增区域散布（不含原层）。按世界 XZ 四邻接计算，孔洞也算边界；支持固定数量、按世界面积密度、Seed 和 Relax。只接受有限区域（无界反选需与有限正向层求交）。单次最多输出 10 万点；源格扫描与外扩分别有 200 万格保护，不会静默截断。对齐的 Mesh 层直接按地图格扫描。

**画布快捷键：** 在 Scene SOP、World 或 Geometry 画布选中或框选节点，按 `Ctrl+C`，将鼠标移到目标位置后直接按 `Ctrl+V`。副本保留参数、相对布局和选区内部连线，自动成为当前选区；`Del` 删除选区，`Ctrl+Z` 撤销。

**只看一个节点：** 在 Scene SOP Graph 选中节点，点击 `Preview selected node`（Scene 视图需开启 Gizmos）。`ScatterSurface` 等点输出可在按钮上方用 `Preview point size` 调整球的屏幕大小，不改散点、实例或 Game 视图。点击工具栏 `Exit Preview` 恢复场景。

**用节点几何写黑板：** `Geometry → SetLayerFromGeometryBlackboard → GlobalBlackboard 的 Layer 输入`。从世界正上方将三角面投影到该板 XZ 地图格，不需创建场景对象。Bool 写 true，Dictionary 写指定键的布尔值。Manual Bake 模式点击 `Bake Layer` 或整板 `Bake` 后才生效。

**用场景 Mesh 限制散布区域：** 在 Scene SOP Graph 右键 → `Create SOP / Blackboard / SetLayerFromMeshBlackBoard`，把 Hierarchy 父物体拖到 `Hierarchy Parent`。其输出接 `GlobalBlackboard` 的目标 Layer；在该板上指定世界 XZ 原点、Cell Size，点击 `Bake Layer`。用 `GetBlackboard` 选这层，接 `ScatterSurface` 的遮罩输入（或 `FilterPointsByBlackboard`）。默认包含未激活后代，不需要 Collider。按三角形/四边形在 XZ 的非零面积投影写入黑板可见的**整块地图格**，不按包围盒填充；仅贴边或纯竖直的面不占格。小于一个地图格的孔或窄缝可能随该格一起被覆盖。`Map Tile Cells` 指定每个地图格一边含多少底层格（1 = 精细底层格；0 = 自动，沿用已发布的地图格距）。改变格距请用 Bake All Layers；升级旧图而不改格距，只需重烘 Mesh 层。Bool 层命中为 true；Dictionary 命中写指定键（默认 `occupied`）= true。Manual Bake 后移动/删除原物体不改变已烘焙数据；Live 在下次生成读取当前姿态。同一 Graph 的 Bake 快照共享，Hierarchy 绑定按 Host 区分。

**从场景对象打开图：** 选中带 `Scene SOP Host` 的对象，在 Inspector 点击 **Open Scene SOP Graph**，即可打开该 Host 的 `Graph` 并以当前对象为生成目标。

**Scene SOP 快速建节点：** 左键从输入或输出端口拖到空白画布松开，直接键入节点名搜索。例如从 Grid 的输出搜索 `scatter`，或从 CopyToPoints 的原型输入搜索 `box`。点击或 Enter 创建并接线，Esc 取消。

**Transform 参数表达式（fx）：** 打开 `Tools → PDG → Open Nested Loop FX Demo`。选 `Place floor (fx)`，平移、旋转、缩放的九个分量均可单独切换 `fx`。`@iteration / @count / @value` 指当前最内层；选中 Transform 后，将外层 Begin 的金色端口拖到右侧参数框，或点 `@ ▾` 选择 Begin，可插入 `@building.iteration` 这类引用。别名保存在 Transform，绑定 Begin ID，不随节点改名。插入替换常量，已有公式末尾为运算符时接在其后，否则追加加项。支持小数、四则、`%`、括号、`min/max/clamp/lerp`；旋转单位是度。打开 `fx` 的轴以公式值为最终值，关闭恢复原常量/旧线，不会叠加两次。End 的 Debug Mode 可配合生成；内层单轮 Preview 在上层调试序号（未开 Debug 则序号 0）下计算。生成或预览 End 后，Transform 面板显示上次实际求值及轮次，不会随编辑覆盖参数。错误保留上次成功生成的场景内容。

**ForEach 分块循环：** 打开 `Tools → PDG → Open ForEach Pieces Demo` 即可运行 Box 六面示例。右键 `Create SOP → Loop → For Each Piece` 创建配对 Begin / End，将要逐块运行的节点接在中间，End 接下游。Begin 的 `Piece` 按输入顺序逐块；`Integer Class` 按 `Connectivity` 产生的整数 class 从小到大分组，同值一起执行。Transform 可用 `Translate Binding` 选择 Iteration（从 0 开始）、Count（轮数）或 Value（class 值，Piece 模式为序号），平移为 `Translate + Binding Multiplier × 元数据`。在 End 设 `Preview Iteration` 并点 `Preview This Iteration` 只画该轮，关闭 `Debug Mode` 时 `Generate / Update` 合并全部。生成和预览分离，支持嵌套独立分块；无反馈或并行循环。拆面按显式 face ID；没有面 ID 的导入模型以三角形为面，不猜测四边面。Connectivity 只按共享顶点索引连通，不按位置焊接。ExplodedView 按各 Piece 包围盒中心相对整体包围盒中心的偏移乘 Strength 向外移动。

**循环计数接线与调试：** Begin 的金色 `Iteration / Count / Value` 三个整数输出可以一对多拖到各节点的 `Int:` 参数输入。`Iteration` 从 0 开始，`Count` 是总轮数，`Value` 是整数 class（Piece 模式为序号）。如 `Iteration → Transform / Int: Translate`（平移 = 基础平移 + Binding Multiplier × 输出值），`Count → ScatterSurface / Int: Count`，`Value → GetAssets / Int: Seed`；整数接线不会覆盖图里保存的参数。Begin/End 配对即显示区域，连接到 End 的循环分支自动纳入；拖动蓝色组标题可以一起移动。可引用活动外层 Begin 的计数器，不能引用兄弟循环或已经退出的循环。End 上打开 `Debug Mode`，设置 `Debug Iteration` 并生成，将只向下游发布该轮；越界会报错，不悄悄选其他轮。`Preview This Iteration` 仍只是预览，不改发布结果。

**GetAssets 加权 Prefab：** 右键 `Create SOP → GetAssets` 后用 `Add Prefab / Weight` 逐项填写；也可将 Project 中的文件夹或多选的 Prefab 拖到空白画布，一次创建一个节点。文件夹递归收集 `.prefab`，按路径排序并去重；列表是拖入时的快照。每项初始权重为 1，0 不参与；例如 3:1 的概率为 75%:25%。默认输出整个带权原型池：直接连接 `CopyToPoints` 的 In1，每个目标点独立使用这些相对权重，无需 Merge 或重复设置权重。固定输入和 Seed 可复现，单次结果不保证各项数量相同。`Pick Once Per Cook` 可恢复旧版整批共用一个原型的行为；`Override Pool Choice` 可在复制端改用 First/Cycle/Weighted。单拖一个 Prefab/FBX/Mesh 保持 `GetAsset`，拖场景对象保持 `GetGeo`。编辑器中读取这些模型不需要开启 FBX 的 Read/Write。若要在独立 Player 运行时重新生成，则需要开启对应源模型的 Read/Write。

**自动生成：** 在 Scene SOP Graph 顶部勾选 `autoUpdate`（默认关闭），节点参数、连线或节点结构变更后会自动执行 Generate / Update；连续编辑会合并，清除后直到下一次编辑才会再生成。

**节点预览：** 点击 `Preview selected node` 后，黄色点、曲线和网格线框在 Scene 视图中透过地形与模型显示；关闭 Scene 视图的 Gizmos 可临时隐藏预览，不影响 Game 视图。

**GetGeo 实时世界网格：** 绑定 Hierarchy 对象，勾选 **Live World Mesh**（默认关）。`Include Children` 决定是否包含子物体 MeshFilter。点一次 **Generate / Update**（或仅 **Preview selected node**）后，Host 会监视该分支的世界变换、层级和 sharedMesh 替换；不依赖图窗口或 `autoUpdate`。点 **Clear** 停止监听。世界顶点/法线在读取时烘入；在 Host 的统一图空间计算和渲染时再换算，不会重复位移。用作 `CopyToPoints` 原型时保留已烘入的位置偏移，需要原型围绕自身轴心复制请关闭开关。约每 0.1 秒只检测变动，不重建网格；Scene 手柄拖动期间保留旧结果，松手且连续约 0.25 秒未检测到新变动后，只更新一次。脚本/动画或 Inspector 修改同样等变换稳定后才更新；持续运动不会逐帧生成。运行时脚本若在同一 Mesh 上原地改顶点/索引/属性，请在一次写入结束后调用 `host.NotifyLiveMeshChanged()`。不处理 SkinnedMeshRenderer 或 GPU 顶点动画。

**按点属性过滤：** 连接 `ScatterSurface → FilterByAttribute → CopyToPoints`（目标点输入）。在过滤节点选择 `Filter Attribute`、`Comparison`、比较值，只有通过的点会原样输出。`Position` 是图空间坐标，`Rotation` 是点记录的 XYZ 欧拉角（度，不对 360 取模），`Scale` 是各轴缩放，`Vertex Color` 是 RGBA。可选整个属性或单一通道；整值比较要求每个通道通过，`!=` 则任一通道不同即通过，`==` / `!=` 使用浮点近似相等。比如只保留高度 2 到 8 的点，串联两个节点：`Position Y >= 2` → `Position Y <= 8`。需要设置点的三轴旋转或非均匀缩放时，在上游 `PointAttributes` 勾选 `Write Rotation` / `Write Scale`；同时开启随机选项时，随机 Y 角度叠加在设定旋转上，随机倍率乘以设定缩放。旧图仍使用 `Vertex Color R <= threshold`。

## 世界 XZ 黑板（Scene SOP）

**手动烘焙（新建黑板默认）：** 接好 Layer、调整原点/粒度或手绘后，点 `GlobalBlackboard` 卡片或面板上的 **Bake All Layers**。所有层一起发布；失败保留上一次成功快照。快照随图资产保存，`Generate / Update`、Scatter 和 Preview 只读这份数据。改动或删除源图、手绘标记、层定义或原点后，要再次 Bake 才影响生成；Debug 展示的是待烘焙的编辑数据。首次未 Bake 时会提示，不会偷偷烘焙。旧图维持 `Live`，按一次 Bake 即转为 `Manual Bake`，也可在 `Update Mode` 下拉框切回 Live。`autoUpdate` 只控制世界生成，不负责 Bake。打包前在编辑器中 Bake 并保存图资产；运行时读取烘焙层不要求源纹理可读。

**单层烘焙：** 在 `GlobalBlackboard` 参数面板对应 Layer 下点 **Bake Layer**，只发布这一层；其他层仍使用旧快照，不读取其纹理或标记。可从空快照开始逐层 Bake，尚未烘焙的层不可读取。首次从 Live 发布会切换到手动模式。若更改共享原点或单格尺寸，须整板 Bake，以免不同层使用不一致的世界坐标。要从快照移除已删除的层，也请整板 Bake。

**Scene 调试：** 在 `GlobalBlackboard` 卡片或节点面板勾选 **Debug**，保持这张 Scene SOP Graph 打开并开启 Scene 的 **Gizmos**。无需 Generate。调试图绘制在世界 Y=0：黄色十字是原点，青色网格显示各输入的联合范围，彩色框是各层的输入范围，手绘格用斜线标出。纹理框表示映射区域，不代表每个格子都通过阈值。标签列出单格尺寸、世界范围、图层类型和来源；没有数据时只显示 8×8 参考格，不是黑板边界。超大范围自动抽稀网格线，不改变实际粒度。Debug 仅在本次编辑器会话保存，不改变图资产或生成结果。

**直接试：** 在世界原点的 `Scene SOP Host` 上指定 `Samples/BlackboardScatter.asset`，点 **Open Scene SOP Graph → Generate / Update**。示例用绿色通道限定 Scatter 范围，再用手绘的 `biome = forest` 格子过滤 Box。

1. 在画布空白处右键 → **Create SOP → Blackboard** 找到黑板相关节点。创建 `GlobalBlackboard`，设置 `Origin XZ`（第 0 格左下角的世界坐标）和 `Cell Size`（世界单位），用 **+ Add Layer** 新增并命名 Bool / Dictionary 层。每层有独立输入口；黑板**不用接 SceneOutput**。黑板作用域是当前图，不会按名字跨图串数据。格子沿世界 X/Z 对齐，负坐标向下取整，忽略 Y；重命名层不影响引用，删除被引用的层则需要重新选择。
2. 图片来源：把 `TextureBlackboard` 接到层输入。选可读的 `Texture2D`；数据图建议关闭 sRGB、关闭压缩、开启 Read/Write。`First Cell` 与 `Cell Count` 按格子而非米填写，纹理左下角对应最小 X/Z，每格按中心就近取原始 mip 0 的像素。Bool 使用所选通道 `>= Threshold`；Dictionary 把 RGBA 映射为最多四个自定义数字键（键留空则跳过）。范围外不重复贴图。
3. 手绘来源：将 `SetLayerBlackboard` 接到层，选中它并打开 **Paint in Scene**（Scene 视图须开启 Gizmos，不必开启节点的 Debug）。笔刷和网格使用接收该层的 `GlobalBlackboard` 的 `Origin XZ` 和 `Cell Size`；未接线不能绘制，接入多块黑板时请先选定绘制目标。在能看到世界 Y=0 平面的 Scene 视图左键点格或拖动，每次点亮黑板当前显示的一整格（面板 `Visible map tile` 显示其覆盖的底层格数），以层色实心显示；Shift 擦除整格，Undo 撤回一笔。Bool 使用 `Brush Bool`；Dictionary 用 `Brush Entries` 设置键名以及 Number / Bool / Text 值。一笔写入的是当前字典的副本。也可直接编辑 `Marks` 的 X/Z 格索引及值。数据保存在图资产中；改原点/粒度会改变这些格子对应的世界范围。
4. 创建 `GetBlackboard`，选择黑板和第一层，用 `+ Add Layer` 添加同一块黑板的其他层，组合输出一个 `World Mask`。`Match = Any` 取并集，`All` 取交集；每行可独立设置 Dictionary 查询和 `Negate Layer`。例如选 Areas 和 Ways，设为 All，仅对 Ways 勾选 Negate Layer，即为区域内排除道路。Bool 读取 true；Dictionary 支持按键存在、数字比较、布尔为真或文本相等判定。未标记格、超出图片范围或缺少键，均不匹配；`Invert` 对最终结果取反。脚本亦可用 `cook.Run(getNodeId).mask.Layer.ReadBool(world)` 或 `TryRead(world, key, out value)` 读取第一行的原值；`mask.GetLayer(i)` 读取第 i 行的原始 Layer（从 0 开始），`mask.Contains(world)` 获取组合后的布尔值。
5. **生成前限制范围：** `GetBlackboard → ScatterSurface` 的第二个输入 `World mask (optional)`。固定数量模式会在允许范围内补采，空或极稀疏区域可能少于请求数量（有尝试上限，可在预览摘要查看）；密度模式保留单位面积的采样密度，不把被遮罩区域的点挤到剩余区域。**过滤已有点：** 将候选点、`GetBlackboard` 分别接入 `FilterPointsByBlackboard` 的两个输入；再接 `CopyToPoints`。没有接遮罩的旧 Scatter 行为不变。`GetBlackboard → PointReplicate` 的第二个输入也接受同一 World mask。它按每个子点的最终世界 XZ 筛选，保留的父点同样检查；不会补采或改变剩余点的 ID。

## 从哪个场景开始？

| 想试什么 | 入口 | 如何确认生效 |
|---|---|---|
| 复现正本 `TestGenerate.hip` 的多分支场景 | **Tools → PDG → Open TestGenerate Demo** | 在 Scene SOP Graph 用 **Find node → Merge → merge5** 查看 2027 个避让点；改参后点 **Generate / Update**，或 **Clear** 清除生成物。见 [操作与实测报告](Documentation~/TestGenerate/README.md)。 |
| 一条路同时改三种输出 | **Tools → PDG → Open Road World Demo** | 在 Geometry DAG 选 `Spline`，拖 Scene 中控制点；观察地形压平、铺装道路、禁植带一起移动。选 `Distance`、`Flatten` 或 `ClearAndClassify` 后 **Cook selected node** 看指定块的中间结果 |
| 对普通模型写顶点代码 | 打开 `Samples/MeshLab.unity`，双击 `MeshLab.asset` → **Edit geometry nodes** | `ImportMesh → Wrangle` 沿法线推点、按高度写顶点色，保留 OBJ 的两片 UV 岛；把 Surface output 改成 `DeleteFaces`，用已有的 `@keep` 删除底部面 |
| 保留旧工作流 | **Tools → PDG → Open Forest Demo** | 原有单输入图、标量表达式和烘焙入口继续可用 |

## ForestDemo：在点上复制 Prefab

1. 打开 **Tools → PDG → Open Forest Demo**，在**世界图**点击 `Scatter`，右侧选择 **Insert CopyToPoints after this node**。它会保留原下游接线；也可以在画布右键添加 `CopyToPoints`，自行连接到 `ForestOutput` 所在的点分支。
2. 在新节点的 **Prefab** 字段拖入 Project 中的 Prefab 或模型根资产。无须改 `WorldHost`。Scatter 给位置，`RoadMask` / `DensityWrangle` 控制哪些点保留，最终存活的每个点按点的位置和缩放放置一个副本。当前一条有效实例输出链支持一个 Prefab，而非多个分支合并。
3. **默认：完整 Prefab。** 保留层级、材质、组件、根旋转与缩放；脚本和碰撞体也会实例化。只在驻留的细节块内分帧创建，卸载块时销毁。复杂物体建议先将 Scatter 的 **Candidates / axis** 设为 `3` 或 `4`，测试后再增加，不要按 BRG 的成本估算 GameObject 数量。
4. **可选：Mesh instances only。** 仅绘制网格，沿用 BRG，不运行 Prefab 组件。适合无子物体、根旋转为零、根缩放为一、单子网格且使用单一 DOTS 实例化兼容材质的静态原型。复杂树、LODGroup、多个 Renderer 请用完整 Prefab 模式。
5. **烘焙发布**：从编辑器 **Bake world** 会自动生成 Prefab 引用资源（`Assets/Resources/PDGCopyBindings`）。版本 3 的包只保存引用 ID 和模式，图引用为空的 Player 也能还原；发布时须把该资源和它依赖的 Prefab 随 Player 构建。只替换外部 `.pdgw` 不会向已构建的 Player 安装一个新 Prefab。不使用本节点时仍写旧版 2 包。

散布模型和材质只在 `CopyToPoints → Prefab` 指定；材质来自该 Prefab 的 Renderer。未使用此节点的旧图沿用内置原型。如果旧场景曾在宿主上覆盖模型或材质，请把对应资产配置为 Prefab，再从节点引用。

## 节点画布操作（世界图、几何图通用）

| 操作 | 方法 |
|---|---|
| 浏览 | 滚轮以鼠标所在位置为中心缩放（25%–200%）；中键拖动或 Alt + 左键拖动平移。工具栏 **Frame all** 或聚焦画布后按 **F** 显示全图。 |
| 选择、移动 | 左键点节点查看右侧参数；拖动标题移动，松手才记录一次 Undo。网格用于定位，不强制吸附。 |
| 框选与多选 | 空白处左键拖框，相交的节点即入选；Shift 点击标题或框选追加，Ctrl/Cmd 点击标题或框选切换。单击空白清空。 |
| 成组操作 | 拖任一已选节点的标题整组移动；Esc 取消当前拖动或框选。画布聚焦时 Ctrl/Cmd+A 全选，Shift+F 聚焦选区，Delete 删除选中节点；移动和删除均可一次撤销。右侧编辑的是当前主节点。 |
| 接线、换线 | 从 OUT 拖到 IN，也可以反向拖动，或依次点击两个端口。拖到已有输入会替换该条线；Esc 或拖放到空白处取消，不破坏旧线。类型不匹配或形成环路时拒绝连接。 |
| 断线 | 右键连线 → **Disconnect wire**；右键输入或输出端口断开指定输入或全部出线。Ctrl（macOS：Cmd）+ 左键点击输入端口可快速断开。 |
| 菜单 | 空白处右键 → **Add node** 在鼠标位置创建节点；节点右键可以断开全部连线或删除节点。修改支持 Unity Undo/Redo。 |

**发布**：在 World Graph 点击 **Bake world**；在 `WorldHost` 上开启 **Baked Only**。推荐从 `radius=3`、`detailRadius=1` 起步；前者是总加载半径，后者是铺装、实例、高分地形和可选碰撞的半径（单位均为地块）。旧宿主默认 `detailRadius=-1`，保持全精度行为。Graph 1 和老包仍能读；**重烘焙成格式 2**，远景才能不读细页。新缓存位于 `Library/PDG/v2`，不会清理旧版本缓存或用户的发布包。

**开发和验证**：[几何节点、扩展、存档与限制](Documentation~/v0.3.0/GUIDE.md) · [P0–P2 实测与原始数据](Documentation~/v0.3.0/RESULTS.md) · [版本记录](CHANGELOG.md)。性能是特定测试地图和硬件的结果，不是帧率承诺。
## v0.2 性能诊断

在自己的场景或 ForestDemo 中进入 **Play**，选中使用节点图的 WorldHost（不勾 Baked Only），运行 **Tools → PDG → Diagnostics → Run active world benchmark**。也可在 Player 中调用 `WorldBenchmark.Begin(host, writableReportDirectory)`。结束时 Console 输出 JSON 路径；菜单 **Open reports folder** 可打开报告目录，**Stop benchmark** 可提前结束。

基准克隆当前图，暂停选中宿主和主相机，使用临时相机和独立缓存。不会修改源图、发布包或生产页缓存。场景中其他活动脚本/相机仍可能影响读数。测试中断后会恢复宿主；原宿主需重新驻留页面。每次运行保留单独的 `cache-<run>` 和 JSON 以便排查，可在运行结束后自行移除对应诊断缓存。

| 阶段 | 输入与解释 |
|---|---|
| `cold-residency` | 从独立空页缓存开始，等待当前窗口全部驻留；不是操作系统冷启动或全图烘焙 |
| `rotate` | 固定位置旋转 120 个 Tick；出现读盘、生成或页提交则报告失败 |
| `road-drag` | 每 4 个 Tick 改一次道路端点，持续 120 个 Tick，然后等队列排空；任何地形页提交均判失败。自定义图应包含 RoadMask，且道路与驻留区相交，否则可能没有可测的森林工作 |
| `cross-tile` | 每 4 个 Tick 横向移动一个地块，在世界边缘折返，最后等待排空；使用前面阶段形成的混合冷热缓存，不代表纯读盘带宽 |

`tickP95Ms/P99Ms` 是 **PDG 宿主整个 Tick 的主线程墙钟时间**，包括计划更新、卸载、调度、提交，不包括渲染线程、GPU 或整个游戏帧。`submitP95Ms` 仅计替换页的绘制提交。P95 包含空闲 Tick，报告同时保留最大值和采样数。`payloadBytes` 是提交负载估算、不是驱动实测传输；`peakReservedBytes` 是 Tick 末后台任务的预算估算；`peakUnityAllocatedBytes` 是 Unity 分配器在各 Tick 末的采样峰值，不是 PDG 独占内存、进程 RSS 或显存。`generated/disk` 统计成功提交的页，不包含被丢弃任务的后台 I/O。对比不同版本时应固定图、相机路径、半径、CPU/GPU、图形后端和运行模式。

本机数据与原始 JSON 见 [v0.2.0 Windows Player 实测](Documentation~/v0.2.0/RESULTS.md)。

## 三分钟上手

1. 等待 Unity 完成脚本编译，选择 **Tools → PDG → Open Forest Demo**。菜单会先询问是否保存当前场景。也可以直接打开 Samples 中的 ForestDemo 场景，双击同名图资产。
2. 点击 `PointWrangle`，输入 `@P.y = @P.y + sin(@P.x * 0.2) * 3`。约 220 ms 防抖后刷新。切到 `VertexWrangle`，试 `@uv.x = @corner * 0.5`；点击 **Inspect** 看选定地块的前六个面角、共享点和 UV。示例使用纯色材质，改 UV 应看属性表，而非期待颜色变化。
3. 选 `Scatter` 调整每轴候选数；选 `DensityWrangle` 改密度；打开图窗口时在 Scene 里沿 XZ 拖动道路端点。道路在 v1 是线段禁植带，不是铺装道路网格。在右侧改变 **Forest tint** 只更新材质，不重新运行节点。
4. 用 **New graph** 新建示例配方，**Add node** 增加算子，先点源的 **OUT** 再点目标 **IN**。新图可用 **Attach to active scene** 绑定。图修改支持 Undo；循环、错误的输入域、不合法表达式不会覆盖最后一次有效预览。道路与地形使用世界原点，不跟随宿主 Transform。
5. **Bake world** 在后台烘焙全部地块，可取消。默认产物为 StreamingAssets 下的 `PDG/world.pdgw`；覆盖前会确认。给宿主勾选 **Baked Only**，即可只读烘焙包（Graph 可留空）。移动 Focus 或主相机跨块触发加载；编辑态默认围绕 Scene 视图的观察中心。

## 数据路径

- 图资产只存参数、稳定 ID、连线、编辑器布局。编译器从两个输出逆向校验有向图，形成不可变执行计划；第一版允许分叉，但每个算子只有一个输入。
- 高度和面角 UV 分列，网格拓扑隐式计算；相邻地块共享边界采样坐标，并用一圈额外高度计算边界法线。Scatter 使用稳定整数哈希抖动网格候选点，按三角面插值贴地，不是跨块泊松盘散布。
- 数据内核不创建 Mesh、Material、Renderer 或 GameObject。高度场填充使用 Burst 直接调用；表达式、小型属性操作和磁盘 I/O 使用受限后台任务，并不是所有算子均已 Burst 化。
- 地形页与森林页分开。页指纹包括输入链、运行参数、核/格式版本及地块坐标；只给相交的森林页加入道路端点。画布位置和全局叶色不参与指纹。候选点暂不独立持久化；改路会重跑受影响森林页的整条候选链。
- 主线程接收已准备好的页，按提交时间和上传字节预算切换。已驻留页在替换前可继续显示；过期任务不提交。预算是**页粒度软上限**：空帧允许一张大页以避免饥饿，不能保证严格的毫秒上限。后台有并发数和在途内存估算限制。
- 地形用逐页 Mesh，森林用 BRG、共享树模型和持久 GPU buffer；按页做视锥剔除，旋转视角无需重传实例矩阵。UI 的 MiB 是提交负载估算，不是驱动/GPU 实测流量。
- 编辑器缓存放在工程 Library 的 `PDG/v2`，可重建；Player 实时生成模式使用 persistentDataPath。发布包是**一个带偏移索引的文件**，按地块和内容层 Seek/Read，不全包反序列化。页有校验和；新包写完才替换原包。当前不压缩；v0.3 在本版本缓存目录中按配额淘汰生成页。

## Wrangle / 自定义 C#

旧图的标量 Wrangle 每个节点接受一行赋值，可带尾分号。支持 `+ - * /`、括号、`sin cos abs min max saturate`；除零返回 0。按域绑定属性，不编译任意用户 C#。

| 域 | 可读 | 可写 |
|---|---|---|
| Point | `@P.x @P.y @P.z`（世界坐标） | `@P.y` |
| Vertex | 以上，以及 `@uv.x @uv.y @corner`（三角面内索引 0–2） | `@uv.x` 或 `@uv.y` |
| Scatter / Density | 世界位置、`@density @roadDistance` | `@density` |

`RoadMask` 的距离在影响半径处截断，节点外部不依赖远处道路。`HeightExtension` 是首版 C# 插件入口：主线程 `Compile()` 捕获参数快照，返回可并行执行的纯函数；`CacheKey` 必须包含全部参数和插件算法版本。参考 `TerraceHeight`：Create → PDG → Extensions → Terrace Height，创建后赋给 `CustomHeight` 节点，在高度链中接入。多输入几何图和向量 Wrangle 见上方 v0.3 指南，两套表达式的域和语法不相同。

## 验证与范围

- Window → General → Test Runner → EditMode → `PdgWorld.Tests`。包括缓存、局部失效、接缝、角域、确定性、烘焙包读取、取消发布、百万候选点生成。
- 建议记录冷生成 / 热读盘 / 改路 / 只转镜头四条路径，分别测主线程 P95、GPU 时间、内存和提交字节。`MillionCandidateBenchmark` 只测 8×8×128² 个候选点的单工作线程生成，不画百万棵树。
- 当前目标：桌面 URP，支持 raw-buffer BRG 的图形后端（优先 Windows D3D11/12）。Player 构建须保留 URP Lit 的 DOTS Instancing 变体；在 Graphics 设置检查 BatchRendererGroup Variants，必要时设为 **Keep All** 后重新构建。参考样例材质显式引用 Shader。尚不支持非文件系统 StreamingAssets（例如 Android APK/WebGL）或 GPU 实例级剔除。v0.3 支持两档地形 LOD、近景地形碰撞和实例增量存档。
- 版本维护见 CHANGELOG。首版提供生成/渲染边界，不承诺任意世界规模或固定帧率。

### v0.1.0 实测记录

在独立的 Unity 2022.3.62f3 验证工程中，使用当前工程的包版本，未抢占已打开的 OIT 编辑器。9/9 个 EditMode 测试通过。一次单工作线程测试：1,048,576 个候选点，保留 463,422 个实例，耗时 128 ms（不含渲染、烘焙、I/O，不是性能保证）。

在 URP / D3D11 / RTX 3080 上验证了实际地形、植被和禁植带画面；修改全局叶色时提交页数不变。另构建并启动了 Windows x64 测试 Player：场景未绑定 Graph，从烘焙包读取并驻留 70 页，生成页数为 0。此次验证不包含完整 OIT 项目打包或目标设备上的帧时间长测。

![示例场景实拍](Documentation~/ForestPreview.png)

