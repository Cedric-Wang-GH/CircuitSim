# 架构设计（当前开发版）

> 状态：2026-12-22 无节点铅笔布线开发版（unreleased）  
> 本文对应当前源代码；旧的“手动连接点/断开/全局撤销”架构已不再作为当前交互目标。求解器、元件库、探针和文件模型中的大部分基础设施仍然沿用。

## 1. 总体分层

```text
┌──────────────────────────────────────────────────────────────┐
│ CircuitSim.App (WPF)                                         │
│  MainWindow：菜单/分类/搜索/待选区/仿真设置/探针窗口管理       │
│  SchematicView：缩放平移、网格、绘制、铅笔布线、探针、预览       │
│  ProbeWindow / WaveformChart：可拖动探针数值/曲线窗口          │
│  Services                                                     │
│   ComponentGeometry       多引脚引脚/碰撞体积/标签布局           │
│   SchematicGeometry       折线几何、规范化、共线/自重合检查      │
│   WiringSupport           导线臂计数、目标分析、跳线、顶点辅助    │
│   ComponentLibrary        分类、型号、搜索、模型参数              │
│   ComponentFavorites      待选区 JSON 持久化                     │
│   ConnectionPointAnalyzer 几何节点分析（探针检查/遗留兼容）       │
│   CircuitRouter            90° 网格 A* 路由                      │
│   SchematicLayoutEngine    移动/旋转/放置 + 导线重算             │
│   SchematicEditService     删除元件/导线及探针清理                │
│   NetlistBuilder           端点语义连通/探针测量源/探针映射      │
│   SchematicFileService     Version 3 存取、规范化与旧版读取辅助    │
│   DocumentHistory          旧整文档快照类（当前无 UI 入口）       │
└──────────────────────────┬───────────────────────────────────┘
                           │ CircuitNetlist（含 0V 探针源）
┌──────────────────────────▼───────────────────────────────────┐
│ CircuitSim.Core（无 WPF 依赖）                               │
│  CircuitSolver：线性 MNA + 牛顿迭代非线性器件 + NE555 宏模型   │
│  DenseLinearSolver：部分主元高斯消元                          │
└──────────────────────────────────────────────────────────────┘
```

- 没有 Diode/Led/Npn/Pnp/Nmos/Pmos 的电路使用一次线性求解；含非线性器件的电路使用牛顿迭代。NE555 是状态相关的线性宏模型，不参与牛顿迭代。
- App 层负责交互、几何、探针窗口和文档；Core 只认识网表元件和节点（电气节点，不是已经取消的“导线连接点”实体）。

## 2. 核心求解（Core）

### 2.1 元件与电气节点

`CircuitElement` 支持最多 8 个端子：

| 类型 | 端子顺序 | 说明 |
|---|---|---|
| R、C、L、V、I、Switch | A,B | 线性/开关元件 |
| Diode/Led | 阳极、阴极 | Shockley 模型 |
| Npn/Pnp | C、B、E | Ebers-Moll |
| Nmos/Pmos | D、G、S | 平方律 Level 1 |
| Ne555 | GND,TRIG,OUT,RESET,CTRL,THRES,DISCH,VCC | 行为宏模型 |

`CircuitElement` 携带型号 `Model` 与模型参数；App 的元件库在构建网表时写入。求解器的节点来自有效端子，和 App 画布上的端点连通分析是两层概念。

### 2.2 非线性器件

- 二极管/LED：`i = Is*(exp(v/(N*Vt))-1)`，`Vt=0.025851999`；指数参数在 40 以上采用线性延伸、在 -80 以下置零，防止溢出。每次牛顿迭代计算电导和等效电流源，使用 Norton 伴随模型。
- BJT：Ebers-Moll 正/反向二极管电流与 αF/αR 关系；对 C/B/E 三个端子做一阶线性化，按 3×3 Jacobian 直接 stamp。
- MOSFET：NMOS/PMOS 平方律模型，支持截止、线性、饱和和沟道长度调制；D/S 对称，对 D/G/S 端子一阶线性化。
- 牛顿迭代：`SolveSystemWithNewton` 从初始猜测（直流为零向量，瞬态为上一步解）反复“线性化 → 求解 → 比较节点电压/支路电流”，最多 100 次；无线性电路时退化为单次求解。端子和 555 端子带 gmin 泄漏以改善矩阵条件。
- 连通性检查：非线性元件与 555 端子按到地 gmin 处理；线性器件维持原规则。

