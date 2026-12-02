# 验证复现（仅隔离项目）

普通使用不需要这些脚本。这里的 `.cs.txt` 不参与 Unity 编译。验证用 Windows x64、Unity 2022.3.62f3、URP 14、D3D11；不要在打开的生产工程对它运行构建脚本，因为构建夹具会创建测试场景、缓存和发布测试包。

## 编辑器与独立运行包

1. 建隔离项目，复制整个 `Assets/PDG`（含 `.meta`）、对应版本的 Burst、Collections、Mathematics、URP、Physics、Test Framework 等依赖。创建有效 URP 资源 `Assets/SmokeRP.asset`，包含真实 Renderer Data；保留 URP Lit 的 BRG/DOTS Instancing 变体。样例材质引用不可丢失。
2. EditMode Test Runner 运行 `PdgWorld.Tests`。若只想测读包或长测，可直接用主项目菜单 **Tools → PDG → Diagnostics**，无需安装这些夹具。
3. 完整独立包验证：将 `StandaloneProbe.cs.txt` 复制为**隔离项目** `Assets/StandaloneProbe.cs`，`PdgReleaseProbe.cs.txt` 复制为 `Assets/Editor/PdgReleaseProbe.cs`。在隔离项目执行 `-batchmode -projectPath ... -executeMethod PdgReleaseProbe.Build -logFile ...`。脚本复制 RoadWorld 配方、扩大到 32×32，烘焙 `StreamingAssets/PDG/soak.pdgw`；最终 Player 场景的 WorldHost 不绑定图，不在启动时自动生成。冷烘焙时间需要新的测试缓存目录；重复运行会命中缓存。
4. 运行 `BuildCheck/World.exe -batchmode -force-d3d11 -pdgDrive -pdgSeconds 1800 -pdgReports <可写目录> -logFile <日志文件>`。路径含空格时加引号。**不要传 `-nographics`**。可先用 `-pdgSeconds 15` 做短测。测试相机使用 640×360 离屏纹理、每帧明确提交 URP 相机请求；不依赖可见桌面窗口。`-pdgPack <绝对包路径>` 可覆盖包路径。强验证夹具在唯一一次确认首屏时会同步读回 GPU，以换取可验证的像素证据，因此它会干扰那一帧的帧时间。
5. `result.json` 有冷阶段和逐分钟统计；`scan.json` 是结束后另一次随机顺序遍历所有包页，计读取、校验和解码；`pixels.json` 和 `first-frame.rgb` 是带 GPU 读回短测的首屏证据（RGB24，640×360，自底向上）。`python summarize.py <result.json>` 输出长测摘要。时间从开启只读流送宿主算起，不包含程序启动/编译 Shader/离线烘焙的全部时间。随附的独立夹具是带像素读回的最终版；归档半小时数据的夹具同样每帧提交 URP 请求，但只在早期截取一次画面，以相机回调计首屏，不用像素差异作为长测通过条件。
6. 在同一隔离工程中把 `ReleaseBehaviour.cs.txt` 放入 Editor，调用 `ReleaseBehaviour.Check`（`-batchmode -force-d3d11`）。它打开空场景，创建一次性的存档槽，并检查近远地形射线命中、换块后的碰撞互换、砍树/人工添加/重载和基础包逐字节不变。写出 `behaviour.json` 后删除自己创建的临时槽。`MeshGpuCheck.Check` 类似，读取 MeshLab 的相机画面并检查两类顶点颜色。

## 指标定义

- 首个相机可见时间：渲染管线的相机完成回调中，已提交的地形 Renderer 包围盒进入该相机视锥。不是屏幕显示时钟。另一次 GPU 短测要求相机中心射线命中 PDG 地形，且与同机位空场景相比超过 2% 的像素发生变化。
- 冷驻留：新宿主在世界边角开始，等待该窗口满足 `IsSettled`。并非清操作系统文件缓存，不能推断 SSD 裸带宽。
- 所有 P95 使用 nearest rank；每分钟统计含空闲帧。`frameMax/frameP95/frameP99` 是相邻相机驱动 Update 的实时时间差，含 30 FPS 节拍，不是 GPU timer。`tick*` 是 PDG 主线程宿主范围；`packReadMs` 是**成功提交页**在工作线程读取/校验/解码的累计时间（可能并行），不可与主线程时间相加。
- `peakUnity/lastUnity`：Unity 分配器的进程采样，非 PDG 独占、非 RSS/显存。`peakManaged` 来自 `GC.GetTotalMemory(false)`；`reservedPeak` 是在途保守估算。首末三段均值及时间趋势用于描述本次观测，不是泄漏检测证明。

