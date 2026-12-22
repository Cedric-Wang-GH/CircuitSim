<p align="center">
  <img src="docs/images/icon.png" width="120" alt="CircuitSim icon"/>
</p>

<h1 align="center">CircuitSim</h1>

<p align="center">
  Windows 电路原理图编辑与电路仿真工具
  <br/>
  <sub>C# · .NET 10 · WPF · MNA / 非线性牛顿迭代 · 无节点 90° 铅笔布线</sub>
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-unreleased-orange">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10-512BD4">
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D4">
  <img alt="tests" src="https://img.shields.io/badge/tests-141%20passing-success">
</p>

CircuitSim 是一个用 C#、.NET 10 和 WPF 实现的 Windows 桌面电路原理图编辑与仿真工具。它支持从元件放置、铅笔布线，到直流工作点/瞬态仿真和探针测量的完整流程。求解器采用改进节点电压法（MNA）；二极管、LED、BJT 和 MOSFET 使用牛顿迭代的非线性模型，NE555 使用行为宏模型。

当前开发版采用**无节点布线**：没有单独的“连接点”工具、导线节点圆点或全局撤销；电气连接只由落在端口或已有导线上的导线端点形成。

## 界面

> 仓库中的界面截图来自较早版本，仅用于展示整体布局与探针窗口；工具栏和布线的当前行为以本文和实际运行版本为准（旧截图中的“连接点”按钮已被移除）。

![瞬态仿真探针曲线窗口](docs/images/probe-transient.png)

## 功能

- **元件库**：8 个分类、23 个首批器件；支持中文/英文/型号/关键词搜索、待选区收藏；包含 1N4148/1N4007/1N5819、红绿蓝 LED、2N2222/BC547/2N3904、2N2907/BC557/2N3906、2N7000/BS170/BS250、NE555 等。
- **电路分析**：一般仿真（直流工作点）与瞬态仿真（后向欧拉/梯形积分，可跳过直流工作点使用初始值）。
- **非线性器件**：二极管/LED 的 Shockley 模型、NPN/PNP 的 Ebers-Moll 模型、NMOS/PMOS 的平方律 Level 1 模型；NE555 包含内部基准分压、比较逻辑、推挽输出和放电管。
- **探针测量**：电压探针以地为参考；电流探针放在导线中段、带方向箭头，网表中通过 0 V 串联源测量。双击探针打开可拖动窗口，一般仿真显示数值，瞬态仿真显示曲线。
- **无节点原理图编辑**：无限 10 px 网格画布、铅笔式实时布线、反向擦除、Ctrl 拐点约束、碰撞冻结与自动绕行、显式跨越跳线、四分支上限保护。
- **布线结束自动修正**：提交导线时，在保持起终点和电气合法性的前提下，把可替换的多段锯齿折线自动整理成直线或 L 形。
- **视图控制**：滚轮以鼠标位置为中心缩放（25%–400%），中键平移，`Home`/按钮回中。
- **文件格式**：Version 3 JSON，保存元件、导线路径点和探针；旧文件中的 `ConnectionPoints` 字段不再参与编辑或电气连通，内置示例已迁移到无节点格式。
- **结果展示**：所有电压/电流通过探针查看，不占用画布的结果表格已移除。

### 当前布线规则

- **开始**：空闲时左键点击元件端口，或任意已有导线的任意位置（普通跨越点除外），进入布线。无需按住鼠标。
- **跟随**：鼠标每次按 10 px 网格前进一格；鼠标离网格点较远时按阶梯逐步咬合。
- **斜向 L 形转向**：鼠标运动方向与当前基准方向有正向夹角（90° 以内）且目标需要在两个轴移动时，原线段继续延伸或收缩到投影位置，再从末端用一条垂直连接线接到鼠标；不会生成密集台阶。运动方向超过 90° 时回到原来的逐格/擦除逻辑。第一笔斜向拖动以鼠标运动的主轴作为基准方向。
- **反向擦除**：沿本次正在布的导线反向移动即擦除，仅影响当前未完成导线；可以跨拐角擦除，擦回起点后继续移动会重新生长。
- **Ctrl 约束**：只移动最后一个拐点；沿当前方向伸缩或反向擦除，横向移动平移当前段且不新建拐点。上一段允许缩到长度为 0：此时该段消失，当前段与上上段共线，B 点作为折叠拐点的锚点保留；继续移动会从同一位置重新生长上一段。
- **防抖**：输入位移死区、目标格点吸附迟滞、轴向切换迟滞、橡皮擦回退迟滞，以及基于鼠标速度矢量角度/大小稳定性的方向锁定共同工作。所有阈值按屏幕像素定义，并随缩放换算。
- **结束**：布线中左键点击元件端口或**另一根已有导线**才结束并连接；普通跨越点、已有 4 条分支的位置、回到起始导线或接回自身都会被拒绝。左键点击空白不会固定拐点，也不会结束布线。
- **取消**：布线中 `Esc` 或右键立即取消当前整条未完成导线，不保留任何固定段。
- **连接与分支**：新线落在已有导线上时，宿主导线在该点拆分并形成隐式 T 连接；每个端口或隐式节点最多 4 条导线臂，端口自身不计为分支。普通跨越（包括自交）不导通，并在后绘制/较新的线段上显示半圆形跳线。
- **结束自动简化**：提交时贪心地把合法的多段折线替换为直线或 L 形；候选路径若会进入碰撞区、与已有导线共线重合或自重合则不采用。
- **碰撞绕行**：鼠标进入碰撞区时当前导线停在最后一个合法位置、当前直线段变黄并保存快照；移出后搜索绕行路径（先路径长度、后穿过已有导线的次数）。无路径时保持暂停并在鼠标继续移动时重试；再次进入碰撞区则恢复到进入时的快照。

