# 需求验证证据矩阵

本页把题目中的每项要求对应到具体案例、算法机制、SolidWorks 实测门禁、中性格式模型和四个标准视图。最终装配体为 [`Busbar_Automation.SLDASM`](../../02_Model/Portable_Package/Busbar_Automation.SLDASM)，机器可读结论以 [`acceptance_report.json`](acceptance_report.json) 为准；图像与输入哈希见 [`validation_manifest.json`](validation_manifest.json)，逐项结果说明见 [`00_Readme/RESULTS.md`](../../00_Readme/RESULTS.md)。

正式证据集包含 22 张 PNG：20 张分项证据面板、1 张将 20 个视图集中展示的 [`validation_contact_sheet.png`](validation_contact_sheet.png)，以及 1 张显示五组案例整体装配关系的 [`final_iso.png`](final_iso.png)。“20 张验证图”专指分项面板，不包含这两张总览图。

[![20 个验证视图联系表](validation_contact_sheet.png)](validation_contact_sheet.png)

## 图像来源与可追溯性

每张验证图分两步形成：

1. 基础 CAD 画面由正在运行的 SolidWorks 2024 SP5 直接导出。程序从最终装配体逐组隔离一个铜排、两端端子及该案例需要的障碍组件，依次切换等轴测、前视、俯视和右视并执行缩放到适合。基础画面不是重建的渲染替代图。
2. 证据面板由确定性脚本生成。脚本读取同目录的 `acceptance_report.json`，按案例键提取弯型、逐弯半径、路径点、实体数、体积误差、端面位置误差、端面切向误差、组件解析、迁移复开和干涉结果，再把这些文字与哈希标识排版到 SolidWorks 基础画面之外。

这条流程不使用生成式图片模型，也不对铜排、端子或障碍的 CAD 画面进行生成、补形或美化。图上的数值不是人工抄写；它们来自验收报告并由脚本确定性叠加。每张证据面板还保留对应 STEP、原始 SolidWorks 画面和验收报告的哈希前缀；完整哈希记录在 `validation_manifest.json` 中。

## 需求到证据