### 2.3 NE555 宏模型

`ElementType.Ne555` 是 8 端子状态相关线性模型：

- 内部基准：从 VCC 到 CTRL 为 5 kΩ、CTRL 到 GND 为 10 kΩ，等效 CTRL=2/3 VCC；下限触发阈值为 CTRL/2。
- RESET 内部上拉；TRIG/THRES 输入高阻并带 gmin。
- 状态 `isSet` 由求解器数组保存，每个瞬态步前用上一步解更新：RESET < 0.7 V 复位；THRES > CTRL 复位；TRIG < CTRL/2 置位；否则保持。
- 输出级：置位时 OUT 通过 20 Ω 接 VCC，否则通过 20 Ω 接 GND；复位时放电管通过 20 Ω 接 GND。
- 一般仿真初始为复位；瞬态驱动实际振荡/单稳态行为。不是内部晶体管级网表。

### 2.4 瞬态分析

保持后向欧拉/梯形伴随模型、直流工作点或初始值初始化、尾步修复和 500k 时间点上限；每步对非线性电路做牛顿迭代。电容电压/电流、电感电压/电流、555 状态在 UI 线程之外的计算线程中维护。

## 3. 原理图数据模型（Version 3）

```csharp
class SchematicComponent { Id, Name, Type, Model, Value, InitialValue, IsClosed, X, Y, Rotation }
class WirePoint { X, Y }
class SchematicWire { Id, List<WirePoint> Points }
enum ConnectionPointKind { Manual, Port }              // 遗留类型
class SchematicConnectionPoint { Id, X, Y, Kind }      // 遗留字段，当前 UI 不创建
enum ProbeKind { Voltage, Current }
class SchematicProbe { Id, Kind, X, Y, WireId?, DirectionX, DirectionY }
class SchematicDocument {
    Version = 3,
    List<SchematicComponent> Components,
    List<SchematicWire> Wires,
    List<SchematicConnectionPoint> ConnectionPoints,  // 旧文件兼容字段
    List<SchematicProbe> Probes
}
```

- 当前导线用 `Points` 的显式网格折线表达；连接点和分支不存为独立对象。T 接点由导线端点落在另一根导线上形成，分支/臂数由 `WiringSupport` 按几何实时计算。
- 活动布线期间可能存在用于 Ctrl 零长度折叠的重复锚点；`Normalize` 在提交/渲染、保存等边界清理重复点与共线点。
- 历史 `ConnectionPoints` 列表保留在模型和文件语义中，但新文档通常为空；当前 UI 不再创建、显示或提供其编辑入口。`ConnectionPointAnalyzer` 仍用于电流探针节点检查和布局中的锚点分析。

## 4. 几何、元件库与画布

### 4.1 ComponentGeometry 与 SchematicGeometry

- 引脚布局：普通二端 `(-40,0)`、`(40,0)`；接地 `(0,0)`；三端 C/D `(40,-20)`、B/G `(-40,0)`、E/S `(40,20)`；NE555 左侧 1–4（GND,TRIG,OUT,RESET）、右侧 5–8（CTRL,THRES,DISCH,VCC）。
- 本体碰撞矩形、名称/数值/节点编号标签布局按类型/旋转计算；标签起点保持 10 px 网格；所有旋转下引脚不能落入自身碰撞体积。
- `ComponentLibrary` 是唯一元件目录：分类、显示名、型号、名称前缀、搜索关键词、默认值与模型参数；`ComponentFavorites` 用 `%APPDATA%\CircuitSim\favorites.json` 保存待选区。
- `SchematicGeometry` 提供正交/共线/点在线段上、重合、规范化、间距和折线辅助；`WiringSupport` 增加：分支臂计数/是否满 4、普通跨越判定、目标点分析、导线/导线共线重叠、确保顶点、半圆跳线位置等。

