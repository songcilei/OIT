# v0.3.0 使用与扩展指南

## 1 · 数据通路

`WorldGraph` 保留原地形/散布配方；可选的 `GeometryGraph` 承担几何合成。编辑器在**主线程**校验依赖和类型，读取导入 Mesh 的可读数据，并快照插件参数；后台线程只使用快照、列数组和数值，生成 `Page`。保存的是页数据，不是场景对象。流送线程从索引定位页面、校验、解码、准备数组；主线程只创建/替换 Unity Mesh、碰撞体和 BRG 资源。生成器不接触场景，Renderer 不执行节点。不是 GPU 零拷贝：Unity 资源创建、数据上传和 PhysX 烹制仍有主线程成本。

三路终端分别选择 `heightOutput`、`pointsOutput`、`meshOutput`；`-1` 表示保留原高度、保留原散布、无附加网格。每个算子有一个输出，可扇出到多个输入。单次求值共享依赖；持久缓存的粒度是**输出页**，不是每个中间节点或每个属性。若地形算子显式连入 `Points`，它得到旧配方独立生成的基础点集，不递归读取自己的最终散布结果。

## 2 · 搭图与检查

1. `Assets → Create → PDG → Road World Example` 可创建**独立的新配方**。现有图可在 World Graph 的 **Geometry DAG** 字段绑定另一张几何图。
2. 打开 **Tools → PDG → Geometry Graph**，拖标题排版；先点源 `OUT` 再点目标 `IN`，或用右侧下拉框选源。错误类型不能连接；循环、缺输入和未绑定子图参数在编译时拒绝。增加 `Custom` / `Subgraph` 后，先指定资产和输出，再点 **Initialize typed ports**。
3. 选节点，指定预览地块、可选基础 WorldGraph，点 **Cook selected node**。高度和距离显示热图、点集显示散点、曲线和网格显示俯视线图。它只算一个块，不写缓存。点/边预览有显示上限，不等于输出数据被截断。
4. 样条使用世界空间 XYZ 的 Catmull–Rom 控制点；选中 `Spline` 后可拖 Scene 手柄。`Distance` 是 XZ 到采样折线的无符号距离，同时返回最近位置的道路高程。`Flatten(height,distance)` 形成路床及平滑路肩；`Road(curve,height)` 按块裁切路带；`ClearAndClassify(points,distance)` 排除路旁实例，再分配松树、阔叶树、石头三个原型 ID。宿主的 **Scatter Meshes / Materials** 可替换三个显示原型，不改基础实例数据。
5. 子图无参数时继承当前地块数据。需要参数时，在子图放置 `Argument` 节点，声明类型和从 0 连续编号的槽；在父图 `Subgraph` 选子图及输出节点号，对应输入端口就会出现。子图资产不可递归。单个子图最多 8 个参数；主世界输出不允许未绑定参数。

## 3 · Wrangle 2：对真实 Mesh 写代码

`ImportMesh` 需要 Unity 导入设置 **Read/Write Enabled**，选择导入文件中的 Mesh 子资产；`Tile` 决定发布到哪块。`P` 为块局部坐标，`N/Cd` 为三分量，`uv` 保留二维；其他命名列以三分量存储，标量广播。导入不按位置焊点，因此同一几何位置的两片 UV 岛可以保持不同的 UV。当前不保留骨骼、BlendShape、切线、所有子材质或完整 Houdini point/primitive/detail 属性体系。

```text
@weight = select(@P.y > 4, 0.9, 0.2);
@P = @P + @N * @weight;
@Cd = select(@P.y > 4, vec(0.96,0.42,0.06), vec(0.04,0.55,0.72));
@keep = @P.y > 2;
```

- 可写 `@P/@N/@Cd/@uv`、分量 `.x/.y/.z`、自定义权重；算术 `+ - * /`，比较 `== != < > <= >=`。`select(condition,a,b)` 是条件表达式，不是完整的 VEX `if` / 循环；比较和条件使用标量或向量首分量。命名列随附加 Mesh 一起缓存、烘焙、读回；内置材质消费顶点色，其他列不自动作为材质输入。
- `DeleteFaces` 保留三个顶点的 `@keep.x` 都大于零的三角形，不焊点、不重排剩余顶点或 UV。需要新增点/面时可用 C# 算子返回新的 `Surface` 列及索引；本版未提供完整的建模节点库。
- `MeshLab` 使用自带的分 UV 岛 OBJ，着色已通过真实相机渲染检查。Shipped sample 另有将模型移到地块中央的平移。此解释器用于短几何表达式，不是任意 C# 编译器，也不取代旧图的标量 Wrangle。

![导入 Mesh：沿法线位移并按高度着色](mesh-lab.png)

## 4 · 新增一个 C# 算子，不改调度器

