# SolidWorks 三维铜排自动生成验证包

![原始需求](01_Requirement/original_requirement.jpg)

> 当前 `main` 基线保存已验证的交付成果和可追溯证据。历史原型曾参考一个未声明许可证的公开仓库，因此其源码和二进制未进入本仓库；后续自动化程序将在本仓库内独立实现。

本包用于验证：在满足端口标注约定的 SolidWorks 装配体中，系统能够读取两端连接点的位置、引出方向、接触面方向和组件装配变换，自动规划并生成三维铜排。

本次 SolidWorks 实跑生成 3 条铜排，分别覆盖平弯、立弯和混合弯。主报告的交付门禁为 `PASS`，SolidWorks 实体干涉数为 `0`，3 个零件和 3 个展开 DXF 均已生成。

![SolidWorks 最终等轴测成果](03_Evidence/final_iso.png)

## 快速查看

1. 完整解压 ZIP，不要单独移动装配体或零件。
2. 用 SolidWorks 2024 SP5 或可读取该版本文件的更新版本打开 [`02_Model/SolidWorks_Portable_Package/UniversalBusbarDemo_20260726_170423.SLDASM`](02_Model/SolidWorks_Portable_Package/UniversalBusbarDemo_20260726_170423.SLDASM)。
3. 查看 [`00_Readme/RESULTS.md`](00_Readme/RESULTS.md) 的需求对照和逐条结果。
4. 核对 [`03_Evidence/main_report.json`](03_Evidence/main_report.json) 中的 `deliveryAcceptance.status = PASS`、`solidWorksInterferenceCount = 0` 和空的 `generationErrors`。
5. 查看 [`02_Model/flat_patterns/`](02_Model/flat_patterns/) 中 3 个 DXF，并结合弯曲表复核。

## 内容分类

| 目录 | 内容 |
|---|---|
| `00_Readme/` | 使用说明、验收结果、对外解释和来源说明 |
| `01_Requirement/` | 用户提供的原始问题图片 |
| `02_Model/SolidWorks_Portable_Package/` | 装配体、演示夹具和 3 个铜排零件 |
| `02_Model/flat_patterns/` | 3 个按弯曲表计算的展开 DXF |
| `03_Evidence/` | 主报告、工艺报告、弯曲表、截图、运行日志和便携包清单 |

## 验收口径

最终结论以本次 live run 直接生成的 JSON 报告为准，不以截图或“文件保存成功”代替验收。门禁覆盖配对完整性、路线有效性、端点方向、端面法向、三种弯型、圆角单一扫掠、端部孔、展开文件、保存状态及 SolidWorks 实体干涉。

## 功能范围与限制

- “任意两个元器件”指不依赖固定零件名称或固定坐标，但元器件必须按约定预置连接参考点；并非从任意未标注几何体中自动识别电气端子。
- 当前版本采用 X/Y/Z 轴向正交引出和正交路径，不支持任意斜向端口。
- 本次 live 演示没有额外的非端点障碍物，主报告中 `obstacleCount = 0`；它验证了组件装配变换、端点关系和最终零实体干涉，但不应表述为已覆盖所有复杂柜内避障场景。
- 铜排零件是带真实圆角的矩形实体扫掠，不是 SolidWorks 原生钣金件。
- DXF 是依据 R8、K 因子和弯曲表计算得到的展开条带，不是 SolidWorks 原生 `Flat-Pattern` 导出。
- 30x5 mm、R8、K=0.47、孔径和展开数据属于本次演示参数。投产前必须由制造方结合铜材牌号、模具、回弹、折弯顺序和公差复核。
- SolidWorks 文件通常不向旧版本兼容；SolidWorks 2023 及更早版本不能直接打开本包原生模型。