### 4.2 无限画布、缩放与命中

- `_viewCenter`（世界）与 `_zoom`（0.25–4.0）；`screen = (world - viewCenter)*zoom + viewport/2`，反向 `ScreenToWorld` 用于所有鼠标交互。
- 渲染时用 `MatrixTransform` 统一平移/缩放世界内容；网格在屏幕空间自适应绘制，低缩放隐藏细网格。
- 中键平移只改视图中心，不改文档；`Home`/回中回到 `(500,250)`。
- 命中阈值以屏幕像素定义，再除以 `_zoom` 转世界阈值。画布暴露 UI Automation Pane peer，UI 冒烟测试通过 `AutomationId` 定位。
- 布线、放置、拖动预览在缩放/平移时用当前鼠标世界点刷新；布线时重置采样基准，避免把视图变换误判为鼠标位移。

### 4.3 应用图标与窗口资产

- `Assets/circuit-sim.ico` 为 16/24/32/48/64/128/256 px 多尺寸图标；`CircuitSim.App.csproj` 同时设为 `ApplicationIcon` 与 WPF `Resource`，`ProbeWindow` 复制主窗口图标。
- 图标母版由 `scripts/generate-icon.py` 生成；运行时不需要 Python 或图标源文件。
- `docs/images/` 保留旧版截图；README 已注明界面截图来自较早版本，旧图中的“连接点”按钮不再存在。

## 5. 无节点布线实现

### 5.1 状态机与几何路径

`SchematicView` 当前的用户状态（互斥/嵌套）：

```text
正常（选择/拖动/右键）
布线中（_isWiring）
电压/电流探针工具（_probeTool）
元件放置预览（_placementTemplate）
旋转预览（_rotationPreviewActive）
拖动（_dragging）
```

不再有 `_nodeToolActive` 用户入口。活动导线由 `_wirePoints`（起点、拐点、当前头部）、`_wiringStartPoint`、`_wiringStartIsPin`、`_wiringStartWireIds` 和 `_wiringSnappedTarget` 等字段描述；在完成前不属于 `_document.Wires`。

- 起点：端口或已有导线任意位置（满 4 臂、普通跨越点除外）。
- 移动：`UpdateWirePreviewFromPointerAt` 先做输入死区/速度采样，再用 `ResolveStabilizedWiringTarget` 计算带迟滞的网格目标，最后按优先级进入 Ctrl、L 形或普通逐格逻辑。
- 普通逐格：`UpdateWiringNormally` 循环调用 `ChooseStepDirection`/`TryApplyNormalStep`；每次最多走一个 10 px 网格；反向时按擦除阈值切换橡皮擦；自交/重合/碰撞步进由验证函数拒绝并把当前段标黄。
- 结束：`HandleWiringClick` 经 `TryGetFinishingTarget` 校验后调用 `CommitWiring`；只有端口或另一根已有导线的目标才合法。提交时对起点/终点宿主插顶点，再追加新导线。
- 取消：`CancelWiring` 清空活动路径与所有布线状态，不写入文档。

### 5.2 L 形斜向模式

字段：`_lShapeActive`、`_lShapePrefix`（锚点及更早路径）、`_lShapeDirection`（基准方向）。

`TryUpdateDiagonalLShape`：

