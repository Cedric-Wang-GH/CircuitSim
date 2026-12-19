# 架构设计（v0.4.1）

## 1. 总体分层

```text
┌─────────────────────────────────────────────────────────────┐
│ CircuitSim.App (WPF)                                        │
│  MainWindow：菜单/分类/搜索/待选区/仿真设置/探针窗口管理     │
│  SchematicView：缩放平移、网格、绘制、布线、探针、预览、右键 │
│  ProbeWindow / WaveformChart：可拖动探针数值/曲线窗口        │
│  Services                                                    │
│   ComponentGeometry      多引脚引脚/碰撞体积/标签布局        │
│   SchematicGeometry      折线几何、拆分、回退、共线保护      │
│   ComponentLibrary       分类、型号、搜索、模型参数          │
│   ComponentFavorites     待选区 JSON 持久化                   │
│   ConnectionPointAnalyzer 分支数/圆点/右键动作               │
│   CircuitRouter          90° 网格 A* 路由                    │
│   SchematicLayoutEngine  移动/旋转/放置 + 导线重算           │
│   SchematicEditService   删除/断开/探针清理                  │
│   NetlistBuilder         几何连通/探针测量源/探针映射        │
│   SchematicFileService   Version 3 存取与旧版迁移            │
│   DocumentHistory        整文档快照撤销栈                    │
└──────────────────────────┬──────────────────────────────────┘
                           │ CircuitNetlist（含 0V 探针源）
┌──────────────────────────▼──────────────────────────────────┐
│ CircuitSim.Core（无 WPF 依赖）                              │
│  CircuitSolver：线性 MNA + 牛顿迭代非线性器件 + NE555 宏模型 │
│  DenseLinearSolver：部分主元高斯消元                         │
└─────────────────────────────────────────────────────────────┘
```

- 线性电路（没有 Diode/Led/Npn/Pnp/Nmos/Pmos）走原有的一次线性求解路径。
- 含有非线性器件的电路使用牛顿迭代；NE555 是状态相关的线性宏模型，不参与牛顿迭代。
- App 层负责元件库、画布、探针窗口；Core 只认识网表元件和节点。

## 2. 核心求解（Core）

### 2.1 元件与节点

`CircuitElement` 支持最多 8 个端子：

| 类型 | 端子顺序 | 说明 |
|---|---|---|
| R、C、L、V、I、Switch | A,B | 沿用原有结构 |
| Diode/Led | 阳极、阴极 | Shockley 模型 |
| Npn/Pnp | C、B、E | Ebers-Moll |
| Nmos/Pmos | D、G、S | 平方律 Level 1 |
| Ne555 | GND,TRIG,OUT,RESET,CTRL,THRES,DISCH,VCC | 行为宏模型 |

`CircuitElement` 还携带型号 `Model` 和模型参数（饱和电流、理想因子、β、阈值电压、跨导、沟道长度调制），由 App 的元件库在构建网表时写入。`Context` 从所有有效端子收集非地节点。

### 2.2 非线性器件

- 二极管/LED：`i = Is*(exp(v/(N*Vt))-1)`；`Vt=0.025851999`；指数参数在 40 以上采用线性延伸、在 -80 以下置零，防止溢出。每次牛顿迭代计算电导和等效电流源，使用 Norton 伴随模型。
- BJT：采用 Ebers-Moll 正/反向二极管电流与 αF/αR 电流关系；对 C/B/E 三个端子电流做一阶线性化，按 3×3 端子 Jacobian 直接 stamp。NPN 与 PNP 通过结电压/电流符号与系数转换统一处理。
- MOSFET：NMOS/PMOS 平方律模型，支持截止、线性、饱和、沟道长度调制；D/S 可对称互换；对 D/G/S 端子做一阶线性化。
- 牛顿迭代：`SolveSystemWithNewton` 从初始猜测（直流为零向量，瞬态为上一步解）反复“线性化 → 求解 → 比较节点电压/支路电流”，最多 100 次；不含非线性器件时退化为单次求解。器件端子和 555 端子带 gmin 对地泄漏以改善矩阵条件。
- 连通性检查：非线性元件与 555 的端子按到地 gmin 处理；线性器件维持原规则。

