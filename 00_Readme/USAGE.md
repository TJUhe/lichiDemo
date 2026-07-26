# 使用说明

## 一、直接查看最终成果

1. 将交付 ZIP 完整解压到较短的本地路径，例如 `D:\BusbarAutomation`。
2. 保持 `02_Model/Portable_Package/` 内文件的相对位置不变。
3. 使用 SolidWorks 2024 SP5 或更新版本打开 `02_Model/Portable_Package/Busbar_Automation.SLDASM`。
4. 执行“重建”和“缩放到适合”，切换到等轴测视图。
5. 装配树应解析 16 个组件实例：5 个铜排、10 个端子实例和 1 个障碍实例。

无需运行代码也可以查看模型。没有 SolidWorks 时，可用任意 STEP 查看器打开 `02_Model/STEP/` 中 5 个 `.stp` 文件，但这些中性格式文件不包含完整装配关系和验收报告。

## 二、文件怎么读

| 文件 | 内容 |
|---|---|
| `Busbar_Automation.SLDASM` | 推荐首先打开的完整装配体 |
| `Busbar_01_Horizontal.SLDPRT` | 平弯铜排 |
| `Busbar_02_Vertical.SLDPRT` | 立弯铜排，装配中带 12 度旋转和位移 |
| `Busbar_03_Mixed.SLDPRT` | 平弯与立弯组合的混合弯铜排 |
| `Busbar_04_Obstacle_Detour.SLDPRT` | 绕过真实红色障碍组件的铜排 |
| `Busbar_05_Arbitrary_Frame.SLDPRT` | 在非全局轴向公共安装坐标系中生成的混合弯铜排 |
| `Terminal_Component.SLDPRT` | 两端元器件的演示替身，装配中复用 10 次 |
| `Blocking_Component.SLDPRT` | 障碍组件 |
| `Busbar_*.json` | 实际生成各零件所用的中心线路线和截面参数 |
| `02_Model/STEP/Busbar_*.stp` | 集中存放、便于跨 CAD 软件查看的中性格式 |
| `acceptance_report.json` | SolidWorks 实跑自动生成的机器可读验收记录 |

装配总览、验证联系表、20 张分项证据面板、图片索引、图像清单和报告副本位于 `03_Evidence/Final/`。原始需求截图仅在仓库中用于追溯，不进入正式交付 ZIP。

中性格式模型集中位于 `02_Model/STEP/`。每个 STEP 文件与 `03_Evidence/Final/validation_images/` 中 4 张图片使用相同模型名前缀，可直接按名称对应。

## 三、核对验收证据

打开 `03_Evidence/Final/acceptance_report.json`，检查：

- `status` 为 `PASS`
- `acceptanceChecks` 共 14 项且 `passed` 均为 `true`
- `outputs.resolvedComponentCount` 为 `16`
- `outputs.portableReopen.relocatedPackageAudit` 为 `true`
- `outputs.portableReopen.missingReferenceCount` 为 `0`
- `outputs.portableReopen.outsidePackageReferenceCount` 为 `0`
- `outputs.portableReopen.interferenceCount` 为 `0`
- 5 条 `routes` 均为 `solidBodyCount = 1`
- 所有 `volumeErrorPercent` 小于 `0.5`
- 所有 `maximumEndpointPositionErrorMm` 不大于 `0.01`
- 所有 `maximumEndpointDirectionErrorDegrees` 不大于 `0.01`
- `interferenceValidation.collisionProbe.count` 大于 `0`
- `interferenceValidation.finalState.count` 为 `0`

异路径复开记录中的 `openWarningCode = 32` 对应 SolidWorks 的 `swFileLoadWarning_NeedsRegen`。自动化已经把完整模型包复制到随机临时目录，在新路径复开后执行解析、强制重建和保存，并再次确认无缺失引用、包外引用和实体干涉，所以它不是“文件打不开”或“引用丢失”。

## 四、从源码重新验证

前提：Windows、.NET 9 SDK、SolidWorks 2024 x64。Interop 引用从本机 SolidWorks 安装目录读取，不随仓库分发。

先运行离线构建和核心回归测试：

```powershell
.\scripts\build-and-test.ps1
```

预期结果包含：

