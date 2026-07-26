# SolidWorks 三维铜排自动生成 V2

![原始题目](01_Requirement/original_requirement.jpg)

本仓库给出一套可复现的 SolidWorks 2024 功能验证原型：输入两端元器件的局部连接点、引出方向、宽面法向和装配变换，路径规划核心自动生成满足直段、弯曲半径和净距约束的三维正交路线，SolidWorks 适配层再生成可编辑的矩形单实体铜排。

![V2 最终等轴测成果](03_Evidence/V2/final_iso.png)

图中左上为混合弯，中上为真实障碍绕行，左下为平弯，中下为立弯，右下为任意旋转安装坐标系中的混合弯。深灰色零件表示两端元器件，红色零件表示障碍，铜色实体为程序生成的铜排。

## 验收结论

- SolidWorks 2024 SP5 实跑状态：`PASS`
- 5 条路线：平弯、立弯、混合弯、障碍绕行、任意旋转安装各 1 条
- 装配体：16/16 个组件解析成功
- 铜排：每条均为 1 个 SolidWorks 实体
- 工艺参数：30 x 5 mm，内弯 R8，最小直段 20 mm，障碍净距 10 mm
- 平弯中心线半径：`8 + 30 / 2 = 23 mm`
- 立弯中心线半径：`8 + 5 / 2 = 10.5 mm`
- 最大实体体积误差：`0.029699%`，低于 `0.5%` 门限
- 实测端面最大位置误差：`3.33e-13 mm`；最大方向误差：`8.54e-7 deg`
- 故意碰撞探针：检出 2 处干涉，证明检查链路有效
- 最终装配干涉：0
- 异路径复开：完整模型包复制到随机临时目录后，缺失引用 0、包外引用 0、重建和保存成功
- 自动验收：14/14 项通过

机器可读原始结果见 [`03_Evidence/V2/acceptance_report.json`](03_Evidence/V2/acceptance_report.json)。

## 交付索引

| 路径 | 用途 |
|---|---|
| `00_Readme/USAGE.md` | 打开成果、重新运行、接入自定义元器件 |
| `00_Readme/RESULTS.md` | 原图要求逐条对照和实跑数据 |
| `00_Readme/ARCHITECTURE.md` | 模块、算法、验收门禁和工程取舍 |
| `00_Readme/EXPLANATION_TO_CLIENT.md` | 可直接对面试官说明的文字和问答 |
| `00_Readme/SOURCE_NOTICE.md` | 独立实现、依赖和分发边界 |
| `01_Requirement/` | 用户提供的原始问题图片 |
| `02_Model/V2_Portable_Package/` | V2 装配体、零件、STEP、路线 JSON 和原始报告 |
| `03_Evidence/V2/` | V2 等轴测 PNG 和验收报告副本 |
| `src/BusbarAutomation.Core/` | 不依赖 SolidWorks 的路径规划核心 |
| `src/BusbarAutomation.SelfTest/` | 12 个确定性回归测试 |
| `src/BusbarAutomation.SolidWorks/` | SolidWorks COM 适配和完整演示生成器 |
| `scripts/` | 一键构建、自测和 SolidWorks 实跑脚本 |

仓库保留了 V1 模型和证据用于版本追溯；正式提交给面试方的 ZIP 只包含 V2，避免新旧结果混淆。

## 三分钟查看

1. 完整解压交付 ZIP，不要单独移动模型文件。
2. 使用 SolidWorks 2024 SP5 或更新版本打开 `02_Model/V2_Portable_Package/Busbar_Automation_V2.SLDASM`。
3. 阅读 `00_Readme/RESULTS.md`，按原图要求逐条核对。
4. 打开 `03_Evidence/V2/acceptance_report.json`，确认 `status` 为 `PASS`、14 项检查均通过、最终干涉为 0。

## 重新运行

环境要求：Windows、.NET 9 SDK、合法安装且已启动的 SolidWorks 2024。

```powershell
.\scripts\build-and-test.ps1
.\scripts\run-solidworks-demo.ps1 -OutputDirectory work\my_run
```

针对自己的元器件，编辑 `src/BusbarAutomation.SolidWorks/samples/planning-request.json`，再执行：

```powershell
$exe = '.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe'

& $exe plan `
  --input .\src\BusbarAutomation.SolidWorks\samples\planning-request.json `
  --output .\work\planned-route.json `
  --overwrite

& $exe create `
  --input .\work\planned-route.json `
  --output .\work\Planned_Busbar.SLDPRT `
  --step .\work\Planned_Busbar.step `
  --overwrite
```

完整字段和故障处理见 [`00_Readme/USAGE.md`](00_Readme/USAGE.md)。

## 准确边界

“任意两个元器件”指不依赖固定零件名称和固定世界坐标，但调用方必须提供端口定义；当前版本不会从完全未标注的几何体中猜测电气端子。路线可随元器件公共安装坐标系任意旋转，但各段仍为该坐标系内的 90 度正交方向，两端端口必须属于同一正交路由体系。障碍使用 AABB 的保守变换近似。SolidWorks 已实测端面位置和路线切向，但末端宽面在端面内的旋转姿态未独立测量。生成结果是带真实圆弧的矩形实体扫掠，不是原生钣金 `Flat-Pattern`；用于量产前仍需结合铜材、模具、回弹、折弯顺序和公差复核。