### 2.3 NE555 宏模型

`ElementType.Ne555` 是 8 端子状态相关的线性模型：

- 内部基准：从 VCC 到 CTRL 为 5 kΩ，从 CTRL 到 GND 为 10 kΩ，等效 CTRL=2/3 VCC；下限触发阈值为 CTRL/2（约 1/3 VCC）。
- RESET 内部上拉；TRIG/THRES 输入高阻并带 gmin。
- 状态 `isSet` 由求解器数组保存；每个瞬态步开始前用上一步解更新：
  - RESET 相对 GND < 0.7 V → 复位；
  - THRES 相对 GND > CTRL 相对 GND → 复位；
  - TRIG 相对 GND < (CTRL 相对 GND)/2 → 置位；
  - 否则保持。
- 输出级：置位时 OUT 通过 20 Ω 接 VCC，否则通过 20 Ω 接 GND；放电管在复位状态通过 20 Ω 接 GND。
- 一般仿真（直流工作点）下初始状态为复位；瞬态分析驱动实际振荡/单稳态行为。该模型为行为宏模型，不是内部晶体管级网表。

### 2.4 瞬态分析

保持原有的后向欧拉/梯形伴随模型、直流工作点或初始值初始化、尾步修复和 500k 时间点上限；每个时间步对非线性电路做牛顿迭代。步进状态（电容电压/电流、电感电压/电流、555 状态）在 UI 线程之外的计算线程中维护。

## 3. 原理图数据模型（Version 3）

```csharp
class SchematicComponent { Id, Name, Type, Model, Value, InitialValue, IsClosed, X, Y, Rotation }
class WirePoint { X, Y }
class SchematicWire { Id, List<WirePoint> Points }
enum ConnectionPointKind { Manual, Port }
class SchematicConnectionPoint { Id, X, Y, Kind }
enum ProbeKind { Voltage, Current }
class SchematicProbe { Id, Kind, X, Y, WireId?, DirectionX, DirectionY }
class SchematicDocument {
    Version = 3,
    List<SchematicComponent> Components,
    List<SchematicWire> Wires,
    List<SchematicConnectionPoint> ConnectionPoints,
    List<SchematicProbe> Probes
}
```

- 智能布线的自动节点通过**在导线 Points 中插入顶点**实现，不创建手动连接点实体；因此 `ConnectionPointAnalyzer` 与 `NetlistBuilder` 使用原始路径点，不能压缩这些共线顶点。
- `SchematicProbe` 保存位置、类型、所属导线及电流参考方向；电流探针必须位于导线中段。

## 4. 几何、元件库与画布

### 4.1 ComponentGeometry

- 引脚布局：
  - 普通二端：`(-40,0)`、`(40,0)`；接地 1 引脚在 `(0,0)`；
  - 三端（BJT/MOSFET）：C/D `(40,-20)`、B/G `(-40,0)`、E/S `(40,20)`；
  - NE555：左侧 1–4（GND,TRIG,OUT,RESET）、右侧 5–8（CTRL,THRES,DISCH,VCC）。
- 本体碰撞矩形、名称/数值/节点标签布局与原始画布类型一致；新元件按类型提供本体矩形和标签位置；旋转下检查引脚不落入自身碰撞体积。
- 引脚标签（节点编号）加到碰撞标签集合；标签起点保持 10 px 网格。
- `ComponentLibrary` 是唯一的元件目录：分类、显示名、型号、名称前缀、搜索关键词、默认值与模型参数；`ComponentFavorites` 使用 `%APPDATA%\CircuitSim\favorites.json` 保存待选区。

### 4.2 无限画布、缩放与命中

- `_viewCenter` 为视口中心（世界坐标），`_zoom` 为缩放（0.25–4.0）。
- `screen = (world - viewCenter)*zoom + viewport/2`，反向 `ScreenToWorld` 用于所有鼠标交互；渲染时用 `MatrixTransform` 统一平移/缩放世界内容，网格在屏幕空间自适应绘制。
- 标题栏/工具栏/视图菜单提供缩放与回中；中键平移只改变 `_viewCenter`，不改文档。
- 命中阈值（节点/导线/交叉/探针）以屏幕像素定义，再除以 `_zoom` 转为世界阈值；低缩放时隐藏细网格。
- 画布暴露一个简单 UI Automation Pane peer（`SchematicViewAutomationPeer`），用于可访问性和 UI 自动化定位。