```text
PASS  Horizontal bend classification
PASS  Vertical bend classification
PASS  Mixed bend classification
PASS  Inflated AABB obstacle detour
PASS  Rotated and translated assembly transform
PASS  Arbitrarily rotated common routing frame
PASS  Insufficient routing space failure
PASS  Short straight route bypasses fixed leads
PASS  Rounded arc obstacle collision
PASS  Self-overlapping rounded path rejection
PASS  Rounded centerline length
PASS  Search state limit
Result: 12/12 passed
```

然后启动 SolidWorks，运行完整装配演示：

```powershell
.\scripts\run-solidworks-demo.ps1 `
  -OutputDirectory work\final `
  -Overwrite `
  -DiscardOpenTargetChanges
```

程序会连接当前运行中的 SolidWorks，生成 5 条铜排和装配体，执行碰撞探针、最终干涉检查和迁移新路径复开审计，并把最终装配留在 SolidWorks 中。

## 五、用于自己的两个元器件

复制并编辑 `src/BusbarAutomation.SolidWorks/samples/planning-request.json`。主要字段如下：

| 字段 | 含义 | 单位 |
|---|---|---|
| `startPort/endPort.localPositionMm` | 连接点在组件局部坐标系中的位置 | mm |
| `localOutwardDirection` | 铜排离开端口的方向 | 单位向量 |
| `localWideFaceNormal` | 端口处铜排宽面的法向 | 单位向量 |
| `assemblyTransform.rowMajor` | 组件局部坐标到装配坐标的刚性 4 x 4 变换 | 平移为 mm |
| `section.widthMm/thicknessMm` | 铜排截面 | mm |
| `rules.minimumStraightLengthMm` | 弯曲前后所需最小直段 | mm |
| `rules.innerBendRadiusMm` | 工艺内弯半径 | mm |
| `rules.obstacleClearanceMm` | 铜排实体到障碍的目标净距 | mm |
| `rules.maximumGridNodes/maximumSearchStates` | 网格和搜索状态资源上限 | 个数 |
| `obstacles` | 装配坐标中的障碍 AABB 列表 | mm |
| `routingEnvelope` | 可选的允许布线路由包络 | mm |

端口方向必须与自身宽面法向垂直。规划器会从起始端口建立公共正交路由坐标系，所以该坐标系可以相对装配体 X/Y/Z 任意旋转；终点端口方向和法向仍需与该公共坐标系的某个轴平行。变换必须是无缩放、无剪切的刚性变换。完整任意旋转示例见 `src/BusbarAutomation.SolidWorks/samples/planning-request-arbitrary-frame.json`。

规划、离线校验和建模命令：

```powershell
$exe = '.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe'

& $exe plan `
  --input .\src\BusbarAutomation.SolidWorks\samples\planning-request.json `
  --output .\work\planned-route.json `
  --overwrite

& $exe validate --input .\work\planned-route.json

& $exe create `
  --input .\work\planned-route.json `
  --output .\work\Planned_Busbar.SLDPRT `
  --step .\work\Planned_Busbar.step `
  --preview .\work\Planned_Busbar.bmp `
  --overwrite
```

`plan` 和 `validate` 不需要启动 SolidWorks；`create`、`probe`、`create-demo-assembly` 和 `documents` 需要 SolidWorks 正在运行。

重复覆盖完整演示时，程序默认拒绝关闭有未保存修改的同名目标文档。只有在确认这些修改可以丢弃时，才同时使用 `--overwrite --discard-open-target-changes`，或在脚本中使用 `-Overwrite -DiscardOpenTargetChanges`。

## 六、常见问题

**提示文件需要重建**：执行强制重建后保存。交付报告已验证该流程成功。

**提示缺失引用**：确认整个 ZIP 已完整解压，且没有只移动 `.SLDASM`。所有引用应位于同一个 `Portable_Package` 目录。

**构建找不到 Interop DLL**：确认安装的是 SolidWorks 2024 x64；非标准安装路径可按 `src/BusbarAutomation.SolidWorks/README.md` 传入 `SolidWorksInstallDir`。

**规划返回 `InsufficientRoutingSpace`**：扩大 `routingEnvelope`、移动障碍或元器件，或调整经制造方确认的最小直段、半径和净距。程序会显式失败，不会强行生成穿透或不可弯曲路线。

**能否直接下料**：不能仅凭本原型直接投产。它生成可编辑的实体和 STEP，不提供原生钣金展开；展开补偿、孔、端部造型、公差和折弯顺序应由实际制造工艺补齐。