可直接阅读 `Runtime/SplineShoulderOperator.cs`：这是一个完整的**高度场 + 曲线 → 高度场**插件，不是调度器内置的特判。`NormalOffsetOperator` 是更小的网格例子。

1. 派生 `GeometryOperator`，添加 `[CreateAssetMenu]`。声明 `Inputs`、`Output`、`Reads` 和 `Writes`；提供 `VersionKey`。这些声明是插件契约，不是对受信任 C# 的安全沙箱。
2. `Compile()` 在主线程读取参数，返回纯 `GeoKernel`。不得在工作线程抓取 Unity 对象或改传入数组；写入列前复制，只使用连接的输入值。逐行或逐批检查 `context.token`。算法有变化要升级 `VersionKey`。简单序列化参数默认进入 `ParameterKey`；引用外部资源时须重写它，加入稳定的资源内容版本，不要使用会话实例 ID。
3. `Influence` 默认全域。插件若声明有界 XZ 矩形，还要给出输出同类型的透传输入。编译器对地块加一圈高度采样 halo 判断相交，外侧不执行插件并复用透传依赖的指纹；插件自行处理矩形内部的衰减和边缘连续性。本版内置通用样条变化可能保守地使整个依赖分支失效，并非所有算子都能局部失效。
4. 试用：Create → PDG → Extensions → **Spline Shoulder (Height + Curve)**，在复制的 RoadWorld 图添加 `Custom`、绑定该资产，连接基础 Height 和 Spline。把 Terrain output 和 `Road` 的高度输入改为新输出；无需修改 WorldHost、烘焙器或渲染器。`BinarySdkOperatorBakesAndScopesUpdates` 回归测试检查双输入、局部变更和读包一致性。

## 5 · LOD、碰撞、缓存与玩家修改

- 总半径 `radius` 覆盖一个方形窗口；`detailRadius` 内请求细地形和散布，外圈只请求粗地形。`terrainCollision` 只给精细页绑定与显示相同的 MeshCollider。粗细切换先准备新页，再替换；为防止近处地面出现空窗，旧 LOD 可短暂保留到新页提交。边缘带缝合原始精细边界和粗网格，两档同地块网格，不是无限四叉树。外圈不生成碰撞，也不显示铺装/植被。
- 包 2 每块有三个独立偏移，分别存细地形（含可选附加网格）、粗地形（含边缘）、散布（含可选种类）。包 1 可兼容读取，但只能在读完老细页后降采样。实时生成模式粗页有独立缓存，不编制附加网格；为保持地形边界，冷生成仍需评估基础高度采样。
- `cacheMiB`（默认 1024）是磁盘**软配额**。实时宿主在后台周期检查，烘焙也做分批及结束时检查；最旧写入的合法生成页优先淘汰，不是严格逐访问 LRU。不删 `.pdgw`、存档、未知命名文件、符号链接或旧版缓存。运行中 CPU/上传预算也以页为粒度；单张超大页可超过一帧时间或一轮字节预算，不能据此承诺严格帧率。
- 在 WorldHost 设置**稳定且每个逻辑世界唯一**的 `saveWorldId` 才启用覆盖；同一个存档槽不要由多个宿主同时写。基础世界包不变；覆盖落在 `Application.persistentDataPath/PDG/Saves/`，按世界和地块叠加。空槽名不加载存档，也不为拾取保留点集。

```csharp
// 主线程，宿主已初始化。玩家点击地面的世界位置，删除最近的已加载实例。
if (host.TryRemoveNearest(hit.point, 1.5f)) { /* 已保存 */ }
// 人工放置石头：块 (2,2)，块内 X=3.25、Z=6，Y 为世界高度，缩放 1.2。
host.SetInstanceOverride(2, 2, new Vector4(3.25f, 1f, 6f, 1.2f), 2, false);
// 批量编辑可传 persist:false，完成后调用 host.FlushOverrides() 再停用宿主。
```

实例身份目前使用**地块内 XZ 量化到毫米**。同一位置再次设置是替换；删除原树时应使用拾取或原实例坐标。更换散布种子、分块尺寸或移动原点后，应换存档槽或自行迁移。覆盖的是实例的添加/替换/删除，不是任意地形雕刻、联网同步或存档冲突合并。

## 6 · 规模与兼容边界

有限世界：最多 128×128 块，地块边长 4–512 m，地形每轴 2–64 格，散布每块最多 128² 个候选。上限是输入保护，不等于最大配置已经在所有设备实测。附加网格每页最多 65,535 顶点、196,608 索引和 16 个自定义列，单页还有 16 MiB 编码上限。页有校验，包是原子发布；当前不压缩。已验证 Windows、D3D11、URP；不覆盖移动端、WebGL、生产美术地图、GPU 实例级剔除或屏幕显示延迟。