### 4.3 应用图标与窗口资产

- `src/CircuitSim.App/Assets/circuit-sim.ico` 是多尺寸 Windows 图标（16/24/32/48/64/128/256 px）。`CircuitSim.App.csproj` 同时把它设为 `ApplicationIcon`（EXE/任务栏图标）并作为 WPF `Resource`；`MainWindow.xaml` 通过 `Icon="Assets/circuit-sim.ico"` 绑定，`ProbeWindow` 在构造时复制主窗口的 `Icon`。
- 图标母版由 `scripts/generate-icon.py` 用 Pillow/numpy 生成（1024 px 母版 → LANCZOS 降采样），设计为深蓝圆角底 + 青色 C 形电路走线与焊盘 + 琥珀色信号波形。生成脚本只用于开发期；运行时不需要 Python 或图标源文件。
- README 预览为 `docs/images/icon.png`（512 px）；其余 README 图片（主界面、探针瞬态曲线）也在 `docs/images/`，随文档一起分发。

## 5. 几何连通与探针网表（NetlistBuilder）

### 5.1 端子/导线连通

- 每个元件引脚、每个**导线子段**、接地标记作为并查集节点。
- 导线被拆成相邻顶点之间的子段；坐标相同的非割点子段端点、引脚互相合并；共享顶点的不同导线合并；手动连接点/端口处，经过该点的所有子段/引脚合并；没有连接点的交叉不合并。
- 引脚节点按元件/引脚顺序命名，地节点命名为 `"0"`；`PinNodes` 映射供引脚旁节点编号。
- 组件映射：ComponentVisualType + Model → ElementType + 模型参数；多引脚元件写入对应端子节点。

### 5.2 电流探针：串入 0V 测量源

1. `NetlistBuilder` 先分析无节点电流探针（必须位于导线内部、不能在节点上）。
2. 对每根含电流探针的导线，按原始路径点在探针位置切分为子段；每个电流探针记录左右两个子段节点。
3. 在探针位置添加一个 `VoltageSource`、值 0 V 的测量元件；元件名 `__IPROBE_<ProbeId>`。按探针方向与导线路径方向的点积决定 NodeA/NodeB 顺序，使元件电流正方向与箭头一致。
4. 该 0 V 源的支路电流就是该导线（支路）电流；瞬态结果自然包含其电流序列。拆分后的左右节点允许因其它支路形成并行路径（若两端最终仍是同一节点则报错，无法唯一测量）。
5. `SchematicNetlist` 返回：
   - `ProbeNodes`：电压探针 Id → 节点名；
   - `ProbeCurrentElements`：电流探针 Id → 0 V 测量源元件名。

### 5.3 电压探针

电压探针映射到所在导线子段的节点（或引脚节点）；测量值为对地节点电压。位于导线内部时使用 `WireId` 定位，放在引脚上时 `WireId` 可为空。

## 6. 路由器（CircuitRouter）

- 10 px 网格 A*；阻挡单元为元件碰撞矩形（含 4px 间距）、引脚、连接点、其他导线顶点；导线内部单元仅可直穿；已有导线边禁止共线。
- 路由范围由 `SchematicLayoutEngine.ComputePlanningBounds` 动态计算（内容+连接点+视口+额外点），支持负世界坐标；不是画布边界。
- 自由目标必须不在阻挡/交叉单元；点击导线结束使用 `allowEndOnCrossing: true`，由智能布线逻辑处理单导线插点和交叉回退。
- 交叉点回退：`TryResolveWireConnectionTarget` 检测无节点交叉（经过该点内部的导线 ≥2 根），在相邻 10px 网格点中按距离尝试可路由点；交叉点本身由 `CommitWiring` 插入到所有经过它的导线，新线接到相邻 T 节点，记录一次撤销。