### 主要操作

| 操作 | 说明 |
|---|---|
| 菜单栏分类 / 搜索框 | 选择元件，进入放置预览 |
| 左键点击端口或已有导线任意位置 | 开始布线 |
| 布线中移动鼠标 | 按当前规则生成/更新导线；斜向在 90° 内使用 L 形转向 |
| 布线中反向移动 | 擦除当前未完成导线；`Ctrl` 下同样优先擦除 |
| 按住 `Ctrl` 移动 | 只调整最后一个拐点及当前段；上一段可缩到 0 并从同一锚点重新生长 |
| 布线中左键空白 | 无效果，不固定拐点、不结束 |
| 布线中左键端口 / 另一根已有导线 | 结束并连接 |
| 布线中 `Esc` / 右键 | 取消当前整条未完成导线 |
| `R` | 旋转选中元件或预览 |
| 滚轮 / 中键拖动 | 缩放 / 平移 |
| `Home` | 视图回中 |
| `Ctrl+Z` | 已取消；当前没有全局撤销/重做 |
| 右键元件 / 导线（非布线状态） | 删除菜单 |
| 双击探针 | 打开数值或瞬态曲线窗口 |

## 环境要求

- Windows 10/11 x64
- 从源码构建需要 [.NET 10 SDK](https://dotnet.microsoft.com/download)；自包含发布包不需要另装 .NET 运行时。

## 构建与运行

```powershell
# 构建
dotnet build CircuitSimulator.slnx

# 从源码启动空白电路
dotnet run --project src/CircuitSim.App

# 打开示例电路
dotnet run --project src/CircuitSim.App -- samples/probe-demo.circ.json
```

> 最终用户可以使用 `scripts/build-release.ps1` 生成的 `artifacts/release/CircuitSim-win-x64.zip`，或从 GitHub Releases 下载发布工作流生成的自包含包。仓库本身不提交编译产物。
>
> `src/**/bin`、`tests/**/bin` 及对应的 `obj` 只是可再生的构建缓存；发布入口只有 `artifacts/release/CircuitSim-win-x64.zip`（以及同目录下解压后的运行文件夹）。

## 示例电路

所有内置示例均已改为当前无节点格式，导线使用显式网格路径点，T 连接由导线端点接触形成。

| 文件 | 内容 |
|---|---|
| [voltage-divider.circ.json](samples/voltage-divider.circ.json) | 10 V 电压源 + 两个 1 kΩ 的分压器 |
| [rc-charging.circ.json](samples/rc-charging.circ.json) | RC 充电电路；5 V + 1 kΩ + 1 µF |
| [rl-transient.circ.json](samples/rl-transient.circ.json) | RL 瞬态电路；5 V + 1 kΩ + 1 H |
| [connection-points.circ.json](samples/connection-points.circ.json) | 文件名沿用旧称；现为无节点 T 型接入与跨越跳线示例 |
| [probe-demo.circ.json](samples/probe-demo.circ.json) | RC 充电电路，带电压探针和电流探针 |

使用示例：打开 `probe-demo.circ.json`，选择“瞬态仿真”，勾选“跳过直流工作点”，运行后双击电压探针查看 RC 充电曲线。

## 测试与发布

```powershell
# 141 项自动化测试（Core 29 + App 112）
dotnet test CircuitSimulator.slnx

# UI 自动化冒烟（6 个场景，需要交互式 Windows 桌面）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/ui-smoke-test.ps1

# 生成自包含 win-x64 发布包
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1
```

- 测试覆盖：求解器/非线性器件、几何与网格、路由与布局、元件库/收藏、探针网表、文件存取、WPF 铅笔布线交互（阶梯、擦除、Ctrl、L 形转向、防抖、结束自动简化和碰撞绕行）等。
- UI 自动化截图输出到 `artifacts/screenshots/`，发布包输出到 `artifacts/release/`；这些均为本地生成物，不在版本控制中。
- 仓库的 GitHub Actions 工作流在推送 `v*` 标签或手动运行时，会自动运行测试并构建 `CircuitSim-win-x64.zip`；标签触发会在测试通过后创建或更新对应的 GitHub Release，手动触发只生成 Actions artifact。

## 项目结构

```text
CircuitSim/
├─ .github/workflows/release.yml # Windows 自动发布工作流
├─ src/
│  ├─ CircuitSim.Core/       # MNA 求解器、非线性器件、NE555 宏模型
│  └─ CircuitSim.App/        # WPF 界面、画布、无节点布线、元件库、探针、文件存取
├─ tests/
│  ├─ CircuitSim.Core.Tests/ # 求解器与器件测试
│  └─ CircuitSim.App.Tests/  # 几何、网表、布局、WPF 交互测试
├─ samples/                  # JSON 示例电路（Version 3，无节点格式）
├─ docs/
│  ├─ images/                # README 使用的截图和图标
│  ├─ ARCHITECTURE.md        # 当前架构设计与扩展指南
│  ├─ INTERACTION_SPEC.md    # 当前交互规范
│  └─ PROMPT_LOG.md          # 开发对话与 Prompt 过程记录
├─ scripts/                  # 图标生成、UI 冒烟、发布脚本
├─ artifacts/                # 本地生成物（不提交）
│  └─ release/               # CircuitSim-win-x64.zip 与解压后的发布目录
├─ README.md
└─ CircuitSimulator.slnx
```

## 文档

- [交互规范](docs/INTERACTION_SPEC.md)：当前无节点铅笔布线、L 形斜向、输入防抖、碰撞绕行、结束自动简化、探针与文件规则。
- [架构设计](docs/ARCHITECTURE.md)：当前求解器、数据模型、几何连通、布线状态机、路由、探针网表和测试策略。
- [Prompt 过程记录](docs/PROMPT_LOG.md)：第 1–36 轮用户原话、助手历史答复与版本/设计追踪；早期轮次中的节点与撤销规则是历史记录。

当前布线交互以本 README 和 `src/CircuitSim.App` 的实现/测试为准。

## 已知限制

- 暂无交流小信号（AC）分析、参数扫描、温度扫描和傅里叶分析。
- 非线性器件为简化模型：未包含反向击穿、Early 效应、寄生电容、体二极管等；NE555 为行为宏模型，不是内部晶体管级网表。
- 元件库为本地首批 23 个器件定义，不包含运放、逻辑 IC、MCU 等，也不提供运行时在线下载。
- 电压/电流探针是唯一结果界面：一般仿真后修改电路或增删探针需要重新运行；瞬态仿真必须至少有一个有效探针。
- 电流探针只能放在导线中段；电压探针以地为参考。
- 没有全局撤销/重做、复制/粘贴、多选、波形 CSV 导出、自适应步长或稀疏矩阵求解。
- **四分支上限**适用于端口和隐式 T 节点；普通跨越点不能作为起点或终点，独立导线不能接回自身形成回路。一个位置已满 4 条导线臂时不能继续接入。
- 自动简化只会采用不碰撞、不共线重合的候选路径；如果锯齿路段被障碍物或其他导线阻挡到无法替换成直线/L 形，会保留原路径。
- 旧文件中的 `ConnectionPoints` 数据不再显示、编辑或参与连通；不再保证旧版本文件的交互兼容性。

## 参考资料

- [NI Multisim Component and Database manual](http://www.ni.com/pdf/manuals/372937a.pdf)：元件库按 Group/Family 组织方式参考。
- [Proteus Pick Devices 文档](https://www.labcenter.com/documentation/mergedProjects/Schematic%20Tutorial%20Basic/Tutorial/Basic_Schematic_Entry.htm)：元件搜索与 Category/Sub-Category 模式参考。
- [NE555 应用资料](https://archive.org/download/Philips-AN170NE555andNE556ApplicationsOCR/Philips-AN170NE555andNE556ApplicationsOCR.pdf)：555 比较器、触发器和放电管结构参考。

本项目中的元件符号、参数和代码均为自行实现，未复制 Multisim 或 Proteus 的专有库文件或图标。