1. 若尚未激活，以当前最后线段方向为基准；第一笔没有方向时用鼠标位移的主轴。要求有正向位移（与基准方向的点积为正）且目标在基准方向和垂直方向都有分量、沿基准方向确实向前延伸。
2. 锚点为进入前的最后拐点（或起点）；计算目标在基准方向上的投影 `baseEnd = anchor + direction * forward`，候选路径为“前缀 + baseEnd + 目标（如不同）”。
3. 候选须通过 `IsDiagonalLShapeCandidateAllowed`：不触碰碰撞、不与已有导线共线重合、不与前缀自身共线重合；普通垂直跨越允许。
4. 激活后每次鼠标事件重建尾部：基准线段继续延伸/收缩，垂直连接线跟着目标更新；鼠标穿过基准线时连接线可翻转。运动方向相对基准方向超过 90°、或目标投影回到锚点之前时退出，把当前几何交回普通逐格/擦除逻辑。
5. L 模式的候选路径保持网格对齐，仍由 `SynchronizeWiringGestureTracking` 更新擦除/方向跟踪。

### 5.3 Ctrl 与零长度锚点

`UpdateWiringWithControl`/`TryShiftLastCornerWithControl` 只操作最后两个段：

- 当前段轴向：延长/缩短；反向仍走擦除。横向：移动最后拐点 `C`，上一段长度变化，当前段方向不变（不产生新拐点）。
- 上一段 `BC` 允许缩到零：`C` 与 `B` 重合，`_ctrlCollapsedPreviousDirection` 记录折叠前方向；当前段与 `AB` 共线并可重叠；之后任何方向移动都从同一 `B` 锚点生长/缩回。
- `ValidateCtrlShift` 检查新增/改动段与碰撞区、已有导线的共线重叠，以及除允许的 `AB/CD` 共线情况外的自身重合。
- 只有当前段被擦回锚点时清掉重复点；提交/渲染时 `Normalize` 去重。

### 5.4 输入防抖与速度矢量

阈值常量集中在 `SchematicView` 顶部（屏幕像素/毫秒，再按 `_zoom` 换算并限幅）：

- 指针死区 `WiringPointerDeadbandPixels = 2`，累计位移相对上次已接受采样。
- 目标迟滞 `WiringSnapHysteresisPixels = 2.5`（`_wiringSnappedTarget` 锁存）；轴切换迟滞 `WiringAxisSwitchHysteresisPixels = 4`。
- 擦除回退 `WiringEraserBacktrackPixels = 4`，用 `_wiringForwardExtreme`、`_wiringForwardDirection`、`_wiringErasing` 追踪。
- 速度：`WiringVelocityMinPixelsPerMs = 0.04`、`...AngleToleranceDegrees = 15`、`...MinMagnitudeRatio = 0.6`、`...MaxMagnitudeRatio = 1.6`、`...ResetGapMs = 220`、`...Smoothing = 0.4`；`UpdateWiringVelocity` 计算屏幕速度矢量并维护 `_wiringLockedVelocity`/`_wiringVelocityAxis`。在 L 模式未接管时，稳定速度的主轴用于双轴步进选择；停顿、显著方向/大小变化或低于速度下限时释放/更新。
- `UpdateWirePreviewFromPointerAt` 是确定性测试入口（可传时间戳）；`OnMouseMove` 使用 `Environment.TickCount64` 包装。

### 5.5 跳线、碰撞与自动绕行

- `WiringSupport` 计算内部交叉和半圆跳线；绘制顺序让较晚导线/较新线段展示跳线。T 型端点接入不画跳线。
- 鼠标进入碰撞区：`_collisionSnapshot ??= ...` 保存首次快照并恢复，`_collisionAwaitingRoute = true`、`_wiringInvalid = true`；离开后用 `FindCollisionRoute` 调用 `CircuitRouter`。有路径时恢复快照并把路线追加；无路径时保持暂停并在后续鼠标移动继续重试。
- `CircuitRouter` 的目标：活动布线绕行 `ShortestThenCrossings`（长度优先，交叉次数其次）；布局重布 `FewerCrossingsThenShortest`（交叉次数优先，长度其次）。两者都以拐点数作最终平局项；`RouteCost` 为可比较的字典序代价，A* 启发式为曼哈顿距离。
- `RoutingContextBuilder.Build` 为每个网格单元记录穿过已有导线的权重 `CrossingWeights`；障碍包括元件碰撞体积、引脚、导线顶点/内部单元和已有导线边；普通相交的代价由权重累计，不能共线重叠。
- 鼠标在碰撞区外普通步进碰到碰撞/重合时，也冻结并把最后直线段标黄；必须移出/继续移动才能恢复。