## 7. 布局维护、编辑与撤销

- `SchematicLayoutEngine` 仍以克隆文档做移动/旋转/放置规划；受影响导线重算，锚点保留；重路由时用 `NormalizePreserving` 保留分支/锚点共线顶点。
- 新元件/元件类型通过 `ComponentGeometry.PinCount/GetPinWorld` 和 `NetlistBuilder` 自动支持。
- `SchematicEditService` 删除元件/导线/手动连接点、断开：断开会把每条臂回退 10px 并生成 Port；断开重排后清理孤立连接点和失效探针；删除元件/导线时清理 `WireId` 或位置失效的探针。
- `DocumentHistory` 保存克隆快照；布线中 `Ctrl+Z` 使用局部 chunk 栈；智能布线的“目标导线插点 + 新导线”只记录一次快照。

## 8. 界面状态机与主窗口

`SchematicView` 状态（互斥/嵌套）：

```text
正常（选择/拖动/右键）
布线中（_isWiring）
连接点工具（_nodeToolActive）
电压/电流探针工具（_probeTool）
元件放置预览（_placementTemplate）
旋转预览（_rotationPreviewActive）
拖动（_dragging）
```

- `TryExitActiveOperationOnRightClick` 在活动操作中立即退出（布线保留固定段、放置/旋转/拖动作废、探针模式退出），不弹菜单；正常状态才构造对象右键菜单。
- 输入坐标统一经 `ScreenToWorld`；滚轮改缩放（25–400%，光标锚点）；中键平移；`Home`/回中归位。指针事件失效时预览会收拢到最近合法点。
- 探针工具：`SetProbeToolMode` 与连接点、放置、布线等互斥；左键放置探针；`HandleProbeClick` 创建电压/电流探针；`HitTestProbe` 优先中心命中再命中电流箭头；双击发出 `ProbeActivated`。
- 绘制：导线 → 元件 → 标签 → 引脚 → 节点圆点 → 探针 → 布线预览/幽灵（都在世界坐标变换下）；网格在屏幕空间自适应。
- `MainWindow`：
  - 顶部菜单栏：文件/编辑/视图/仿真 + 8 个元件分类（动态从 `ComponentLibrary` 填充）+ 待选区（使用持久化收藏）。
  - 工具栏：搜索框（即时过滤/Enter 放置/☆★收藏/弹出结果）、连接点/电压探针/电流探针切换、旋转、回中、缩放比例。
  - 仿真设置：`一般仿真` / `瞬态仿真`；瞬态必须至少一个有效探针；运行前 `HandleEscape` 退出当前工具/预览。
  - 右侧属性面板对新元件隐藏 Value 输入，显示类型/型号；值/初始值/开关面板沿用。
  - 探针窗口 `ProbeWindow`：一般结果为数值窗口（自动宽高、不可调整）；瞬态结果为曲线窗口（可调整大小）；标准标题栏可拖动。窗口随文档修改/重新运行关闭。
- `ProbeWindow` 使用 `WaveformChart` 绘制 `ChartSeries`（时间/节点电压或元件电流）。

## 9. 仿真与探针结果流

1. 用户选择分析类型，设置步长/终止时间/方法/跳过直流工作点；瞬态要求至少一个有效探针。
2. `NetlistBuilder.BuildWithNodeMap(document)` 构造网表（含电流探针 0V 源）并返回探针映射。
3. `CircuitSolver.Simulate` 在后台任务运行；`MainWindow` 保存 `_lastSimulation`、`_lastSchematicNetlist`。
4. 打开探针窗口时：
   - 无结果 → 提示“尚未运行仿真”；
   - `OperatingPoint` → 数值/单位；
   - `Transient` → 节点电压/测量源电流数组绘制曲线。
5. 任意文档修改/增删探针/撤销/新建/打开会清空结果并关闭探针窗口；重新运行也会先关闭旧窗口。
6. 下方结果表/波形 Tab 已删除；`MainWindow` 不再有节点电压/电流列表视图。

## 10. 文件格式（Version 3）

