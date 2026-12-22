<p align="center">
  <img src="docs/images/icon.png" width="120" alt="CircuitSim icon"/>
</p>

<h1 align="center">CircuitSim</h1>

<p align="center">
  Windows 电路原理图编辑与电路仿真工具
  <br/>
  <sub>C# · .NET 10 · WPF · MNA / 非线性牛顿迭代</sub>
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.4.1-blue">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10-512BD4">
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D4">
  <img alt="tests" src="https://img.shields.io/badge/tests-130%20passing-success">
</p>

CircuitSim 是一个用 C#、.NET 10 和 WPF 实现的 Windows 桌面电路原理图编辑与仿真工具。它支持从元件放置、90° 网格布线和连接点管理，到直流工作点/瞬态仿真和探针测量的完整流程。求解器采用改进节点电压法（MNA）；二极管、LED、BJT 和 MOSFET 使用牛顿迭代的非线性模型，NE555 使用行为宏模型。

## 界面

![CircuitSim 主界面](docs/images/main-window.png)

![瞬态仿真探针曲线窗口](docs/images/probe-transient.png)

## 功能

- **元件库**：8 个分类、23 个首批器件；支持中文/英文/型号/关键词搜索、待选区收藏；包含 1N4148/1N4007/1N5819、红绿蓝 LED、2N2222/BC547/2N3904、2N2907/BC557/2N3906、2N7000/BS170/BS250、NE555 等。
- **电路分析**：一般仿真（直流工作点）与瞬态仿真（后向欧拉/梯形积分，可跳过直流工作点使用初始值）。
- **非线性器件**：二极管/LED 的 Shockley 模型、NPN/PNP 的 Ebers-Moll 模型、NMOS/PMOS 的平方律 Level 1 模型；NE555 包含内部基准分压、比较逻辑、推挽输出和放电管。
- **探针测量**：电压探针以地为参考；电流探针放在导线中段、带方向箭头，网表中通过 0 V 串联源测量。双击探针打开可拖动窗口，一般仿真显示数值，瞬态仿真显示曲线。
- **原理图编辑**：无限 10 px 网格画布、元件碰撞体积、90° A* 自动避障布线、智能插入 T 节点与交叉连接、4 分支节点保护、连接点/端口、断开、撤销。
- **视图控制**：滚轮以鼠标位置为中心缩放（25%–400%），中键平移，`Home`/按钮回中。
- **文件格式**：Version 3 JSON 保存路径点、连接点、元件型号和探针；兼容读取 Version 1/2 并自动迁移。
- **结果展示**：不占用画布的结果表格已移除，所有电压/电流通过探针查看。

### 主要操作

| 操作 | 说明 |
|---|---|
| 菜单栏分类 / 搜索框 | 选择元件，进入放置预览 |
| 左键点击连接点 | 开始布线 |
| 布线中点击导线 / 交叉处 | 插入节点并连接；交叉处连通所有交叉导线 |
| 布线中点击空白 | 固定拐点 |
| `R` | 旋转选中元件或预览 |
| 滚轮 / 中键拖动 | 缩放 / 平移 |
| 右键 / `Esc` | 取消当前操作；布线退出时保留已固定段 |
| `Home` | 视图回中 |
| `Ctrl+Z` | 撤销 |
| 双击探针 | 打开数值或瞬态曲线窗口 |

## 环境要求

- Windows 10/11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

## 构建与运行

```powershell
# 构建
dotnet build CircuitSimulator.slnx

# 启动空白电路
dotnet run --project src/CircuitSim.App

# 打开示例电路
dotnet run --project src/CircuitSim.App -- samples/probe-demo.circ.json
```

> 不想安装 .NET SDK 的最终用户，可以在 GitHub Releases 下载由发布工作流生成的 `CircuitSim-win-x64.zip`；仓库本身不提交编译产物。

## 示例电路

| 文件 | 内容 |
|---|---|
| [voltage-divider.circ.json](samples/voltage-divider.circ.json) | 旧版 Version 1 分压器；10 V + 两个 1 kΩ |
| [rc-charging.circ.json](samples/rc-charging.circ.json) | 旧版 RC 充电电路；5 V + 1 kΩ + 1 µF |
| [rl-transient.circ.json](samples/rl-transient.circ.json) | 旧版 RL 瞬态电路；5 V + 1 kΩ + 1 H |
| [connection-points.circ.json](samples/connection-points.circ.json) | Version 2 连接点、自动圆点与无节点交叉示例 |
| [probe-demo.circ.json](samples/probe-demo.circ.json) | Version 3 RC 电路，带电压探针和电流探针 |