## 6. 几何连通与探针网表（NetlistBuilder）

### 6.1 导线分段与端点语义

1. `NetlistBuilder.BuildWithNodeMap` 把每个导线按相邻路径点切成子段，建立并查集；同一根导线相邻且未被电流探针割开的子段沿路径连续合并。
2. 同一坐标的多个元件引脚合并；所有接地元件引脚合并到地参考 `"0"`。
3. **无节点连接只由原始导线端点形成**：
   - 端点落在元件引脚位置 → 与所有该位置引脚合并；
   - 端点落在某根导线的任意线段上，且该线段所属导线顺序 `WireOrder <= 端点导线顺序` → 与该子段节点合并；
   - 因此先画导线是宿主，后画导线端点接入即形成 T 连接；后画导线仅从更早导线端点/拐角上方直线越过、没有端点落入时，不导通；
   - 两根导线仅内部垂直相交、交叉处没有端点 → 不合并。
4. 旧手动连接点/端口标记不再作为合并依据；`ConnectionPoints` 仅保留给旧文件的兼容读取/探针及布局旧代码使用。
5. 普通跨越与自交不连通；同一端口坐标可以接多条导线，但 UI 在开始/结束时按 `WiringSupport` 限制最多 4 条臂。

### 6.2 元件映射

`ComponentVisualType + Model` 经 `ComponentLibrary` 映射到 Core 的 `ElementType` 与模型参数；多引脚元件按 `ComponentGeometry.PinCount` 和端子顺序写入网表。`PinNodes` 映射供引脚旁节点编号显示。

### 6.3 电流探针：串入 0 V 测量源

1. `NetlistBuilder` 先检查电流探针是否位于有效导线内部（`TryFindProbeCut`）；不能放在引脚/导线顶点/端点等几何节点，异常时抛出带说明的 `CircuitValidationException`。
2. 对含探针的导线，按原始路径点在探针位置把相应子段切分；每个探针记录左右两个子段节点。
3. 在探针位置加入 `VoltageSource`（0 V）测量元件，名 `__IPROBE_<ProbeId>`；用探针方向与导线路径方向的点积确定 NodeA/NodeB 顺序，使支路电流正方向与箭头一致。
4. 该 0 V 源支路电流就是探针电流；瞬态结果包含其时间序列。探针左右节点若最终仍短接为同一节点，则报错无法唯一测量。
5. `SchematicNetlist` 返回 `ProbeNodes`（电压探针 Id → 节点名）和 `ProbeCurrentElements`（电流探针 Id → 0 V 测量源名）。

### 6.4 电压探针

电压探针映射到所在导线子段的节点或引脚节点；位于导线内部时用 `WireId` 定位，放在引脚上时可为空。测量值是对地节点电压。

## 7. 布局维护、编辑与状态保留

- `SchematicLayoutEngine` 以克隆文档做移动/旋转/放置规划；受影响导线重算，保留可用的 T 锚点/端口，冲突时尝试重路由。重布线优先级与活动布线绕行不同：`FewerCrossingsThenShortest`。
- 新元件/元件类型通过 `ComponentGeometry`、`ComponentLibrary`、`NetlistBuilder` 自动接入；放置预览/旋转/拖动是状态机中的互斥活动操作。
- `SchematicEditService` 当前用户路径主要是删除元件/导线和探针清理；旧的手动连接点、断开端口方法仍可能存在，但工具栏/右键入口已移除。删除导线/元件会清理失效探针。
- `DocumentHistory` 及 `RecordUndo` 等历史代码仍保留在类中，但当前没有撤销菜单、工具栏或 `Ctrl+Z` 入口；不再作为用户功能。
- 所有活动放置/旋转/拖动/布线/探针模式都通过右键或 `Esc` 取消；布线取消不保留当前未完成导线。