- 读取 Version 1：把 `ComponentA/PinA/ComponentB/PinB` 导线转为网格对齐的 L 形 Points。
- 读取 Version 2：直接读取 Points/ConnectionPoints；`Probes` 为空，`Model` 为空。
- Version 3：新增 `Probes` 与每个元件的 `Model` 字段；保存时 `Version=3`，清除旧字段。
- 探针属性：`Kind`、`X`、`Y`、`WireId`、`DirectionX/Y`。

## 11. 测试策略（v0.4）

- **Core 29 项**：
  - 原有 22 项线性/数值/瞬态/验证；
  - 7 项非线性：二极管/LED 正向压降与 KCL；NPN/PNP 放大区与方向；NMOS 截止/导通、PMOS 导通；NE555 无稳态 RC 振荡与输出/电容阈值。
- **App 101 项**：
  - 几何/网格/标签：7 种旧元件 + 7 种新元件的本体矩形/标签起点网格、全部旋转引脚不落自身碰撞；
  - 连通性/编辑：交叉节点、4 分支断开、自动 T 节点断开、删除共享点、节点工具、引脚保护；
  - 路由/布局：避障、交叉/共线、负坐标、移动重算、旧边界外移动、T 节点保留；
  - 探针网表：电压节点映射、电流方向与反转、节点处拒绝；
  - 元件库：搜索（型号/分类/关键词）、NE555/NMOS/PMOS 存在、收藏持久化、型号参数进入网表；
  - 文件 Version 3/旧版迁移；
  - 画布 STA：缩放映射、智能布线（单导线/交叉/4 分支/旁侧）、探针放置、右键退出（放置/布线/旋转/探针）、布线中撤销、连接点工具、旋转/幽灵预览、平移/回中；
  - 示例加载（含 probe-demo）。
- **UI 自动化**（`scripts/ui-smoke-test.ps1`，6 个场景）：一般仿真（无结果表）、连接点示例、一般仿真探针数值窗口（5V/0A）、瞬态探针曲线窗口、瞬态无探针阻止并提示、滚轮缩放。
- 当前开发环境 `dotnet test` testhost 受限、`%TEMP%` 不可写，因此验证使用临时反射运行器与工作区 `TMP/TEMP`；不提交临时文件。UI 自动化通过 `AutomationId`（`Schematic` 画布 peer）计算世界→屏幕坐标并发送真实鼠标事件。

## 12. 扩展指南

新增元件/IC：

1. **Core**：在 `ElementType`/`CircuitElement` 增加类型或端子数量；在 `ValidateCircuit`、`EnsureConnectivity`、`BuildSystem`、`BuildOperatingPoint` 实现模型与迭代；若需要状态（如定时器）加到 `TransientState` 或求解器状态数组。
2. **App 模型**：`ComponentVisualType`（如需新符号）、`SchematicComponent.Model`、文件 Version 3 兼容、旧文件映射。
3. **几何**：`ComponentGeometry.PinCount/GetPinLocal/GetBodyLocalRect/GetLabels`、`SchematicView.DrawSymbol`；确保所有旋转引脚不落入碰撞、标签起点网格对齐。
4. **元件库**：`ComponentLibrary.BuildCatalog` 中加带分类/关键词/模型参数的条目。
5. **网表**：`ComponentLibrary.GetElementType/ApplyModel`；`NetlistBuilder` 按端子顺序生成 `CircuitElement`。
6. **测试与文档**：按模型解析解/工作点/瞬态、几何/引脚/碰撞、搜索/收藏、UI 冒烟与文档更新。
7. **界面**：新类型若需属性编辑，扩展右侧属性面板；探针/波形容器复用现有接口。

## 13. 已知限制（架构层面）

- 仅含第一批量产器件的简化模型；非线性迭代不保证所有强反馈电路收敛。
- 元件库是静态本地列表；无运行时在线检索/下载/模型版本管理。
- 只有 VCCS/VCVS 等依赖源没有实现，无法直接搭建某些宏模型；NE555 通过专用状态模型实现。
- 探针电流通过 0V 源串联；不能在节点/多分支处直接测电流。
- 无自适应步长、源步进、稀疏求解器、温度扫描、AC 小信号分析。
