# 来源与分发说明

## 当前实现

`src/BusbarAutomation.Core`、`src/BusbarAutomation.SelfTest`、`src/BusbarAutomation.SolidWorks` 和 `scripts` 中的源码为本次任务独立实现。最终演示端子、障碍、铜排和装配体也由该实现和本机 SolidWorks 自动生成。

当前源码没有复制历史原型 `universal_busbar` 的 `Program.cs`、`BusbarFramework.cs` 或二进制内容，也没有包含旧第三方样例零件。

## 随交付包提供

- C# 源码、解决方案和 PowerShell 运行脚本
- SolidWorks 装配体、零件和 STEP 导出
- 路线 JSON、验收报告、装配总览、验证联系表、图像清单和 20 张分项证据面板
- 使用、结果、架构和面试说明文档

## 不分发

- SolidWorks Interop DLL 或其他 Dassault Systèmes 专有组件
- 编译后的 DLL、EXE、`bin/`、`obj/` 和 IDE 缓存
- 无明确许可证的第三方源码、二进制和样例 CAD
- 历史失败模型、调试输出、临时锁文件和 `work/`
- 用户提供的原始需求截图；该图片仅在仓库中用于需求追溯

构建时，项目从用户合法安装的 SolidWorks 2024 目录引用 Interop DLL；这些 DLL 只会复制到被 Git 忽略的本机 `bin` 目录，不进入仓库或交付 ZIP。打开原生模型同样需要合法安装的 SolidWorks。SolidWorks、其文件格式和互操作组件的权利归相应权利人所有。

## 历史调研记录

早期调研曾检查 GitHub 仓库 `Tleide/solidworks-busbar-automation`，记录提交为 `bde950964dbf7874810e3a5213c58963778fca08`。审查时未发现该仓库提供 LICENSE，因此其源码、二进制和样例 CAD 不应被默认为可再分发或商用。正式交付明确排除了这些内容。

仓库中保留的历史 CAD 和验收证据仅用于版本追溯，不包含上述第三方源码或二进制；正式面试 ZIP 只收录当前成果。

本说明用于工程来源追溯，不构成法律意见，也不扩大任何第三方许可。仓库未附单独开源许可证时，不应推定获得额外的复制、修改或再分发授权。