## 8. 界面状态机与主窗口

`SchematicView` 的主状态：

```text
正常（选择/拖动/右键）
布线中（_isWiring）
电压/电流探针工具（_probeTool）
元件放置预览（_placementTemplate）
旋转预览（_rotationPreviewActive）
拖动（_dragging）
```

- `TryExitActiveOperationOnRightClick` 在活动操作中取消（当前布线直接整条取消、放置/旋转/拖动作废、探针模式退出），不弹菜单；正常状态才构造对象右键菜单。
- 布线输入流程：`UpdateWirePreviewFromPointerAt` → `UpdateWirePreview` → `ResolveStabilizedWiringTarget` →（Ctrl / L 形 / 普通步进）→ `SynchronizeWiringGestureTracking`。
- 探针工具：`SetProbeToolMode` 与放置/布线等互斥；左键放置电压/电流探针；`HitTestProbe` 优先中心命中再命中电流箭头；双击发出 `ProbeActivated`。
- 绘制顺序：导线/跳线 → 元件 → 标签 → 引脚 → 探针 → 布线预览/幽灵；不绘制节点圆点。绘制都在世界坐标变换下，网格在屏幕空间自适应。
- `MainWindow`：
  - 顶部菜单：文件/编辑/视图/仿真 + 8 个元件分类 + 待选区；编辑菜单无撤销项。
  - 工具栏：搜索框、电压探针、电流探针、旋转、回中、缩放比例；没有“连接点”工具按钮。
  - 仿真设置：一般/瞬态；瞬态必须至少一个有效探针；运行前退出当前工具/预览。
  - 右侧属性面板对新元件隐藏 Value 输入、显示类型/型号；值/初始值/开关面板沿用。
  - `ProbeWindow`：一般结果为数值窗口；瞬态结果为可调整大小的曲线窗口；文档修改/重新运行会关闭旧窗口。
- `ProbeWindow` 使用 `WaveformChart` 绘制 `ChartSeries`（时间/节点电压或元件电流）。

## 9. 仿真与探针结果流

1. 用户选择分析类型，设置步长/终止时间/方法/跳过直流工作点；瞬态要求至少一个有效探针。
2. `NetlistBuilder.BuildWithNodeMap(document)` 构造网表（含电流探针 0 V 源）并返回探针映射。
3. `CircuitSolver.Simulate` 在后台任务运行；`MainWindow` 保存 `_lastSimulation`、`_lastSchematicNetlist`。
4. 打开探针窗口时：无结果提示尚未运行；`OperatingPoint` 显示数值/单位；`Transient` 绘制节点电压/测量源电流数组。
5. 任意文档修改、增删探针、新建/打开会清空结果并关闭探针窗口；重新运行也会先关闭旧窗口。
6. 下方结果表/波形 Tab 已删除；`MainWindow` 不再有节点电压/电流列表视图。

## 10. 文件格式（Version 3）

- writer 保存 `Version=3`、`Components`（含 `Model`）、`Wires`（路径点）和 `Probes`；新文档的旧 `ConnectionPoints` 通常为空。
- 所有内置示例已迁移到 Version 3 无节点格式，使用显式网格路径点和端点 T 连接。
- 读取层保留 Version 1 引脚导线的 L 形路径点迁移、Version 2 路径点/探针空缺补齐等旧代码，但旧文件的节点几何与当前无节点交互不再保证兼容；旧 `ConnectionPoints` 不参与当前 UI 和当前电气连通。
- 探针属性：`Kind`、`X`、`Y`、`WireId`、`DirectionX/Y`。
- 保存时清除旧版导线的 `ComponentA/PinA/ComponentB/PinB` 字段；数据模型中的旧连接点字段为兼容读取保留。

## 11. 测试策略与验证

