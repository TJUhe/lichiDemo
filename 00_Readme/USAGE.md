# 使用说明

## 一、查看最终成果

1. 将 ZIP 完整解压到较短的本地路径，例如 `D:\BusbarDelivery`。
2. 使用 SolidWorks 2024 SP5 或可读取该版本文件的更新版本，保持目录结构不变，打开 `02_Model/SolidWorks_Portable_Package/UniversalBusbarDemo_20260726_170423.SLDASM`。SolidWorks 2023 及更早版本不能直接打开本包原生模型。
3. 在 SolidWorks 中切换到等轴测并执行“缩放到适合”，查看 3 条铜排和两端夹具的安装关系。
4. 展开装配树，确认以下 3 个铜排零件均已解析：
   - `UBB_A_planar_5x30_20260726_170452.SLDPRT`
   - `UBB_B_vertical_5x30_20260726_170502.SLDPRT`
   - `UBB_C_mixed_5x30_20260726_170512.SLDPRT`

若打开时出现缺失引用，不应继续把该副本作为“便携包验证通过”的证据。先确认 ZIP 是否完整解压，并在 `02_Model/SolidWorks_Portable_Package/` 内查找引用文件。

## 二、核对验收证据

打开 `03_Evidence/main_report.json`，确认：

- `deliveryAcceptance.status` 为 `PASS`
- 15 项 `checks` 的 `passed` 均为 `true`
- `requestedRouteCount` 和 `generatedPartCount` 均为 `3`
- `solidWorksInterferenceCount` 为 `0`
- `solidWorksInterferenceDetailsComplete` 为 `true`
- `generationErrors` 为空
- 3 条路线分别为 `Horizontal`、`Vertical`、`Mixed`
- 每条路线的 `endpointDirectionsSatisfied` 和 `endpointNormalsSatisfied` 均为 `true`

工艺数据见 `03_Evidence/busbar_process_report.json` 和 `03_Evidence/busbar_bend_table.csv`。最终等轴测图见 `03_Evidence/final_iso.png`。

## 三、查看展开 DXF

`02_Model/flat_patterns/` 中包含：

- `UBB_A_planar_5x30_20260726_170452_developed.dxf`
- `UBB_B_vertical_5x30_20260726_170502_developed.dxf`
- `UBB_C_mixed_5x30_20260726_170512_developed.dxf`

DXF 中的外轮廓为计算展开条带，弯线图层区分平弯和立弯。它们不是 SolidWorks 原生钣金 `Flat-Pattern`，不得在未复核材料、模具、回弹和折弯顺序的情况下直接下料投产。

## 四、其他装配体的端口约定

如需将同一流程应用到其他装配体，元器件需预置 SolidWorks 参考点：

- 输出端命名为 `<网络>_OUT`，例如 `A_OUT`
- 输入端命名为 `<网络>_IN`，例如 `A_IN`
- 可在参考点特征属性中设置 `BUSBAR_DIRECTION=x,y,z`
- 未设置方向属性时，`OUT` 默认使用零件本地 `0,-1,0`，`IN` 默认使用本地 `0,1,0`
- 当前版本要求引出方向与装配坐标轴平行

自动配对按相同网络名连接 `OUT` 和 `IN`。也可使用显式配对文件：

```text
# 铜排名|起点端口ID|终点端口ID
UBB_Custom|Source-1.A_OUT|Target-1.A_IN
```

对现有 `.SLDASM` 执行自动生成会修改并保存装配体，必须先制作副本或备份。对外验收包的主要用途是查看成果和证据；重新运行自动化还需要另行提供、且已确认分发授权的程序或源码，以及合法安装的 SolidWorks 环境。
