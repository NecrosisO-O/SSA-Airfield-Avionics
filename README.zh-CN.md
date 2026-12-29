# SSA 机场与 SuperGlass 座舱

[English](README.md)

适用于坎巴拉太空计划 1.12.5：航天中心旁的一座机场，加上一套给原版 Mk3 航天飞机驾驶舱用的玻璃座舱。两者是配套做的：从 09L 起飞，沿 27R 盲降回来，由自动驾驶落地。

![在 27R 跑道降落](docs/images/threshold.jpg)

> **预发布版。** 会有 bug，请先备份存档。哪些飞过、哪些没飞过，见[当前状态](#当前状态)。

## 内容

**SSA 机场**，`GameData/SSAAirfield`

- 09L / 27R 跑道，长 5980 米、宽 120 米；两个方向都有进近灯、顺序闪光灯、PAPI、接地带灯和 ILS
- 27R 的进近灯架在伸入海中的 418 米栈桥上
- 两个机位的停机坪、带泊位引导屏的双联机库、加注站、航标灯塔，以及通往原版 KSC 的滑行道
- SPH 里有三个出生点：`SSA Airfield 09L`、`SSA Airfield 27R`、`SSA Airfield Apron`

**SuperGlass 座舱**，`GameData/SSAAvionics`

- 四个座位，737 风格的可点击面板，仪表以公制单位为主
- 平视显示器，画出的跑道轮廓和真实跑道重合
- 自动驾驶：航向、高度、速度、航路和 ILS，可以自动落地，底层由 Atmosphere Autopilot 操纵
- 飞行管理计算机：航路、进场和返航规划
- 带语音的近地告警、自动刹车、再入姿态保持、降落伞面板、舱内氛围灯
- 两块弧面触摸侧屏：机场航图、滑行地图和各系统页面；另有平板，可以看摄像头、科学实验、资源、闹钟等

| | |
|---|---|
| ![座舱](docs/images/cockpit.png) | ![平视显示器](docs/images/hud.jpg) |
| ![自动驾驶面板](docs/images/autopilot.jpg) | ![侧屏](docs/images/side-display.jpg) |
| ![进近灯栈桥](docs/images/pier.jpg) | ![减速伞](docs/images/drag-chutes.jpg) |

图片全部是实机画面，拍摄时装了体积云、Scatterer 和 TUFX。这几个都不是必需的。

## 需要的模组

在 Windows 版 KSP 1.12.5 上，建议用 CKAN 安装必需模组及其依赖。手动安装时请逐项核对下表。版本号是测试时用的版本。Kerbal Konstructs 1.12.3、MechJeb 2.15.4、FAR 0.17.0 和 RealChute 1.4.10.1 只对照插件代码核对过。

| 模组 | 版本 | |
|---|---|---|
| Module Manager | 4.2.3 | 必需 |
| Harmony 2 | 2.2.1 | 必需 |
| Kerbal Konstructs | 1.12.2 | 机场必需 |
| Custom Pre Launch Checks | 1.8.1.1 | Kerbal Konstructs 的依赖 |
| MOARdV's Avionics Systems | 1.3.7 | 座舱必需 |
| ASET Consolidated Props Pack、ASET Consolidated Avionics Pack | 2.0.7、3.0.1 | Avionics Systems 的依赖 |
| ASET Consolidated Agency、RasterPropMonitor Core | 2.0.2、1.1.0.1 | 两个 ASET 包的依赖 |
| B9 Part Switch、Reviva | 2.21.0.4、1.0.2 | 选用座舱必需 |
| AtmosphereAutopilot | 1.6.1 | 自动驾驶需要 |
| Community Resource Pack | 112.0.1 | 加注站的液氢、聚变靶丸、食物、水和氧气需要 |

装了就会用到：MechJeb 2、Ferram Aerospace Research、RealChute、TAC Life Support、FreeIva、SCANsat、kOS 加 kOSPropMonitor、Trajectories、NavInstruments，以及气象雷达需要的体积云。

## 安装

1. 备份存档并装好必需模组。要使用自动落地，请同时安装 AtmosphereAutopilot。
2. 从 [Releases](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases) 下载 `SSA-Airfield-Avionics_0.5.0-pre1.zip`，将其中的 `GameData` 合并到 KSP 根目录。确认 `GameData/SSAAirfield`、`GameData/SSAAvionics` 和 `GameData/Squad` 并列。GitHub 自动生成的 *Source code* 压缩包缺少游戏素材。
3. 在图形设置里把像素灯数量调到 32 以上，否则机场有些灯不亮。

选用座舱：在编辑器里打开 Mk3 航天飞机驾驶舱的部件菜单，在 *IVA* 一栏选 **SSA Super-Glass**。

## 第一次自动落地

1. 中央操纵台 `NAV 1`：把待用频率调到 `109.70`（27R）或 `109.50`（09L），按 `TFR`。
2. 遮光板：调好航向后按 `HDG SEL`，按 `ALT HLD`，设好速度，打开 `A/T ARM` 并按 `SPEED`。
3. 按 `CMD A`，飞机就按设定飞。
4. 飞向跑道延长线，距跑道约 25 公里、低于下滑道时按 `APP`。飞机到达航向道和下滑道时会自动截获。
5. 放襟翼和起落架，按顶板的 `SPLR ARM`，设好自动刹车。机上装有兼容的减速伞时，减速伞默认预位。
6. 正常进近时自动驾驶会拉平并收油。截获过晚或能量不足时，自动收油可能推迟或跳过。接地前确认油门已收至慢车，必要时手动收油。接地后自己控制方向。

进近速度因飞机而异。测试用的飞机落地时约 110 吨，进近速度 120 到 140 米/秒。

## 当前状态

飞行测试主要在同一台 Windows 电脑上用同一架空天飞机完成，装有 Ferram Aerospace Research 和多种其他模组。

- **飞过很多次：** 起飞，27R 盲降和自动落地，减速伞，自动刹车
- **只用早先的版本飞过：** 入轨、再入和返航
- **新做的，还很少飞：** 现在的窗户和座椅、侧屏、降落伞面板、氛围灯、解体警报、再入姿态保持
- **仅装必需模组的地面测试** 已在 09L 和 27R 加载原版 Mk3，切换原版座舱与 SuperGlass，检查仪表、平视显示器和风挡。
- **尚未试飞** 原版气动、Linux 和 macOS。平视显示器和玻璃的着色器只编译了 Windows 版。

已知限制：

- 贴图约占 1.1 GB。
- 机场会改动 KSC 东侧的地形和海岸，和改动同一区域的其他模组可能冲突。
- 再入时的落点预测只对测试用的那架飞机有效，飞机不在包里。
- 平板上有少量短提示只有中文。
- 自动驾驶会把飞行记录写进 `GameData/SSAAvionics/PluginData/FDR`，这些文件随时可以删。

遇到问题请[提交 issue](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/issues)，说明复现步骤。分享 `KSP.log` 中的相关片段前，请检查其中的个人路径和飞行器名称。

## 编译插件

从[源码仓库](https://github.com/NecrosisO-O/SSA-Airfield-Avionics) 获取与安装包版本对应的标签。准备好 .NET SDK 和 .NET Framework 4.8 引用程序集，在仓库根目录运行下列命令。将 `KSPDir` 指向装好必需模组的 KSP 目录。

```
dotnet build Source/SSAAvionics -p:KSPDir="C:/Path/To/Kerbal Space Program"
dotnet build Source/SSAAirfield -p:KSPDir="C:/Path/To/Kerbal Space Program"
```

默认使用已编译的 `Source/SSAAvionics/Resources/ssa-hud-windows`。如需用 Unity 2019.4.18f1 重建，将 `Source/SSAAvionics/Shaders` 中的着色器和包含文件复制到 Unity 工程的 `Assets`，将 `SSACombinerBuild.cs` 放进 `Assets/Editor`，将 `Data` 与 `Assets` 并列放置。运行 `-executeMethod SSAAvionicsEditor.SSACombinerBuild.Build`，将输出的 `Build/ssa-hud-windows` 复制回 `Resources` 再编译插件。

## 许可

- **插件和着色器代码** 采用 [GPL-3.0](LICENSE)。根据第 7 条附加许可，可以和坎巴拉太空计划、Unity 以及配套模组一起使用。
- **模型、贴图、声音、航图和图片** 采用 [CC BY-NC-SA 4.0](LICENSE-ASSETS.txt)，包括 `Shaders/Data` 中随插件嵌入的座舱反射贴图和光照数据。
- **第三方素材：** [THIRD_PARTY.md](THIRD_PARTY.md)

仅供游戏使用，不得用于真实导航。本项目与波音公司和坎巴拉太空计划的制作方无关。