- **Core 29 项**：线性/数值/瞬态/验证 22 项，以及 7 项非线性器件（二极管/LED、BJT、NMOS/PMOS、NE555 振荡）。
- **App 112 项**：
  - 几何/网格/标签、全部旋转引脚不落自身碰撞；
  - 无节点铅笔布线：起点/终点、T 接入、普通跨越/跳线、四分支上限、反向擦除、Ctrl 拐点/零长度锚点；
  - 稳定跟随：输入过滤、目标/轴/擦除迟滞、速度矢量锁定与释放；
  - 斜向 L 形模式、90° 退出与首笔主轴；
  - 结束自动简化（13 点阶梯 → 3 点 L 形）与合法性校验；
  - 碰撞冻结/快照/绕行、路由代价目标与布局重布；
  - 探针网表、元件库/收藏、文件、示例加载、右键取消等。
- **UI 自动化**（`scripts/ui-smoke-test.ps1`，6 个场景）：一般仿真、示例电路、一般仿真探针数值、瞬态探针曲线、瞬态无探针阻止、滚轮缩放。
- 当前开发环境 `dotnet test` 的 testhost 受 Windows 沙箱/临时目录限制时，使用临时反射运行器并设置工作区 `TEMP/TMP`；临时 runner、日志和 `bin/obj` 不提交。UI 自动化通过 `AutomationId`（`Schematic` 画布 peer）计算世界→屏幕坐标并发送真实鼠标事件。

## 12. 扩展指南

新增元件/IC：

1. **Core**：在 `ElementType`/`CircuitElement` 增加类型或端子数量；在 `ValidateCircuit`、`EnsureConnectivity`、`BuildSystem`、`BuildOperatingPoint` 实现模型/迭代；需要状态时加到 `TransientState` 或求解器状态数组。
2. **App 模型**：`ComponentVisualType`（如需新符号）、`SchematicComponent.Model`、Version 3 兼容、旧文件映射。
3. **几何**：`ComponentGeometry.PinCount/GetPinLocal/GetBodyLocalRect/GetLabels`、`SchematicView.DrawSymbol`；确保所有旋转引脚不落入碰撞、标签起点网格对齐。
4. **元件库**：`ComponentLibrary.BuildCatalog` 中加入带分类/关键词/模型参数的条目。
5. **网表**：`ComponentLibrary.GetElementType/ApplyModel`；`NetlistBuilder` 按端子顺序生成 `CircuitElement`。
6. **测试与文档**：按模型解析解/工作点/瞬态、几何/引脚/碰撞、搜索/收藏、UI 冒烟与文档更新。

扩展布线交互时：

1. 修改 `SchematicView` 顶部阈值与 `ResolveStabilizedWiringTarget`/`UpdateWirePreviewFromPointerAt`，先保持确定性测试入口可注入时间戳。
2. 新的目标几何进入 `WiringSupport`；不能只在渲染层“看起来断开/连上”。
3. 提交时简化逻辑在 `CommitWiring → SimplifyCompletedWirePath`；必须保持端点不变并复用碰撞/重合校验。
4. 同步更新 `docs/INTERACTION_SPEC.md`、`README.md`、本文件和 `PencilWiringTests`，重新跑 App/Core 测试与 UI 冒烟。

## 13. 已知限制（架构层面）

- 仅有第一批量产器件的简化模型；非线性迭代不保证所有强反馈电路收敛。
- 元件库是静态本地列表；无运行时在线检索/下载/模型版本管理。
- 当前无全局撤销/重做；`DocumentHistory` 仅作为未接入入口的历史代码存在。
- 自动简化只在合法的直线/L 形候选中生效，障碍物阻挡的锯齿会保留。
- 普通跨越不导通、无节点的四向交点在 90° 正交条件下不能接入第 5 条臂；四分支上限按 `WiringSupport` 几何臂数计算。
- 旧文件中的显式连接点/端口实体不再有交互入口；不保证旧版节点交互语义的文件兼容性。