使用示例：打开 `probe-demo.circ.json`，选择“瞬态仿真”，勾选“跳过直流工作点”，运行后双击电压探针查看 RC 充电曲线。

## 测试与发布

```powershell
# 130 项自动化测试（Core 29 + App 101）
dotnet test CircuitSimulator.slnx

# UI 自动化冒烟（6 个场景，需要交互式 Windows 桌面）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/ui-smoke-test.ps1

# 生成自包含 win-x64 发布包
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1
```

- 测试覆盖：求解器/非线性器件、几何与网格、路由与布局、元件库/收藏、文件迁移、探针网表、WPF 画布交互等。
- UI 自动化截图输出到 `artifacts/screenshots/`，发布包输出到 `artifacts/release/`；这两处均为本地生成物，不在版本控制中。
- 仓库的 GitHub Actions 工作流在推送 `v*` 标签或手动运行时，会自动运行测试并构建 `CircuitSim-win-x64.zip`；标签触发会在测试通过后创建或更新对应的 GitHub Release，手动触发只生成 Actions artifact。

## 项目结构

```text
CircuitSim/
├─ .github/workflows/release.yml # Windows 自动发布工作流
├─ src/
│  ├─ CircuitSim.Core/       # MNA 求解器、非线性器件、NE555 宏模型
│  └─ CircuitSim.App/        # WPF 界面、画布、元件库、探针、文件存取
├─ tests/
│  ├─ CircuitSim.Core.Tests/ # 求解器与器件测试
│  └─ CircuitSim.App.Tests/  # 几何、网表、布局、WPF 交互测试
├─ samples/                  # JSON 示例电路
├─ docs/
│  ├─ ARCHITECTURE.md        # 架构设计
│  ├─ INTERACTION_SPEC.md    # 交互规范
│  ├─ PROMPT_LOG.md          # 开发对话与 Prompt 过程记录
│  └─ images/                # README 使用的截图和图标
├─ scripts/                  # 图标生成、UI 冒烟、发布脚本
├─ README.md
└─ CircuitSimulator.slnx
```

## 文档

- [交互规范](docs/INTERACTION_SPEC.md)：缩放、元件库、布线、探针、右键操作等行为规则。
- [架构设计](docs/ARCHITECTURE.md)：求解器、数据模型、几何连通、探针网表、路由和界面状态机。
- [Prompt 过程记录](docs/PROMPT_LOG.md)：18 轮用户原话（逐字引用）、助手最终答复，以及版本、测试与设计追踪。

## 已知限制

- 暂无交流小信号（AC）分析、参数扫描、温度扫描和傅里叶分析。
- 非线性器件为简化模型：未包含反向击穿、Early 效应、寄生电容、体二极管等；NE555 为行为宏模型，不是内部晶体管级网表。
- 元件库为本地首批 23 个器件定义，不包含运放、逻辑 IC、MCU 等，也不提供运行时在线下载。
- 电压/电流探针是唯一结果界面：一般仿真后修改电路或增删探针需要重新运行；瞬态仿真必须至少有一个有效探针。
- 电流探针只能放在导线中段；电压探针以地为参考。
- 无复制/粘贴、多选、重做、波形 CSV 导出、自适应步长或稀疏矩阵求解。
- 无节点的四向交叉处无法在 90° 正交且不共线的前提下接入第 5 条臂：交叉点自身会连通全部交叉导线，新导线接入相邻网格点。

## 参考资料

- [NI Multisim Component and Database manual](http://www.ni.com/pdf/manuals/372937a.pdf)：元件库按 Group/Family 组织方式参考。
- [Proteus Pick Devices 文档](https://www.labcenter.com/documentation/mergedProjects/Schematic%20Tutorial%20Basic/Tutorial/Basic_Schematic_Entry.htm)：元件搜索与 Category/Sub-Category 模式参考。
- [NE555 应用资料](https://archive.org/download/Philips-AN170NE555andNE556ApplicationsOCR/Philips-AN170NE555andNE556ApplicationsOCR.pdf)：555 比较器、触发器和放电管结构参考。

本项目中的元件符号、参数和代码均为自行实现，未复制 Multisim 或 Proteus 的专有库文件或图标。
