<div align="center">

# SSA 机场与 SuperGlass 玻璃座舱

*紧邻 KSC 的大型航天机场（`KSAA`）与适配原版 Mk3 航天飞机驾驶舱的四座波音风全交互玻璃座舱 — 适用于《坎巴拉太空计划》1.12.5。*

[![KSP 1.12.5](https://img.shields.io/badge/KSP-1.12.5%20%7C%20Windows-2b6cb0?style=flat-square)](#需要的模组)
[![Release](https://img.shields.io/badge/%E7%89%88%E6%9C%AC-v0.5.0--pre1-e67e22?style=flat-square)](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases/latest)
[![License](https://img.shields.io/badge/%E5%8D%8F%E8%AE%AE-GPL--3.0%20%2F%20CC%20BY--NC--SA%204.0-2e7d32?style=flat-square)](#许可与致谢)
[![English](https://img.shields.io/badge/Language-English-4a5568?style=flat-square)](README.md)

[下载最新安装包](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases/latest) · [核心特性](#核心特性) · [依赖模组](#需要的模组) · [安装指南](#安装指南) · [机场速查](#机场与导航速查ksaa) · [快速上手](#快速上手首次-ils-自动着陆) · [当前状态](#当前状态)

<br>

![黄昏时分停在 09L 跑道上的 SSA SuperGlass 驾驶舱全景](docs/images/hero-deck.jpg)

</div>

> [!NOTE]
> **公开预发布版（`v0.5.0-pre1`）。** 安装前请先备份存档。测试范围与当前已知限制见[当前状态与已知限制](#当前状态)。

---

## 核心特性

SSA 机场（`GameData/SSAAirfield`）与 SuperGlass 座舱（`GameData/SSAAvionics`）按整套飞行闭环配套打造——从 09L 起飞、执行大气层或轨道任务、沿 27R 盲降归航、交由自动驾驶自动接地，再沿滑行道驶入双联机库停靠。两个目录彼此解耦，也可以按需单独安装。

### SSA 机场（`GameData/SSAAirfield`）

- **09L / 27R 主跑道（`KSAA`）**：位于 KSC 北侧（与原版跑道中心线间距 `901.5 m`），长 `5,980 m`、宽 `120 m`；含 09L 端 400 m 内移入口与东端 400 m 停止道，配备完整 CAT II/III 级助航灯光（900 m 进近灯、顺序闪光"兔子灯"、REIL、3.0° PAPI、接地带灯、中线灯、边灯）及双向 ILS/DME。
- **418 m 海上进近栈桥**：27R 方向进近灯架设在向东延伸入海的 418 m 海岸栈桥上。
- **1 号机坪、双联航天器机库（OPF）与 AVDGS**：两处停机位及双机位航天器总装维护机库（`OPF-1` / `OPF-2`，净空 `60 × 19 m`），机库内配备可实时工作的 **AVDGS 目视泊位引导屏**。
- **配套设施与 KSC 滑行道网络**：多推进剂**加注站**（支持原版燃料及可选 CRP 资源）、白绿双色旋转**机场航标灯塔**、机坪泛光灯，以及按 ICAO 规则编号的完整滑行道系统（`A`/`B` 平行道、`A1–A7` 联络道、`B1–B3` 过渡道），经 `K1–K3` 直接连通原版 KSC 跑道。
- **三个 SPH 出生点**：`SSA Airfield 09L`、`SSA Airfield 27R`、`SSA Airfield Apron`，默认全部开放（`OpenCost = 0`）。

<p align="center">
  <img src="docs/images/ksaa-10-9.png" alt="内置 KSAA 10-9 中英双语机场图" width="100%">
  <br>
  <sub><b>内置 KSAA 10-9 机场图</b> — 座舱侧屏内置全套 10 组日/夜双语航图（共 20 张），涵盖机场图、灯光、机坪/机库、离场、进场、ILS、大下滑角、HAC/TAEM 与目视进近。</sub>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/pier.jpg" alt="27R 跑道 418 米海上进近栈桥">
      <br>
      <sub><b>27R 海上进近灯栈桥</b> — 伸向东部海域的 418 m 进近助航结构。</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/beacon-night.jpg" alt="机场旋转航标灯塔与夜间灯光">
      <br>
      <sub><b>旋转航标灯塔与夜航灯光</b> — 白绿双色旋转航标与全套跑道、滑行道夜航照明。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/fuel-depot.jpg" alt="多推进剂加注站夜景">
      <br>
      <sub><b>多推进剂加注站</b> — 位于 1 号机坪旁，支持原版推进剂及可选 CRP 液氢、聚变靶丸与维生补给。</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/drag-chutes.jpg" alt="27R 跑道自动着陆滑跑放伞">
      <br>
      <sub><b>27R 自动落地滑跑</b> — 接地后双减速伞自动展开，远景可见机库与航标灯塔。</sub>
    </td>
  </tr>
</table>

### SuperGlass 玻璃座舱（`GameData/SSAAvionics`）

- **四座波音风全交互驾驶舱**：为原版 **Mk3 航天飞机驾驶舱** 打造的 737/787 风格座舱（正副驾 + 两位后排任务专家席位），以公制仪表为主，配可调暖色氛围灯、修复后的清晰风挡光学效果，并完整适配 **FreeIva** 舱门与顶部扶手。
- **准直共形平视显示器（HUD）**：双席位 HUD 组合玻璃，投射俯仰梯、飞行路径矢量、下滑道指引以及与窗外真实跑道精准重合的合成跑道框。
- **六块主显与全可点击面板**：宽屏 **PFD**、支持地形/气象雷达与垂直剖面（VSD）的 **ND**、自适应 **EICAS** 与 CAS 告警、**五列交互顶板**（飞控/气动、电气母线、低温燃油交输、发动机起动、RCS/SAS、热控/SystemHeat、货舱/对接/维生、通信导航、外部灯光、防火/伞控/逃逸与舱内调光）、**三联油门台**、**CDU/FMC** 以及航天飞机风格 **轨道姿态控制面板（Orbital DAP）**。
- **双域 AFDS 自动驾驶与自动着陆**：737 风格遮光板 MCP（`HDG SEL`、`LNAV`、`VOR LOC`、`APP`、`ALT HLD`、`V/S`、`VNAV`、`LVL CHG`、`SPEED`、`A/T ARM`、`CMD A`、`CWS`），大气层内经由 AtmosphereAutopilot 实现航向/高度/速度/航路巡航与 ILS 全自动盲降、拉平收油、自动刹车、自动扰流板（`SPLR ARM`）与接地自动开减速伞。
- **曲面触摸侧屏与四台 EFB 平板**：正副驾两侧配备多分屏曲面侧屏，内置实时 **KSAA 机场滑行动态地图（AMM）**、**20 张日/夜双语专业航图**、起降性能页及系统简图；另配四台 EFB 平板，集成摄像头、乘员、科学实验、资源、闹钟、MechJeb、入轨/返航规划、飞行日志，以及可选 kOS 终端与 SCANsat 地图。
- **EGPWS、RAAS 与语音告警**：公制无线电高度播报（`1000` 至 `10 m`）、近地/下滑道/下降率/失速/大坡度告警、跑道状态提示（RAAS）、机体解体警报以及轨道机动提示音。

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/cockpit-night.jpg" alt="机长夜间视角与 09L 跑道准直 HUD">
      <br>
      <sub><b>机长夜间视角与准直 HUD</b> — 09L 跑道实机夜景，HUD 清晰对齐跑道中线，舱内柔和照明无风挡杂光。</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/hud.jpg" alt="27R 五边进近共形 HUD 跑道轮廓">
      <br>
      <sub><b>27R 进近共形 HUD</b> — 合成绿色跑道框精准贴合真实 27R 跑道与 3.0° PAPI 灯光。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/autopilot.jpg" alt="遮光板 MCP 自动驾驶面板与主仪表屏">
      <br>
      <sub><b>遮光板 MCP 与玻璃主显</b> — 737 风格自动驾驶面板、起落架手柄、ND、PFD 与 EICAS。</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/overhead.jpg" alt="五列交互式头顶面板">
      <br>
      <sub><b>五列交互式顶板</b> — 集成飞控、电气、低温燃料、推进起动、RCS/SAS、热控、维生与灯光系统。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/side-display.jpg" alt="曲面触摸侧屏实时机场滑行图与机坪航图">
      <br>
      <sub><b>曲面触摸侧屏与左控制台</b> — 实时 KSAA 滑行动态地图与机坪/机库航图，下方为发射分离与 RCS 面板。</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/pedestal.jpg" alt="三联油门台与轨道姿态控制面板 DAP">
      <br>
      <sub><b>三联油门台与轨道 DAP</b> — 含 TO/GA 按钮、减速板、襟翼、自动刹车与轨道姿态控制面板。</sub>
    </td>
  </tr>
</table>

*以上实机画面均截取自 KSP 游戏内（拍摄环境装有可选视觉模组 EVE 体积云、Scatterer 与 TUFX，这些画质模组均非必需）。*

---

<a id="需要的模组"></a>

## 依赖模组

适用于 **Windows 版 KSP 1.12.5**。强烈建议使用 **[CKAN](https://github.com/KSP-CKAN/CKAN)** 安装前置模组以自动补全传递依赖。如需手动安装，请按所装模块逐项核对下表：

| 模组 | 测试版本 | 适用范围 / 用途 |
|---|---|---|
| [Module Manager](https://github.com/sarbian/ModuleManager) | 4.2.3 | 必需（配置补丁加载） |
| [Harmony 2（`HarmonyKSP`）](https://github.com/KSPModdingLibs/HarmonyKSP) | 2.2.1 | 座舱必需（MAS 桥接与运行时注入） |
| [Kerbal Konstructs](https://github.com/KSP-RO/Kerbal-Konstructs) | 1.12.2 | 机场必需 |
| [Custom Pre Launch Checks](https://github.com/KSP-RO/CustomPreLaunchChecks) | 1.8.1.1 | 机场必需（Kerbal Konstructs 依赖） |
| [MOARdV's Avionics Systems（MAS）](https://github.com/FirstPersonKSP/AvionicsSystems) | 1.3.7 | 座舱必需 |
| [ASET Consolidated Props Pack](https://github.com/FirstPersonKSP/ASET_Props) | 2.0.7 | 座舱必需（MAS 依赖） |
| [ASET Consolidated Avionics Pack](https://github.com/FirstPersonKSP/ASET_Avionics) | 3.0.1 | 座舱必需（MAS 依赖） |
| [ASET Consolidated Agency](https://github.com/StoneBlue/ASET-Consolidated-Agency) | 2.0.2 | 座舱必需（ASET 资源包依赖） |
| [RasterPropMonitor Core](https://github.com/FirstPersonKSP/RasterPropMonitor) | 1.1.0.1 | 座舱必需（ASET 资源包依赖） |
| [B9 Part Switch](https://github.com/blowfishpro/B9PartSwitch) | 2.21.0.4 | 座舱必需（内饰切换框架） |
| [Reviva](https://github.com/FirstPersonKSP/reviva) | 1.0.2 | 座舱必需（在原版 Mk3 上选用 SuperGlass） |
| [AtmosphereAutopilot](https://github.com/Boris-Barboris/AtmosphereAutopilot) | 1.6.1 | 推荐 — 自动驾驶与自动着陆需要 |
| [Community Resource Pack](https://github.com/UmbraSpaceIndustries/CommunityResourcePack) | 112.0.1 | 可选 — 为加注站解锁液氢、聚变靶丸、食物、水与氧气 |

<sub>*兼容说明：Kerbal Konstructs 1.12.3、MechJeb 2.15.4、FAR 0.17.0 与 RealChute 1.4.10.1 目前仅核对过插件代码接口，尚未实机试飞。*</sub>

### 可选联动模组

安装后会自动启用对应功能：

- **飞行与气动**：[Ferram Aerospace Research（FAR）](https://github.com/KSPModStewards/Ferram-Aerospace-Research)、[MechJeb 2](https://github.com/MuMech/MechJeb2)（添加 09L/27R 落点预设与 EFB 自动驾驶页）、[RealChute](https://github.com/ChrisViral/RealChute)（自动减速伞逻辑与伞控面板）、[Trajectories](https://github.com/neuoy/KSPTrajectories)（再入落点指引）
- **导航、屏幕与舱内漫游**：[FreeIva](https://github.com/FirstPersonKSP/FreeIva)（完整舱门与顶部扶手配置）、[NavInstruments](https://github.com/linuxgurugamer/NavInstruments)（09L/27R HSI/ILS 导航台）、[SCANsat](https://github.com/KSPModStewards/SCANsat)（EFB 地图应用）、[kOS](https://github.com/KSP-KOS/KOS) + [kOSPropMonitor](https://github.com/dsonbill/kOSPropMonitor)（EFB 终端应用）
- **系统与氛围**：[TAC Life Support](https://github.com/KSP-RO/TacLifeSupport)（顶板维生控制与状态页）、[Chatterer](https://github.com/Athlonic/Chatterer)（无线电背景语音）、EVE 体积云（ND 气象雷达数据源）

---

## 安装指南

1. **备份存档**，并按上表安装必需模组（若需使用自动驾驶与自动着陆，请一并安装 **AtmosphereAutopilot**）。
2. 前往 [Releases 页面](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases/latest) 下载正式发布包（`SSA-Airfield-Avionics_*.zip`）。
   - **请勿下载** GitHub 自动生成的 *Source code* 源码压缩包，其中不含模型、贴图、航图与音频素材。
3. 将压缩包内的 `GameData` 文件夹合并到 KSP 根目录，确认 `GameData/SSAAirfield`、`GameData/SSAAvionics` 与 `GameData/Squad` 并列。
   - *按需单装*：若只需要机场或只需要座舱，可仅保留对应目录。
4. **图形设置（夜航必调）**：在游戏图形设置中将**像素灯数量（Pixel Light Count）**调至 **32 或更高**，否则机场部分跑道与机坪灯光会无法点亮。

### 选用座舱与机场出生点

- **切换 SuperGlass 座舱**：在 SPH/VAB 编辑器中右键点击原版 **Mk3 航天飞机驾驶舱**，在 **IVA** 一栏选择 **`SSA Super-Glass`**。飞行中按 `C` 进入舱内视角、按 `V` 在四个座位间切换。
- **选择机场出生点**：在 SPH 工具栏打开 **Kerbal Konstructs（KK）** 图标，即可切换 **`SSA Airfield 09L`**、**`SSA Airfield 27R`** 或 **`SSA Airfield Apron`**。

---

## 机场与导航速查（`KSAA`）

SuperGlass 座舱内置 **SSA 机场（`KSAA`）** 与 **原版 KSC 跑道** 的高精度 ILS/DME 数据：

| 跑道 | CDU 短代号 | ILS 台号 | 频率 | 真航向 | 下滑道 | 下滑道基准标高 | 可用起飞 / 着陆距离（TORA / LDA） |
|---|---|---|---|---|---|---|---|
| **SSA 09L** | `SS09L` | `IS9L` | `109.50 MHz` | `090.4°` | `3.0°`（可选 `3°/6°/15°/20°`） | `70.7 m` | `5,980 m / 5,580 m` |
| **SSA 27R** | `SS27R` | `IS27` | `109.70 MHz` | `270.4°` | `3.0°`（可选 `3°/6°/15°/20°`） | `77.6 m` | `5,980 m / 5,980 m` |
| **KSC 09** | `KSC09` | `IKW` | `108.50 MHz` | `090.0°` | `3.0°` | `70.0 m` | 原版 KSC |
| **KSC 27** | `KSC27` | `IWE` | `110.10 MHz` | `270.0°` | `3.0°` | `70.0 m` | 原版 KSC |

### 座舱分区速览

| 区域 | 核心功能与控件 |
|---|---|
| **头顶面板（Overhead）** | 飞控与 `SPLR ARM`、电气母线、低温燃料交输、发动机起动、RCS/SAS、热控/SystemHeat、货舱/对接/TAC 维生、`ILS` 与航电开关、外部灯光、防火/伞控/逃逸、舱内氛围灯与面板调光 |
| **遮光板（MCP 与 EFIS）** | `HDG SEL`、`LNAV`、`VOR LOC`、`APP`、`ALT HLD`、`V/S`、`VNAV`、`LVL CHG`、`A/T ARM`、`SPEED`、`CMD A`、`CWS`、`DISENGAGE`，以及 EFIS 量程/模式/气象/地形开关 |
| **主仪表板与中柱** | 双席位 HUD 组合玻璃、6 块主显（PFD、ND、EICAS、系统页）、起落架、自动刹车、近地告警与减速伞/主伞面板、备用姿态仪与再入迎角/坡度控制 |
| **曲面侧屏与四台 EFB** | 实时 KSAA 滑行地图、20 张日/夜航图、起降性能与系统简图；4 台 EFB 平板提供摄像头、乘员、科学实验、资源、闹钟、MechJeb、入轨/返航、飞行日志、kOS 与 SCANsat |
| **中央操纵台与左控制台** | 三联油门台（TO/GA、减速板、襟翼）、**CDU/FMC**、**轨道 DAP**、**`NAV 1`** 无线电台、动作组，以及左侧发射分离与推进剂/RCS 面板 |

---

## 快速上手：首次 ILS 自动着陆

1. **调谐盲降频率（`中央操纵台 → NAV 1`）**：先确认顶板 `ILS` 已接通电源；将备用频率调至 **`109.70`**（27R）或 **`109.50`**（09L），按 **`TFR`** 切为主用。
2. **接通自动驾驶（`遮光板 MCP`）**：设定目标航向并按 **`HDG SEL`**，按 **`ALT HLD`** 保持高度，设定空速、打开 **`A/T ARM`** 并按 **`SPEED`**，最后按 **`CMD A`** 接通主自动驾驶。
3. **预位进近（`遮光板 MCP`）**：飞向跑道延长线，在距跑道约 25 km 且位于 3.0° 下滑道下方时按 **`APP`**。抵达航向道（`VOR/LOC`）与下滑道（`G/S`）时将自动截获。
4. **着陆构型（`主仪表板与顶板`）**：放下襟翼和起落架，在顶板按下 **`SPLR ARM`** 预位自动扰流板，并设定 **`AUTO BRAKE`** 自动刹车挡位。装有兼容减速伞时，减速伞默认自动预位。
5. **拉平与滑跑**：正常进近时自动驾驶会自动拉平并收油。若截获过晚或能量不足，自动收油可能推迟或跳过——接地前请确认油门已收至慢车，必要时手动收油；接地后由飞行员接管方向控制。

> **进近速度参考：** 合理进近速度取决于飞机的质量与翼载。作为参考，一架约 110 吨的重型空天飞机在五边进近时通常保持 `120–140 m/s`。

---

<a id="当前状态"></a>

## 当前状态与已知限制

### 测试覆盖情况

- **高频实机试飞（Windows + FAR）**：起飞、27R 盲降与自动着陆、减速伞、自动刹车。
- **早期版本试飞验证**：入轨、再入与返航。
- **近期新增、飞行样本较少**：新版风挡与座椅、曲面侧屏、降落伞面板、舱内氛围灯、解体警报与再入姿态保持。
- **仅装必需模组的地面实测**：已在 09L / 27R 跑道加载原版 Mk3，验证原版座舱与 SuperGlass 切换、仪表显示、HUD 与风挡表现。
- **尚未覆盖**：原版气动试飞，以及 Linux / macOS 平台测试。HUD 与玻璃着色器目前仅编译了 **Windows** 版本。

### 已知限制

- **磁盘占用**：解压后贴图体积约 **1.1 GB**。
- **地形兼容性**：机场改造了 KSC 东侧地形与海岸线，与修改同一区域的其他模组可能发生冲突。
- **再入落点预测**：内置气动再入表针对特定重型空天飞机气动构型标定，不适用于任意自建机型（通用机型请配合可选模组 **Trajectories** 使用）。
- **局部语言**：EFB 平板上有少量短状态提示目前仅有中文。
- **飞行记录仪（FDR）**：自动驾驶会将飞行记录写入 `GameData/SSAAvionics/PluginData/FDR`，这些日志文件随时可以安全删除。

如遇到 bug，欢迎[提交 Issue](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/issues) 并附上复现步骤。上传 `KSP.log` 片段前，请先留意剔除其中的个人目录路径和飞行器名称。

---

<details>
<summary><b>从源码编译插件（开发者指南）</b></summary>

<br>

检出本仓库与安装包版本对应的标签。准备好 .NET SDK 与 .NET Framework 4.8 引用程序集后，在仓库根目录运行以下命令（将 `KSPDir` 指向装好必需模组的 KSP 目录）：

```bash
dotnet build Source/SSAAvionics -p:KSPDir="C:/Path/To/Kerbal Space Program"
dotnet build Source/SSAAirfield -p:KSPDir="C:/Path/To/Kerbal Space Program"
```

编译默认嵌入预编译着色器包 `Source/SSAAvionics/Resources/ssa-hud-windows`。如需使用 **Unity 2019.4.18f1** 重新构建该资源包：

1. 将 `Source/SSAAvionics/Shaders` 下的着色器与包含文件复制到 Unity 工程的 `Assets` 目录。
2. 将 `SSACombinerBuild.cs` 放入 `Assets/Editor`，并将 `Source/SSAAvionics/Shaders/Data` 复制到与 `Assets` 并列的位置。
3. 运行 `-executeMethod SSAAvionicsEditor.SSACombinerBuild.Build`。
4. 将生成的 `Build/ssa-hud-windows` 复制回 `Source/SSAAvionics/Resources`，再执行 `dotnet build`。

</details>

---

## 许可与致谢

- **插件与着色器源码**：采用 [GPL-3.0](LICENSE)（依据第 7 条附加许可，允许与《坎巴拉太空计划》、Unity 及配套模组组合使用）。
- **模型、贴图、音频、航图与截图**（含 `Shaders/Data` 及插件内嵌的座舱反射贴图与光照数据）：采用 [CC BY-NC-SA 4.0](LICENSE-ASSETS.txt)。
- **第三方素材声明**：[THIRD_PARTY.md](THIRD_PARTY.md) · **更新日志**：[CHANGELOG.md](CHANGELOG.md)。

*仅供游戏内模拟使用，严禁用于真实航空导航。本项目与波音公司及《坎巴拉太空计划》开发商无任何关联。*