| 题目要求 | 对应案例 | 算法机制 | 实测门禁 | STEP | 四视图 |
|---|---|---|---|---|---|
| 任意两个三维元器件之间自动绘制 | 全部案例；`Busbar_05_Arbitrary_Frame` 重点证明非全局轴向输入 | 通用 JSON 端口契约输入局部连接点、引出方向、宽面法向和刚性 4 x 4 装配变换；规划器不依赖固定零件名或固定世界坐标 | `route-count`、`component-resolution`、`endpoint-face-geometry` 均通过；共 5 条路线、16/16 组件解析 | [任意安装关系](../../02_Model/STEP/Busbar_05_Arbitrary_Frame.stp) | [等轴测](validation_images/Busbar_05_Arbitrary_Frame_Isometric.png) / [前视](validation_images/Busbar_05_Arbitrary_Frame_Front.png) / [俯视](validation_images/Busbar_05_Arbitrary_Frame_Top.png) / [右视](validation_images/Busbar_05_Arbitrary_Frame_Right.png) |
| 根据两端连接点的位置和方向 | 全部案例；`Busbar_03_Mixed` 展示三维终点关系 | 端口由组件局部坐标变换到装配坐标；路线首末段服从端口引出方向，构造完成后从 SolidWorks BRep 读取实际端面位置和法向，校核位置与路线切向 | 最大端面位置误差 `3.330669e-13 mm`，最大端面切向误差 `8.537736e-7 deg`，均低于 `0.01` 门限 | [混合弯](../../02_Model/STEP/Busbar_03_Mixed.stp) | [等轴测](validation_images/Busbar_03_Mixed_Isometric.png) / [前视](validation_images/Busbar_03_Mixed_Front.png) / [俯视](validation_images/Busbar_03_Mixed_Top.png) / [右视](validation_images/Busbar_03_Mixed_Right.png) |
| 考虑元器件安装关系 | `Busbar_02_Vertical`、`Busbar_05_Arbitrary_Frame` | 支持旋转和平移的刚性装配变换；公共正交路由坐标系可相对全局 X/Y/Z 任意旋转 | `component-transforms` 与 `arbitrary-routing-frame` 均通过；任意安装案例最大端面位置误差 `5.594315e-14 mm` | [立弯安装变换](../../02_Model/STEP/Busbar_02_Vertical.stp)、[任意安装关系](../../02_Model/STEP/Busbar_05_Arbitrary_Frame.stp) | [立弯四视图](#案例-2立弯与安装变换) / [任意安装四视图](#案例-5任意旋转安装坐标系) |
| 自动生成满足工艺要求的三维路径 | `Busbar_04_Obstacle_Detour` 及全部弯曲案例 | 应用最小直段、内弯半径和净距规则；按截面半对角线与净距膨胀障碍 AABB，搜索后再对真实圆弧做碰撞和自重叠检查；不满足约束时显式失败 | 体积误差最大 `0.029699%`，低于 `0.5%`；故意碰撞探针检出 2 处，最终实体干涉为 0 | [障碍绕行](../../02_Model/STEP/Busbar_04_Obstacle_Detour.stp) | [等轴测](validation_images/Busbar_04_Obstacle_Detour_Isometric.png) / [前视](validation_images/Busbar_04_Obstacle_Detour_Front.png) / [俯视](validation_images/Busbar_04_Obstacle_Detour_Top.png) / [右视](validation_images/Busbar_04_Obstacle_Detour_Right.png) |
| 支持平弯 | `Busbar_01_Horizontal` | 根据转弯轴与宽面法向判定平弯；演示参数的中心线半径为 `内弯 R8 + 宽度 30/2 = R23` | `horizontal-bend` 通过；1 个实体；体积误差 `1.672357e-14%`；端面误差为 0 | [平弯](../../02_Model/STEP/Busbar_01_Horizontal.stp) | [等轴测](validation_images/Busbar_01_Horizontal_Isometric.png) / [前视](validation_images/Busbar_01_Horizontal_Front.png) / [俯视](validation_images/Busbar_01_Horizontal_Top.png) / [右视](validation_images/Busbar_01_Horizontal_Right.png) |
| 支持立弯 | `Busbar_02_Vertical` | 根据转弯轴与宽面法向判定立弯；演示参数的中心线半径为 `内弯 R8 + 厚度 5/2 = R10.5` | `vertical-bend` 通过；1 个实体；体积误差 `1.639789e-14%`；最大端面位置误差 `2.775558e-14 mm` | [立弯](../../02_Model/STEP/Busbar_02_Vertical.stp) | [等轴测](validation_images/Busbar_02_Vertical_Isometric.png) / [前视](validation_images/Busbar_02_Vertical_Front.png) / [俯视](validation_images/Busbar_02_Vertical_Top.png) / [右视](validation_images/Busbar_02_Vertical_Right.png) |
| 支持平弯与立弯组合的混合弯 | `Busbar_03_Mixed`、`Busbar_05_Arbitrary_Frame` | 搜索状态携带宽面法向，逐弯分类并分别写入 R23 与 R10.5；SolidWorks 用一条含相切圆弧的 3D 中心线生成单实体扫掠 | `mixed-bend` 通过；两条混合弯均为单实体，体积误差分别为 `0.028968%` 和 `0.029699%` | [混合弯](../../02_Model/STEP/Busbar_03_Mixed.stp)、[任意安装混合弯](../../02_Model/STEP/Busbar_05_Arbitrary_Frame.stp) | [标准混合弯四视图](#案例-3平弯与立弯组合) / [任意安装混合弯四视图](#案例-5任意旋转安装坐标系) |

“任意”在这里指不绑定固定模型名称和固定世界坐标，前提是调用方明确给出两个端口；当前实现不会从未标注的任意几何体中猜测电气端子。公共路由坐标系可以全局任意旋转，但路径段仍限定为该公共坐标系内的 90 度正交方向。

## 案例实测数据

下表数值直接来自 `acceptance_report.json`，近零科学计数值保留报告精度，没有人为改写成绝对零。

| 案例 | 弯型与中心线半径 | 路径点 | 实体数 | 体积误差 | 最大端面位置误差 | 最大端面切向误差 |
|---|---|---:|---:|---:|---:|---:|
| `Busbar_01_Horizontal` | 平弯 R23 | 3 | 1 | `1.672357e-14%` | `0 mm` | `0 deg` |
| `Busbar_02_Vertical` | 立弯 R10.5 | 3 | 1 | `1.639789e-14%` | `2.775558e-14 mm` | `0 deg` |
| `Busbar_03_Mixed` | 平弯 R23 + 立弯 R10.5 | 4 | 1 | `0.028968%` | `3.330669e-13 mm` | `0 deg` |
| `Busbar_04_Obstacle_Detour` | 立弯 R10.5 x 4 | 6 | 1 | `5.799864e-14%` | `0 mm` | `0 deg` |
| `Busbar_05_Arbitrary_Frame` | 平弯 R23 + 立弯 R10.5 | 4 | 1 | `0.029699%` | `5.594315e-14 mm` | `8.537736e-7 deg` |

## 装配与交付门禁

| 门禁 | 实跑结果 | 作用 |
|---|---:|---|
| 自动验收 | 14/14 通过 | 把路线存在性、弯型、实体、体积、端面、变换、干涉和便携性纳入同一报告 |
| 组件解析 | 16/16 | 5 个铜排、10 个端子实例和 1 个障碍实例均解析 |
| 单实体 | 5/5 | 每条铜排恰好一个 SolidWorks 实体 |
| 体积误差 | 最大 `0.029699%` | 对比实测实体体积与圆角中心线理论体积，门限为 `0.5%` |
| 端面几何 | 位置与切向均通过 | 从生成后的 SolidWorks BRep 读取，不只校验输入 JSON |
| 干涉检测正向探针 | 检出 2 处 | 先制造可预测碰撞，排除“检测链路未执行却返回 0”的假通过 |
| 最终实体干涉 | 0 | 恢复最终位置后由 SolidWorks 干涉 API 检查 |
| 迁移新路径复开 | 通过 | 随机临时路径复开后，缺失引用 0、包外引用 0、重建和保存成功 |

这些门禁体现的工程优势不是案例数量，而是可追溯链路：端口输入经过可离线测试的规划 Core 生成路线，SolidWorks 适配层生成真实实体，随后由 BRep、体积、干涉和迁移复开检查验证，STEP、原生模型、报告与验证图再按同名案例对应。失败条件也以明确错误返回，而不是勉强生成穿透或不可弯曲的结果。

## 四视图证据

点击任意图片可查看原始分辨率的验证面板。

### 案例 1：平弯

| 等轴测 | 前视 | 俯视 | 右视 |
|---|---|---|---|
| [![平弯等轴测](validation_images/Busbar_01_Horizontal_Isometric.png)](validation_images/Busbar_01_Horizontal_Isometric.png) | [![平弯前视](validation_images/Busbar_01_Horizontal_Front.png)](validation_images/Busbar_01_Horizontal_Front.png) | [![平弯俯视](validation_images/Busbar_01_Horizontal_Top.png)](validation_images/Busbar_01_Horizontal_Top.png) | [![平弯右视](validation_images/Busbar_01_Horizontal_Right.png)](validation_images/Busbar_01_Horizontal_Right.png) |

### 案例 2：立弯与安装变换

| 等轴测 | 前视 | 俯视 | 右视 |
|---|---|---|---|
| [![立弯等轴测](validation_images/Busbar_02_Vertical_Isometric.png)](validation_images/Busbar_02_Vertical_Isometric.png) | [![立弯前视](validation_images/Busbar_02_Vertical_Front.png)](validation_images/Busbar_02_Vertical_Front.png) | [![立弯俯视](validation_images/Busbar_02_Vertical_Top.png)](validation_images/Busbar_02_Vertical_Top.png) | [![立弯右视](validation_images/Busbar_02_Vertical_Right.png)](validation_images/Busbar_02_Vertical_Right.png) |

### 案例 3：平弯与立弯组合

| 等轴测 | 前视 | 俯视 | 右视 |
|---|---|---|---|
| [![混合弯等轴测](validation_images/Busbar_03_Mixed_Isometric.png)](validation_images/Busbar_03_Mixed_Isometric.png) | [![混合弯前视](validation_images/Busbar_03_Mixed_Front.png)](validation_images/Busbar_03_Mixed_Front.png) | [![混合弯俯视](validation_images/Busbar_03_Mixed_Top.png)](validation_images/Busbar_03_Mixed_Top.png) | [![混合弯右视](validation_images/Busbar_03_Mixed_Right.png)](validation_images/Busbar_03_Mixed_Right.png) |

### 案例 4：障碍感知绕行

| 等轴测 | 前视 | 俯视 | 右视 |
|---|---|---|---|
| [![障碍绕行等轴测](validation_images/Busbar_04_Obstacle_Detour_Isometric.png)](validation_images/Busbar_04_Obstacle_Detour_Isometric.png) | [![障碍绕行前视](validation_images/Busbar_04_Obstacle_Detour_Front.png)](validation_images/Busbar_04_Obstacle_Detour_Front.png) | [![障碍绕行俯视](validation_images/Busbar_04_Obstacle_Detour_Top.png)](validation_images/Busbar_04_Obstacle_Detour_Top.png) | [![障碍绕行右视](validation_images/Busbar_04_Obstacle_Detour_Right.png)](validation_images/Busbar_04_Obstacle_Detour_Right.png) |

### 案例 5：任意旋转安装坐标系

| 等轴测 | 前视 | 俯视 | 右视 |
|---|---|---|---|
| [![任意安装等轴测](validation_images/Busbar_05_Arbitrary_Frame_Isometric.png)](validation_images/Busbar_05_Arbitrary_Frame_Isometric.png) | [![任意安装前视](validation_images/Busbar_05_Arbitrary_Frame_Front.png)](validation_images/Busbar_05_Arbitrary_Frame_Front.png) | [![任意安装俯视](validation_images/Busbar_05_Arbitrary_Frame_Top.png)](validation_images/Busbar_05_Arbitrary_Frame_Top.png) | [![任意安装右视](validation_images/Busbar_05_Arbitrary_Frame_Right.png)](validation_images/Busbar_05_Arbitrary_Frame_Right.png) |

## 当前边界

1. 两端元器件必须提供端口位置、引出方向、宽面法向和刚性装配变换；当前不从未标注几何体自动识别电气端子。
2. 两个端口必须兼容同一公共正交路由坐标系。该坐标系可相对全局坐标任意旋转，但路径段仍是其局部 X/Y/Z 方向。
3. 障碍规划使用保守 AABB 表示。复杂曲面可在生产实现中替换为 OBB、网格或更精细的碰撞表示。
4. SolidWorks 门禁实测端面连接位置和路线切向；末端宽面在端面内的旋转姿态尚未独立测量。
5. 输出是带真实圆弧的矩形实体扫掠和 STEP，不是原生钣金特征或 `Flat-Pattern`。
6. 30 x 5 mm、内弯 R8、最小直段 20 mm 和净距 10 mm 是演示参数；量产仍需材料、模具、回弹、孔与端部工艺、折弯顺序和公差规则。
