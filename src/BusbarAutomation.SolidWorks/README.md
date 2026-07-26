# SolidWorks 适配器

本项目是面向 SolidWorks 2024 的 .NET 9 Windows x64 命令行适配器。程序连接已经启动的 SolidWorks，根据三维正交中心线生成矩形截面的单实体扫掠，保存可编辑的 `.SLDPRT`，并可导出 STEP。

`plan` 和 `plan-demo` 直接调用 `BusbarAutomation.Core`，把端口坐标、装配变换、工艺约束和障碍物转换为建模 JSON，再由同一程序的 `create` 命令建模。每个弯角独立计算中心线半径：平弯采用 `内弯半径 + 宽度 / 2`，立弯采用 `内弯半径 + 厚度 / 2`。

项目只引用本机已安装的 SolidWorks Interop 程序集。构建时相关 DLL 会复制到已忽略的 `bin` 目录，不纳入仓库，也不随交付包分发。

## 构建

在安装 .NET 9 SDK 的 PowerShell 中执行：

```powershell
dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj -c Release
```

项目默认从注册表读取 SolidWorks 2024 安装目录。非标准安装可显式指定：

```powershell
dotnet build .\src\BusbarAutomation.SolidWorks\BusbarAutomation.SolidWorks.csproj -c Release `
  -p:SolidWorksInstallDir="D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"
```

## 运行

先启动 SolidWorks 2024，等待主窗口完成加载，再检查 COM 连接和当前文档：

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe probe
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe documents
```

以下命令一次生成完整验收装配：5 条铜排、10 个端子实例、1 个实际障碍组件、STEP、等轴测预览和 JSON 验收报告。程序会先布置一次故意碰撞，确认干涉检测链路有效；恢复最终位置后再检查干涉为 0。随后把模型包复制到随机临时路径复开，检查外部引用和便携性。

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe create-demo-assembly `
  --output-dir .\work\final
```

重复覆盖时，如果同名目标文档仍在 SolidWorks 中打开，程序默认保护未保存修改。只有确认这些修改可以丢弃时，才同时增加 `--overwrite` 和 `--discard-open-target-changes`。

自定义元器件可从 `samples/planning-request.json` 开始修改。`samples/planning-request-arbitrary-frame.json` 是多轴旋转安装坐标系示例。输入文件包括两端端口的组件局部坐标、各组件的刚性装配变换、铜排截面、工艺规则、可选 AABB 障碍和可选路由包络。

规划和校验不需要启动 SolidWorks：

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe plan `
  --input .\src\BusbarAutomation.SolidWorks\samples\planning-request.json `
  --output .\work\planned-route.json `
  --overwrite

.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe validate `
  --input .\work\planned-route.json
```

也可以先生成一个混合弯演示路线，再创建零件和 STEP：

```powershell
.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe plan-demo `
  --scenario mixed `
  --output .\mixed-core.json `
  --overwrite

.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe validate `
  --input .\mixed-core.json

.\src\BusbarAutomation.SolidWorks\bin\Release\net9.0-windows\BusbarAutomation.SolidWorks.exe create `
  --input .\mixed-core.json `
  --output .\work\Busbar_Mixed_Demo.SLDPRT `
  --step .\work\Busbar_Mixed_Demo.step `
  --preview .\work\Busbar_Mixed_Demo.bmp `
  --overwrite
```

生成后的零件或装配体会保留在 SolidWorks 中，便于直接检查。`plan-demo` 支持 `horizontal`、`vertical`、`mixed`、`obstacle` 和 `arbitrary`。其中 `arbitrary` 用于验证不与全局 X/Y/Z 对齐的公共正交路由坐标系。

`plan`、`plan-demo` 和 `validate` 可离线运行；`probe`、`documents`、`create`、`create-demo-assembly` 和 `capture-validation-images` 需要已启动的 SolidWorks。

建模完成后，程序要求 SolidWorks 恰好返回 1 个实体，并校验实测体积与 `宽度 x 厚度 x 圆角后中心线长度` 的误差不超过 0.5%。端面位置误差和端面切向误差门限分别为 0.01 mm 和 0.01 度。

## 输入约定

完整规划输入见 `samples/planning-request.json`。`assemblyTransform.rowMajor` 使用 Core 的列向量约定：左上角 3 x 3 为旋转矩阵，第 4 列为平移，最后一行为 `0, 0, 0, 1`。位置、平移和尺寸单位均为毫米，方向与法向为无量纲单位向量。

`widthMm` 和 `thicknessMm` 默认值为 30 和 5；`centerlineRadiusMm` 默认值为 20。旧格式 JSON 可以继续使用统一半径。Core 新生成的 JSON 会提供 `bendCenterlineRadiiMm`，数组长度与保留弯角数一致，并优先于统一半径。

`startWideFaceNormal` 是可选的单位向量，必须与首段垂直，用来确定起始矩形截面的宽面方向。Core 生成的请求会始终提供该字段；旧格式缺失时沿用自动定向。

所有保留弯角都必须属于同一个公共正交路由坐标系中的 90 度转向，但该坐标系可相对全局 X/Y/Z 任意旋转。每段直线必须有足够长度容纳相邻圆弧。程序会合并同向共线点，并明确拒绝重复点和 180 度回折。

`centerlineRadiusMm` 表示扫掠路径的中心线圆角半径，不是钣金内弯半径。输出为包含可编辑三维路径草图和截面草图的真实实体扫掠，不是原生钣金特征，也不提供 `Flat-Pattern`。

适配器按 `startWideFaceNormal` 固定起始截面方向，后续三维圆弧由 SolidWorks `FollowPath` 搬运截面。当前验收已测量末端位置和路线切向，但尚未独立测量混合弯后宽面在端面内的旋转姿态；生产插件需要增加端子坐标框架并单独设置该门禁。
