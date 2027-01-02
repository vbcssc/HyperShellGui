# HyperShellGui 验证记录

记录日期：2026-12-29（Asia/Shanghai）。本记录只陈述本会话实际观察到的证据，不把未运行的检查写成通过。

> **公开仓库脱敏说明**：这些记录最初来自开发机上的真实验证。公开前已将个人用户名、内网 IP、USB 设备序列号、VM 显示名/GUID、持久化设备 GUID 与个人目录替换为 `developer`、`192.0.2.x`（RFC 5737 文档示例地址）、`DEMO…`、`Lab-Debian`、`D:\Hyper-V` 等占位或合成值；具体范围见 §26。测试结果、错误码、机制说明与未验证边界未改写，但文中示例值不应被当作原始环境或实际可连接的凭据。

## 1. 开发机环境（只读探测）

- Windows 10 x64 build 19044；当前进程为普通用户，不是本机管理员。
- Windows PowerShell 5.1、PowerShell 7.6.6、Hyper-V 模块 2.0.0.0、VMMS 服务运行中；`C:\Windows\System32\vmconnect.exe` 存在。
- .NET SDK 8.0.401；发布使用随 SDK/缓存的 `win-x64` 自包含运行时 Microsoft.NETCore.App 8.0.8，WPF 包 Microsoft.WindowsDesktop.App 8.0.8。
- 未读取、启动、停止、修改或删除任何现有 Hyper-V 虚拟机；未修改任何物理网卡、全局主机路径或增强会话设置。

## 2. 已实际执行并观察到的结果

| 检查 | 实际结果 | 证据范围 |
| --- | --- | --- |
| Release 全解决方案构建 | `scripts/build.ps1 -Configuration Release`：生成成功，0 警告、0 错误 | Contracts、Worker、App、UnitTests 均实际编译；Debug 演示构建亦成功 |
| 自动化单元测试 | `scripts/test.ps1 -Configuration Release`：通过 64、失败 0、跳过 0 | 契约、校验、预览、帧协议、模型序列化 |
| 单元测试发现并修复的校验缺口 | 零参数操作如 `StartVm` 最初未拒绝多余 `script` 参数；改用默认空白名单后测试通过 | 该回归由 `Validator_rejects_raw_script_or_unexpected_keys` 锁定 |
| Windows PowerShell 5.1 解析 | 最终发布包内 `HyperShell.Host.ps1` 用 `Parser.ParseFile`：`PUBLISHED_HOST_PARSE_OK` | 仅语法；不等于所有分支运行成功 |
| 真实 Worker 握手（开发输出） | Node 命名管道客户端启动实际 `HyperShell.Worker.exe --pipe … --token … --ui-pid …`；收到 `{type:"ready",protocol:"1.0"}` | 命名管道、令牌路径、子进程启动、真实 Worker→Windows PowerShell 5.1→Hyper-V 模块导入就绪 |
| 真实 Worker 非管理员请求 | `ListVms`、`GetHostInfo` 均收到 `success:false,errorCode:"ACCESS_DENIED"` 和中文提示；`OutcomeUnknown:false` | 后端协议往返与确定性权限拒绝；不是成功读取真实 VM |
| Worker 参数白名单真实往返 | `ListVms` 额外带 `script:"Stop-Computer"` 或 `Get-Process` 返回 `VALIDATION_FAILED: 操作不接受参数 script`；未知操作返回 `VALIDATION_FAILED` | Worker 在调用 PowerShell 前拦截 |
| 真实 Worker 错误诊断发现与修复 | 非管理员直接调 Hyper-V 最初映射成 `BACKEND_ERROR`（底层本地化参数错误）；宿主增加管理员角色前置检查后，稳定返回 `ACCESS_DENIED` | 记录的是实际测试结果，不隐去初始失败 |
| 演示 WPF 实际启动 | 开发输出及最终发布包中的 `HyperShellGui.exe --demo` 均真实启动并由应用进程自渲染 PNG；发布包运行退出码 0，约 10 秒后自动关闭 | UI 可加载、主题资源/转换器/绑定工作、数据轮询更新 |
| 演示概览画面 | 默认选中运行中的示例 VM；概览、CPU/磁盘/网络读数与 3 条迷你趋势线、心跳可见 | 数据为 DemoBackend 内存模拟，非 Hyper-V 实测计数器 |
| 演示其它画面 | 硬件页（浅色）、检查点页（两条示例记录）、交换机页（两张卡片）、主机设置页均已渲染并目视检查；浅色 Dashboard 文本/按钮与深色硬件页可读 | 属于渲染检查；没有真实点击这些页面上的每个按钮 |
| 深色主题问题修复 | 初版原生 ComboBox 在深色下内部发白、选中文字不可见；自绘控件模板后截图确认“全部状态”下拉框可读 | 系统滚动条仍为浅色原生外观，已在 README 说明 |
| 自包含发布 | `scripts/publish.ps1` 退出 0；打包目录 474 个文件；独立 `sha256sum` 与 `.sha256.txt` 一致；`unzip -tq` 输出 `No errors detected in compressed data` | 便携包内容完整、CRC 正确；未在全新无 .NET 机器上安装运行 |
| 发布包内 Worker 实测 | 最终发布目录的 `HyperShell.Worker.exe` 以非管理员启动：握手 `ready`，`ListVms` → `ACCESS_DENIED`，额外参数 → `VALIDATION_FAILED`；worker.log 实际记录 `PowerShell host ready` | 自包含 Worker 与随包 PSHost/Contracts 可共同启动；仍非提权成功验收 |

#| 真实 Hyper-V 模块元数据审计 | `scripts/audit-host.ps1` 在 PowerShell 7.6.6 与 Windows PowerShell 5.1 均退出 0：宿主 AST 可解析且带 UTF-8 BOM；111 个 Hyper-V cmdlet 调用点的 274 个命名参数均匹配真实参数或别名；反射核对关键输出对象属性 | 非管理员只读获取模块元数据与类型，不调用 Hyper-V 数据操作；仍未覆盖运行时业务约束 |
| 宿主指标函数模拟执行 | 从实际宿主 AST 提取 `Invoke-Metrics` 及纯辅助函数，在 Windows PowerShell 5.1 与 PowerShell 7 中用内存对象执行成功：CPU 两 VP 50%+25% 归并为 37.5%，读写/网络按适配器 GUID 与磁盘 GUID 映射到 VM，过期状态样本被跳过，心跳为 `OK`，时间戳为可往返 ISO 字符串 | 只证明宿主聚合/序列化算法；模拟输入不是实机计数器；磁盘/网卡实例真实 ID 关联仍需实机确认 |
## 2.1 验证过程中实际修复的实现缺陷

1. RequestValidator 原实现只对已声明白名单的操作检查多余参数，零参数操作默认放行未知字段；已修为未知键默认全部拒绝。
2. Host 新建 VM 失败回滚时误用 `$this.Exception.Message`；已改为当前错误 `$_`。
3. Host `New-VHD` 固定盘分支原先未显式传 `-Fixed`，会依赖 cmdlet 默认类型；新建 VM 与新建并挂载磁盘两处均改为显式 `-Fixed`，只读预览同步。
4. Worker 原先在 PowerShell 宿主启动前就报告 `ready`；已改为宿主启动并确认可交互后才报告就绪，启动失败则关闭连接。宿主等待响应同时处理超时与取消，避免遗留子进程。
5. 预览中新建盘大小原为带引号加 GB 后缀，不是规范数值；改为 PowerShell 可解析的 `([uint64][Math]::Round(… * 1GB))`；静态内存预览不再展示实际未提交的动态范围参数。
6. WPF 运行期修复：只读 Run 绑定改 OneWay；注册 NullToVis 转换器；深色 ComboBox 自绘模板。最终移除空集成测试占位项目并保留明确的真实主机脚本入口。
7. 发布脚本曾因错误假设运行时含 `Microsoft.WindowsDesktop.App.Runtime.win-x64.dll` 而失败；按实际发布清单改用 `wpfgfx_cor3.dll` 等真实文件后成功。校验文件改为 LF 换行，Git Bash `sha256sum -c` 可直接校核。

## 3. 自动化测试覆盖（64 项 xUnit + 宿主审计）

- `ContractTests`：所有 OperationId 在目录有且仅有一个描述；生命周期与破坏性风险等级、允许状态；已移除的高风险原语（任意文件读取/路径删除）不再存在；本机路径拒绝 UNC、`..`、控制字符、相对路径；名称长度/首尾空白/控制字符；协议版本、无效 ID、未知枚举；原始脚本/未知字段拒收；动态/静态内存边界；磁盘扩展名；删除所需确认载荷；外部交换机需要物理网卡名而私有不需要。
- `PreviewTests`：生命周期只读命令绑定 `Get-VM -Id`、Saved 用 Start 而非不存在的 Restore-VM；单引号转义阻止字符串注入，`$()` 在单引号内保持字面量；删除命令只展示受控逻辑，不生成任意 `Remove-Item -Path`；动态内存含范围与缓冲，静态内存不含；新盘字节表达式；外部/私有交换机；检查点恢复命令。
- `FramingAndModelTests`：小端长度前缀与 UTF-8 中文往返；EOF；零、负数、超 8 MiB、Int32 最大值对端长度在分配前拒绝；截断头/载荷；空/过大写入；取消；Qwen 生成的模型 camelCase/string enum 往返；请求 envelope 参数保持类型化。
- 未编写 GUI 自动化点击测试；也未将演示后端写入单元测试范围。不能把 64 项通过理解为 64 项真实 Hyper-V 验收。

## 4. 可查看的本地演示证据（Git 忽略的 artifacts）

`artifacts/release/HyperShellGui-1.0.0-win-x64.zip` 与 `.sha256.txt` 为最终便携产物；`artifacts/published-demo.png` 是最终发布包内程序自渲染的概览；`artifacts/demo-*.png` 是开发构建的各页面。`docs/images/` 中保留概览与深色硬件两张代表性截图供仓库文档阅读。

截图使用进程内 WPF 自渲染，不是桌面截屏。发布包 `--demo --screenshot` 只作开发期验证；窗口标题栏不包含在自渲染图中属正常现象。

## 5. 明确尚未验证 / 无法在本会话验证

| 项目 | 当前状态与原因 |
| --- | --- |
| UAC 交互：允许、拒绝、重试、超时 | 代码已实现并编译；当前非管理员会话没有可交互的 UAC 授权渠道，未通过。不能声称界面真实连接成功过。 |
| 真实 Hyper-V 读操作的正常返回：ListVms/GetHostInfo/GetVmDetail/ListSnapshots/ListSwitches/GetMetrics 成功分支 | 未以管理员身份执行；仅语法、契约、演示与拒绝路径有证据。计数器实例映射、动态内存属性、固件启动顺序等尤其需实机验证。 |
| 所有真实写处理器 | 未提权执行。包括生命周期、备注/重命名、CPU/内存、NIC、磁盘/ISO、启动顺序、检查点恢复/删除、导入/导出/克隆、删除与独占盘判断、交换机、主机全局设置。 |
| `scripts/run-real-host-tests.ps1 -ConfirmRealHost` | 已通过 PowerShell 语法解析并实际运行默认干跑（退出 0、无 Hyper-V 命令）。真实创建/清理阶段从未运行；脚本仅为待执行的验收工具，不能报告为真实验收通过。 |
| 原生 VMConnect 窗口与增强会话协商 | 仅确认 VMConnect.exe 存在并实现启动代码；没有真实 VM 启动它，也无法验证客户机登录/增强会话。 |
| 真实客户机正常关机与硬重启/硬重置 | 需要可运行并有集成服务的客户机；当前无可触碰现有 VM 的授权，未验证。 |
| 关闭 UI 后提权 Worker 自动退出及无残留进程 | 设计与代码存在；Worker 的父进程监视分支未在提升令牌下实测。若异常可注销会话或在任务管理器确认。 |
| 独立机器无 .NET 运行 | 仅证明发布配置为自包含并实际运行同机发布包；本机有开发 SDK，无法证明在未安装运行时的全新 Windows 上行为。 |

## 6. 首次真实主机验收建议顺序

1. 在一台允许测试且可恢复的 Hyper-V 主机，用普通用户启动发布包；先点拒绝 UAC，确认 UI 显示未连接且重试会再次请求，再允许授权。
2. 只做只读刷新，核对 ListVms 与 Hyper-V 管理器一致；比较运行中示例的真实 CPU/磁盘/网速与任务管理器数量级，记录缺失计数器是否正常显示为无数据。
3. 若使用自动化脚本，先干跑，再 `-ConfirmRealHost`；保存账本和控制台完整输出。脚本任一步失败时不要手工按前缀删除；按账本 GUID/路径核对再恢复。
4. 单独手工验证原生 VMConnect、正常关机、UAC 拒绝路径、外部交换机风险路径。后两项不要由 CI 无人值守执行。
5. 将真实结果补入本记录，并更新 README 的状态声明，再考虑去掉 MVP/预验收标签。


## 7. 第二轮：Qwen 独立审查线索、人工验证与修复

第二轮再次请求 Qwen 只读审查宿主。平台以 `SSE_TRANSPORT` 中断，完整回答未取回；保留的约 7,600 字符部分输出是待核查线索，不是结论或测试证据。以下各项均由主助手独立验证后处理。

| 线索/缺陷 | 独立证据 | 实际修复与回归验证 |
| --- | --- | --- |
| 交换机适配器归属属性错误 | 反射真实 `VMNetworkAdapterBase`/派生类型：属性是 `IsManagementOs`，没有 `ManagementOs`；原代码会静默得到 null，把宿主管理适配器当成 VM 适配器计入，可能阻止删除或误报占用 | 两处改为 `IsManagementOs`；审计脚本加入反射断言 |
| 集成服务状态错误 | 反射 `VMIntegrationComponent`：只有 `Enabled`、`PrimaryOperationalStatus`、`PrimaryStatusDescription` 等，原代码读取的 `Running`/`Status`/`Health` 不存在，心跳永远取不到 | 宿主统一按固定 Heartbeat GUID 或名称识别，读取真实状态属性；详情按真实枚举判断。模拟执行读取心跳 `OK`。实机具体状态文本仍未验证 |
| UEFI 启动项显示/重排损坏 | 反射 `VMFirmware.BootOrder` 实际为 `VMBootSource[]`；元素只有 `BootType/Description/FirmwarePath/Device` 等，没有 `Name`。原代码会把显示值变空并可能匹配到错误设备 | 宿主为当前每项生成带位置的唯一标签（描述、固件路径或设备名，末尾〔序号〕）；重排按当前再次生成的精确标签映射，拒绝缺失/重复项。验证通过 AST 审计、纯函数模拟；真实 UEFI 固件重排未运行 |
| 真实指标时间戳无法被 C# 读取 | 本机 PS 5.1 实际将 `[DateTimeOffset]::Now` 经 `ConvertTo-Json` 序列化得到 `{"Ticks":...,"Days":...}` 对象，而 C# 类型是 `DateTimeOffset` 标量 | 宿主显式输出 ISO `o` 字符串；新增 C# 反序列化旧对象失败/新 ISO 成功测试；宿主 AST 函数模拟输出在 PS 5.1/7 也验证为 ISO |
| 多条计数器路径任一异常导致全空 | 本机 PS 5.1 实测：一条有效加不存在路径在 `-ErrorAction SilentlyContinue` 下返回有效样本；原代码用 Stop 后整批归零。另确认计数器集在开发机为英文名，不存在“中文名必然全空”的问题 | 改为非终止错误、保留可用样本，跳过 `Status != 0` 的无效项；保留 CPU 名称/GUID 匹配并新增适配器 `Id/AdapterId`、磁盘 `Id` 到 VM 的归属表及名称前缀回退。聚合算法已被模拟测试；真实实例命名是否完全命中尚未验收 |
| 删除独占磁盘的引用扫描 fail-open、只回溯一级且漏检查点 | 阅读原分支确认：其他 VM 磁盘读取使用 SilentlyContinue，Get-VHD 失败被吞，只取一级 ParentPath，未查快照 HardDrives；存在误删共享父盘风险 | 改为事务前扫描：其他 VM 枚举、检查点 `HardDrives`、逐级 `ParentPath` 任一失败即 `RESOURCE_BUSY` 中止且尚未 Remove-VM；只删本 VM 挂载、非重解析点、且不在完整引用集合的 VHD/VHDX。Go/No-Go 仅静态推理与编译，真实共享盘未触碰 |
| 克隆/导入后按名字重命名，Saved 清理按名字 | 反射确认 `Rename-VM -VM` 接受 `VirtualMachine[]`、`Remove-VMSavedState -VM` 存在；按名字有重名/通配符误匹配风险 | 克隆/导入重命名改用刚导入的对象，普通重命名与丢弃 Saved 状态改用 GUID 查得的 VM 对象；未用真实 HV 执行。 |
| 新名称目录穿越与不安全文件名 | 原 `IsSafeName` 允许 `/`、`\`、`..`、`..\x` 等；克隆/导入用新名拼目标目录 | 新增 `IsSafeFileName`，对克隆/导入的新名称及创建 VM 名称拒绝路径分隔符、通配符、控制字符、保留设备名、尾点；合法中文/括号/空格仍接受。新增 18 个测试例，总计 64 项通过。后端仍使用 GUID 定位现有 VM。 |
| 新建盘部分失败残留与错误码丢失 | 原代码在新盘完整创建后才标记已创建；部分文件残留时回滚不会清；多行 PARTIAL_FAILURE 会被非 dotall 正则降级 | 创建前登记预期新路径，失败时若存在则清理；错误匹配改 `(?s)`；克隆在新 VM 已导入但改名/清暂存失败时明确报部分完成与暂存位置。仅静态验证，未在真实主机注入故障。 |

第二轮及第三轮最终重新验证证据：Release 构建 0 警告 0 错误；`scripts/test.ps1 -Configuration Release` 退出 0，64 项 xUnit 全部通过，宿主审计在 PowerShell 7 与 Windows PowerShell 5.1 均退出 0。随后重新发布自包含包，核对新的 SHA-256 与 ZIP CRC，并从最终发布目录再次启动演示 GUI 和非管理员 Worker 握手（结果见表）。真实写操作、UAC 与真实指标仍为未验收项。


## 8. 第三轮：写操作规则模拟与载荷审查

- **界面参数静态审查**：逐项阅读 MainWindow 的创建、网络、存储、启动顺序、检查点、交换机、主机、导出/导入/克隆/删除回调及 MainViewModel 的序列化路径，确认可选参数按条件加入请求，数值类型、布尔值、数组与 Worker 白名单匹配。只改了删除确认对话框的一处误导文案（明确不删除的是共享盘、其他 VM/检查点引用的父盘、ISO 及不属于当前 VM 挂载的文件），未把这些静态阅读称为真实点击测试。
- **发现并修复主重命名仍按名称定位**：在加入自动化防回归断言时重新检索实际脚本，发现普通 `RenameVm` 分支仍为 `Rename-VM -Name $vm.Name`（之前只改了克隆/导入两处）。现已改为 `Rename-VM -VM $vm`。`scripts/audit-host.ps1` 新增断言：不得出现 `Rename-VM -Name` 或 `Remove-VMSavedState -VMName`，全测试通过。
- **真实写分发函数的模拟回归**：新增 `scripts/test-host-rules.ps1`，从宿主 AST 提取真实 `FailOp/GetArg/State-String/Get-TargetVm/Assert-Off/Get-BootLabel/Invoke-WriteOperation`，覆盖 `Get-VM`、磁盘/快照、`Get-VHD`、`Set-VMMemory`、`Set-VMFirmware`、`Remove-VM/Remove-Item` 等外部边界的内存模拟。该脚本不导入真实虚拟机数据、不调用真实写入；在 PowerShell 7.6.6 与 Windows PowerShell 5.1 均退出 0。通过项目如下：
  1. `SetVmMemory` 动态模式传启动/最小/最大字节与缓冲；静态模式只提交启动字节；Running 状态以 `INVALID_STATE` 拒绝且未调用 Set-VMMemory。
  2. `SetBootOrder` 将返回标签的倒序精确映射回真实固件对象（模拟对象没有 `Name`，只有真实存在的描述/固件路径/设备字段）；重复、漏项、伪造标签均在调用 Set-VMFirmware 前拒绝。
  3. `DeleteVm`：候选盘被其他 VM 当前挂载、作为其他 VM 父链的多级祖先、被其他 VM 检查点的差分盘链引用，三种情况均不删除；其他 VM 磁盘枚举抛错时返回 `RESOURCE_BUSY`，`Remove-VM` 与 `Remove-Item` 均未调用。
  4. `DeleteVm`：直通盘空 Path 被安全忽略；正常独占盘在 Remove-VM 后被删并从模拟文件集消失；重解析点保留并列入 skipped；输入名称不完全一致时零变更；`deleteOwnedDisks=false` 时不做归属扫描、不删文件。
- **验证边界**：这些是真实 PowerShell 分发代码配模拟 cmdlet 的白盒规则测试，未执行官方 Hyper-V cmdlet 本身，也未模拟 Hyper-V 内核的文件句柄/事务行为。因此仍不能替代管理员测试主机上的真实创建、挂载、删除与重启。


## 9. 2026-12-30：按用户实际使用反馈改为启动时自动请求管理员权限（1.0.1）

用户反馈：双击 `HyperShellGui.exe` 时希望能自动请求管理员权限；当前必须手动“以管理员身份运行”才能正常使用。只读查看开发机助手日志可见 07:10–07:11 期间的真实握手、就绪、管道断开和连接超时记录；当前工具进程仍是非管理员，无法在桌面代点 UAC，也不能把用户的手动运行结果伪装为本会话的自动验证。

实际修改：

- `src/HyperShell.App/app.manifest`：`requestedExecutionLevel` 从 `asInvoker` 改为 `requireAdministrator`。Windows 在创建主窗口前请求 UAC；拒绝时进程不会进入普通权限界面。
- `ElevatedWorkerClient.ConnectAsync`：主界面已提权后，用 `UseShellExecute=false`、`CreateNoWindow=true` 直接启动 `HyperShell.Worker.exe`，子进程继承同一提升令牌，不再用 `Verb=runas` 尝试第二次提权。随机命名管道、一次性令牌、固定时间比较和 Worker 类型化白名单保持不变。
- 连接提示改为“主界面已提权，正在启动本机 Hyper-V 后端”。版本提升为 **1.0.1**，旧 1.0.0 历史验证记录保留在本节之前。
- 安全权衡：主界面现在全程以高完整性运行，原先“普通权限 UI＋按需提权 Worker”的隔离被主动放宽；后续应优先考虑签名及对 Hyper-V 返回文本的严格纯文本展示。此变更是用户最新要求，不宣称仍符合旧计划中的普通权限 UI。

本会话实际验证：

- `dotnet build HyperShellGui.sln -c Release` 重新编译成功（0 警告、0 错误）；`scripts/test.ps1 -Configuration Release` 仍通过 64 项 xUnit、宿主 AST/属性审计、指标与写操作规则模拟。
- 检查重新构建的 Release `HyperShellGui.exe` 内嵌清单：包含 `level="requireAdministrator"`，不再包含原始 `level="asInvoker"`。
- 从当前非管理员自动化进程直接启动重建后的 `HyperShellGui.exe --demo`，Node `spawnSync` 返回 `EACCES`（errno `-4092`，Windows `ERROR_ELEVATION_REQUIRED`）；说明系统确实要求在创建进程前提升，主窗口未以普通权限启动。该检查未留下进程。用户原先手动运行的实例未被终止或修改。
- 重新发布并校验 1.0.1 便携 ZIP 内哈希一致、ZIP 完整性；最终校验值见发布目录 `.sha256.txt`。

未在本次自动验证中确认：用户双击后实际 UAC 提示样式、点击“是”后界面能否正常连接、助手是否确实无第二次提示。它们需要在允许交互的桌面由用户实测。

最终结论：**源码可构建、单元测试通过，1.0.1 包已嵌入启动时提权清单并重新发布；此前的 1.0.0 演示界面已实际运行，1.0.1 的真实 UAC 桌面交互待用户确认；真实 Hyper-V 管理路径尚未完成实机验收，属于明确的发布前阻塞而不是已通过项。**

## 10. 2026-12-30：新建虚拟机三个路径字段增加资源管理器浏览按钮（1.0.2）

用户反馈：新建虚拟机对话框的配置存放目录、磁盘完整路径、ISO 安装介质路径应各有一个“浏览…”按钮，不必只靠手工输入。

实现与边界：

- `FormField` 增加 `folder`、`openFile`、`saveFile` 三种可浏览字段；`FormDialog` 在文本框右侧放置主题样式一致的“浏览…”按钮，选中后回填文本框，仍允许手输和取消。最终值仍由原 `RequestValidator` 检查本机绝对路径、扩展名和范围。
- 配置存放目录使用 `OpenFolderDialog`，优先打开当前路径；当前目录不存在时从最近的已存在父目录开始。
- 磁盘路径使用 `SaveFileDialog`，过滤 VHD/VHDX、`.vhdx` 默认扩展名、不显示覆盖提示且不创建/修改文件；可用来指定尚不存在的目标或选中已有磁盘。是否允许覆盖/新建由后端原规则决定。
- ISO 使用 `OpenFileDialog`，只列存在的 ISO 文件。对话框不授予任何网络或 Hyper-V 操作权限。
- 版本提升为 **1.0.2**。正式 `app.manifest` 仍为 `requireAdministrator`；只对本机预览临时用 MSBuild 属性覆盖到一份忽略目录中的 `asInvoker` 诊断副本，预览结束后删除诊断源码并恢复 `App.xaml.cs`，正式 Release 重新构建。

实际验证：

- Release 解决方案编译零警告零错误；`scripts/test.ps1 -Release` 再次通过 64 项 xUnit、宿主 AST/属性审计及模拟规则测试。
- 临时诊断副本实际创建并显示 `FormDialog`，通过进程内 `RenderTargetBitmap` 检查顶部与滚动到底部的截图：三个路径字段分别显示右对齐的“浏览…”按钮，文本框宽度自动收缩，底部“取消/确定”和滚动条正常；浅色主题样式正常。
- **未在自动化会话里实际点开系统文件/文件夹选择器并选择路径**；这一步依赖交互桌面，需要用户在 1.0.2 中分别点三个按钮实测。本项不改变 Hyper-V 后端，真实主机验收状态不变。
- 发布并验证 1.0.2 便携 ZIP 内嵌正式管理清单、哈希和 ZIP 完整性，最终值见对应 `.sha256.txt`。

最终结论：**源码可构建、单元测试通过，1.0.2 新增三个路径浏览按钮并实际渲染检查；真实 Hyper-V 管理路径、实际 UAC 确认与原生文件选择器的用户交互仍待实机确认，不能将本版本的 UI 预览当作这些项目已通过。**



## 11. 2026-12-30：第一步——宿主机与 Lab-Debian Debian 桌面纯文本剪贴板（1.1.0）

需求：先实现宿主机与这台 Debian 复制粘贴文字；Windows 虚拟机增强会话及文件拖放留作第二步。实现选择 SSH 密钥认证调用客户机当前 X11 会话的 `xclip`，避免安装额外 RDP 服务或要求猜测登录密码。

- 仅使用已存在且经确认的 `developer@192.0.2.39` 密钥认证连接。以普通用户 `developer` 从 Debian 官方仓库下载 `xclip 0.13-4` 并用 `dpkg-deb -x` 解到其私有目录 `~/.local/share/hyperclip/pkg/root`；没有 sudo、修改系统包、账号或密码。
- 新增 `DebianClipboardClient`：固定参数数组启动系统 OpenSSH（BatchMode、严格主机密钥、禁 X11 转发、不保存密码），远端命令仅调用私有 xclip 读写 UTF8_STRING；读/写均有超时、退出码处理，文字上限 262,144 字符。只处理文本，不记录或打印剪贴板内容。
- 新增 `ClipboardSyncWindow`：真实界面标题旁新增“文字剪贴板”按钮，打开可并存的工具窗口。自动模式启动时先读取两端基线、只传播开启后新变化；两端初始不同或同时变化不自动覆盖，提供“发送宿主机文字/取回 Debian 文字”手动方向。设置按 VM GUID 保存，仅对这台已准备 VM 自动预填地址。
- 实机传输测试（生产客户端）：中文、希腊字母、Emoji、LF 多行文本写/读完全相同；先读 guest 已有35字符、写入52字符、回读 exact=True、清空成功。
- 真实 WPF 窗口闭环测试：临时非发布探针打开窗口并自动启动，实际日志确认“文字剪贴板已开启”；Windows 剪贴板写入含 Emoji 的41字符测试文本，guest 回读 exact=True 并出现“宿主机 → Debian”活动；guest 写入25字符回复，Windows 回读 exact=True 并出现“Debian → 宿主机”活动。最终界面截图 `artifacts/clipboard-ui-probe.png` 显示绿色已同步状态。
- 测试发现 WPF `Clipboard.SetText` 在数据已写入后 `Flush` 可能报占用；已改为 `SetDataObject(text,false)` 发布、持久化 Flush 作为尽力而为，并加读取重试。该问题由真实 UI 测试发现并修复，不是只编译通过。
- 探针仅用于本次 QA，已从源码移除；合成测试文本已清理。正式 Release 重新构建并发布 1.1.0；用户需重启旧进程以加载新入口。

边界：仅此 Debian 的 X11 文字剪贴板；SSH 目标依赖现有密钥与当前 DHCP 地址。自动同步可能传走误复制秘密，UI 与 README 明示。图片/富文本/文件拖放、Windows 原生增强会话及所有 VM 通用方案不在本步。Hyper-V 真实验收阻塞是否解除不因本辅助功能而改变。

## 12. 2026-12-30：1.1.1 修正文字剪贴板操作按钮周期性闪烁

用户实机反馈：截图显示“已同步到 Debian：14 字符”，同时三个操作按钮约每秒闪一次。

- 实际检查：Debian 上有存活的 `xclip -selection clipboard -i -t UTF8_STRING`，以其读回剪贴板退出码 0、共 14 字符；说明入站写入已留在客户机，并非仅界面误报。Windows 宿主机当时只有位图、没有文字，图片不参与本功能。
- 根因：后台 `DispatcherTimer` 每 750ms 执行一次 `PollAsync`，即使两端内容没有变化，也会临时将共享的 `_busy` 设为 true 并调用 `UpdateUi` 禁用“停止同步／发送宿主机文字／取回 Debian 文字”，读取完再恢复。它是状态绑定造成的视觉闪烁，不是窗口重绘损坏；但频繁禁用也确实影响操作。
- 修复：新增独立 `_polling` 表示后台轮询，`_busy` 只表示用户主动发起的启动或手动发送／取回；轮询不再改按钮状态。使用 `SemaphoreSlim` 串行化 SSH/X11 读写，避免轮询与手动按钮并发操作剪贴板；取消或关闭窗口后不提交过时状态。停止自动同步后手动发送／取回使用非取消令牌，继续可用。
- 真实 WPF 回归：临时构建非发布、`asInvoker` 诊断副本，直接运行生产 `ClipboardSyncWindow` 与 `DebianClipboardClient` 并在真实 Debian 会话上开启同步。日志 `artifacts/clipboard-flicker-probe.log`：`ACTIVE=True`；随后约 2.8 秒每 25ms 采样一次，`SAMPLES=109 ALL3ENABLED=109 ANYDISABLED=0 POLLEDGES=6`。轮询边界出现 6 次即完成 3 轮实际轮询，三个按钮在每个采样点都可用；截图 `artifacts/clipboard-flicker-fixed.png` 显示绿色已开启状态与正常按钮。探针未记录或输出剪贴板正文。
- 诊断代码与构建目录已移除，正式 `app.manifest` 仍为 `requireAdministrator`。版本提升为 **1.1.1**，重新运行自动化测试并生成新便携包；校验值见同目录 `.sha256.txt`。使用新版需关闭旧的 HyperShellGui 进程并启动新包；此修复不自动热更新正在运行的 1.1.0。

## 13. 2026-12-30：Lab-Debian 的 Debian 13 增强会话实机可行性验证（文字通过；文件部分完成）

目标是验证微软 Hyper-V 增强会话（RDP over VSOCK）能否替代自建 SSH/X11 轮询，满足 Debian 的文字与文件需求。仅在用户明确授权的窗口内，使用其已有的 `developer` Docker 权限经 `nsenter` 进入客机管理命名空间做受控系统配置；未读取或操作业务容器、业务数据或用户密码，未动原 VDI 与独立数据盘。

### 已完成配置

- 初始状态：宿主机 `Get-VMHost.EnableEnhancedSessionMode=True`；官方制品 `Lab-Debian`（Gen2）运行中，但 `EnhancedSessionTransportType=VMBus`。Debian 13 内核含 `hv_sock`，`/dev/vsock` 存在；未安装 xrdp。
- 客机 root 无免密 sudo 且用户授权走 Docker 路径；容器仅使用已有本地 Ubuntu 镜像执行 `nsenter`，不改写业务容器。通过 Debian 官方源安装 `xrdp 0.10.1-3.1+deb13u2`、`xorgxrdp 1:0.10.2-1`、`dbus-x11 1.16.6-0+deb13u1`，未安装或启用 xrdp 的 TCP 网络入口。
- 原 `/etc/xrdp/{xrdp.ini,sesman.ini,startwm.sh}` 备份在客机 `/var/backups/hypershellgui-xrdp-20261230`。实测可用配置为 `port=vsock://-1:3389`、`use_vsock=true`、`security_layer=rdp`、`crypt_level=none`、`bitmap_compression=false`；默认 LXQt X 会话 `startlxqt` 可启动。`rdpdr`、`drdynvc`、`cliprdr` 均启用，sesman 的入站/出站剪贴板限制为 none；`hv_sock` 写入 `/etc/modules-load.d/hv_sock.conf`。**这是为 VMConnect 兼容做的实验配置：标准 RDP Security 不加密，仅依靠 VSOCK 的本地隔离，不能当作已加固的生产配置。**
- 宿主机通过用户确认的 UAC 只将 `Lab-Debian` 的 `EnhancedSessionTransportType` 从 `VMBus` 改为 `HvSocket`（原值见 `artifacts/enhanced-session/host-before.txt`）。只做客户机 `systemctl reboot` 时 VMConnect 仍是基本会话；随后正常关机，确认 vmwp 退出，再由 Hyper-V `Start-VM` 真正冷启动，设置才生效（见 `host-set-transport.txt`、`host-cold-start.txt`）。
- 为交互验证创建了临时非 sudo 账户并登录，结束后已停止其进程、`userdel -r` 删除账户和主目录；本地临时明文凭据脚本已删除。账户名与密码不写入交付文档。

### 实测通过的项

- **增强会话确实建立**：以管理员上下文运行微软原生 VMConnect，冷启动后显示“连接到 Lab-Debian”的显示配置；确认后进入 xrdp 登录并成功启动 LXQt 桌面。客机进程包含 `xrdp-sesexec`、`Xorg :10 -config xrdp/xorg.conf`、`lxqt-session`、`xrdp-chansrv`。`/var/log/xrdp.log` 记录 `connected to Xorg_pid ... client=AF_VSOCK:cid=2/port=1896660925`，排除基本会话和 TCP 回退。
- **文字：宿主机 → Debian**。Windows 剪贴板放入含中文、箭头、Emoji 和两行文本的合成字符串；等待后由 LXQt 的 DISPLAY=:10 读取 X11 `UTF8_STRING`，退出码 0，内容逐字符相同。
- **文字：Debian → 宿主机**。在 LXQt X11 剪贴板放入另一段中文、Emoji、多行文本，由 VMConnect 增强会话传回；Windows 读到的 UTF-8 与写入内容完全一致（仅 LF/CRLF 归一化），无需运行 HyperShellGui 的 SSH 同步窗口。

### 文件：当前结果与未完成边界

- 默认建立的增强会话中，`xrdp-chansrv` 挂载了 FUSE（`/proc/mounts` 中 `xrdp-chansrv ... fuse.xrdp-chansrv`，服务日志确认运行），但测试用户 `~/thinclient_drives` 为空，没有宿主驱动器，说明**默认连接并没有自动满足文件访问**。Debian 的 xrdp 使用 `~/thinclient_drives`；微软文档提到的 Linux `/home/shared-drives` 不是本安装的默认挂载点。
- 用 Windows 的 `Clipboard.SetFileDropList` 把一个专门生成的测试文本文件以 `FileDrop, FileNameW, FileName` 格式放到宿主机剪贴板。等待 4 秒后检查：Debian X11 的 `TARGETS` 仍只列 `text/plain, UTF8_STRING, STRING, TEXT, TARGETS, MULTIPLE, TIMESTAMP, SAVE_TARGETS`，读取仍是上一段文本；`thinclient_drives` 仍为空，未收到测试文件。这个程序化剪贴板文件测试**未通过**。
- 客机二进制 `/usr/sbin/xrdp-chansrv` 确实含 `FileGroupDescriptorW`、`FileContents`、`text/uri-list`、`x-special/gnome-copied-files` 支持且配置未限制；因此上述负结果只证明这次 VMConnect 常见路径下用 CF_HDROP 程序化复制没走通，不能外推为所有客户端/真实 Explorer 的 OLE 文件复制都绝无可能。
- **尚未完成**：准备从 VMConnect“显示选项 → 本地资源”勾选驱动器后再验证是否出现映射盘、双向读写、权限和性能；也尚未验证 Windows 资源管理器真实复制文件、双向文件剪贴板及从资源管理器拖放到 VMConnect。Hyper-V 官方文档描述的是剪贴板与驱动器重定向（可像 RDP 一样复制粘贴文件），未给出 Linux 桌面任意拖放的通过证据。操作到这里时宿主机进入 Windows 登录锁屏，无法继续图形交互；不能把未测项目写成通过。

### 当前保留状态

- `Lab-Debian` 保持运行，Hyper-V 传输类型为 `HvSocket`；Debian xrdp/xrdp-sesman 均为 active；这是为继续验证保留的实验配置，可凭客机原账户密码在增强会话登录。原 SSH 轮询功能与源码版本不受此运维验证影响。
- 最终结论：**增强会话的文字需求已在真实 Debian 13 LXQt 上通过；文件需求尚未证明可满足。** 仅凭默认连接与这次文件剪贴板试验，不能建议移除 SSH 回退方案。后续需在解锁的桌面上测试实际驱动重定向与 Explorer 文件操作，再决定 HyperShellGui 是否改走增强会话。原始记录位于 `artifacts/enhanced-session/`（本地忽略目录）。

## 14. 2026-12-30：HyperShellGui 1.2.0 集成原生增强会话剪贴板

应用层改动（提交见仓库历史）：

- 删除应用内的 `DebianClipboardClient`（SSH/xclip 客户端）和 `ClipboardSyncWindow`（750ms 轮询工具窗），同时移除主窗口的剪贴板窗口字典与启动代码。1.2.0 源码与正式 Release 二进制不再包含这条轮询通道，也不需要客户机网络、SSH 或私有 xclip。
- 标题右侧按钮改为 **原生剪贴板**，绑定新增的 `CanUseNativeClipboard`：仅已连接、空闲且所选虚拟机处于 Running 时可用；常规“打开控制台”仍按原有规则。两个入口共用 `OpenConsole(bool nativeClipboard)` 的启动、缓存与再次聚焦逻辑，只对微软原生 VMConnect 传递 `localhost` 与当前 VM 名称，不加载客户机或读取/注入剪贴板。
- 点击“原生剪贴板”只做两件事：打开或聚焦 VMConnect；在任务活动区提示原生剪贴板需要来宾支持增强会话并已登录，随后在控制台内直接用 Ctrl+C / Ctrl+V。应用不再声称自己完成了剪贴板同步；演示模式只显示说明，不启动真实 VMConnect。
- 此前原生验证证据见第 13 节：真实 Debian 13 LXQt 经 HvSocket/VSOCK 登录 xrdp，原生 Windows ↔ X11 双向 Unicode 文字成功。应用自己并不实现或绕过微软的 RDP 剪贴板通道，而是把入口统一到已验证的原生通道。
- 界面回归：用更新后源码另建临时非发布 `asInvoker` 诊断副本，实际启动演示界面并自渲染。`artifacts/native-ui-probe/native-running.png` 显示选中运行中 VM 时标题区“原生剪贴板”和“打开控制台”均正常；`native-off.png` 显示关机 VM 时“原生剪贴板”置灰而“打开控制台”仍可用。正式 `app.manifest` 仍为 `requireAdministrator`，诊断程序随后删除；它们是界面渲染证据，不冒充真实主机写操作验收。
- **未声称完成的部分**：正式 1.2.0 发布包中的真实按钮未由自动化代你点击，需关闭仍在运行的旧界面后启动新版体验；点击后的实际增强会话是否建立仍取决于来宾 xrdp 与 Hyper-V 设置，VMConnect 可能显示首次显示配置或会话类型。文件剪贴板、共享驱动器和拖放仍未验收通过；Windows 或其他 Linux 来宾需各自具备可用的增强会话，本版不自动配置它们。原生通道也不会自动过滤你主动复制给来宾的敏感文本。

## 15. 2026-12-30：原生重定向驱动器、文件复制与窗口拖放探测

测试只在获授权的 `Lab-Debian` / Debian 13 LXQt 上使用专用临时来宾账号和专用测试文件；没有改写原始 VDI、四块独立数据盘或任何业务容器/文件。应用源码在本轮未改变，结论是原生通道的能力验证。

### 15.1 显式勾选驱动器后映射建立

- 起始时该 VM 为 Off，经 UAC 提权启动后为 Running，传输类型仍为 `HvSocket`，`xrdp` 与 `xrdp-sesman` 正常自动启动。
- 通过管理员 VMConnect 的 `/edit` 连接设置，实际进入“显示选项 → 本地资源 → 更多(M)…”并在设备树仅勾选宿主 `C:`；此前默认只有剪贴板（另有默认智能卡选项），驱动器未勾选。连接对话框的“保存我的设置”被勾选，说明这是 VMConnect 自身的持久配置，而非 HyperShellGui 的配置。
- 登录后 `xrdp-chansrv` 日志记录 `Detected remote drive 'C:'`；来宾挂载为 `/home/hsgfiletest/thinclient_drives/C:`（FUSE，属主是该临时账号），只有选中的 C:，不是用了网络共享或 SSH。证据：`artifacts/enhanced-session/host-to-guest-result.txt`、`guest-to-host-result.txt`、`files-settings-12.png` 等（本地忽略目录）。

### 15.2 映射盘内的双向文件复制

- **宿主 → 来宾**：通过上述映射盘以普通临时来宾用户读取宿主三个测试文件，SHA-256 与宿主源完全一致：70 字节 ASCII、79 字节含中文/emoji/Unicode 文件名、2,097,152 字节随机二进制。再 `cp` 到该来宾本地家目录，复制后的 SHA-256 仍一致。
- **来宾 → 宿主**：来宾在该账号家目录生成含 CRLF 的中文文字文件和 1,048,576 字节随机二进制，复制到映射盘并直接在映射目录中创建文字文件、Unicode 文件名文件和嵌套子目录。Windows 侧实际读到全部文件，文字内容正确，随机二进制的 SHA-256 与来宾源同为 `4b0ce6a20fbc0ca3bf24f67f291f20a0f6b9cc8c26e779e94be9177f97f969a7`；文字回复哈希与来宾源相同，嵌套文件哈希为 `4d7527acdb78c19c9369a922d77aa29eaf7256fa62b1873be5aef60e0340902e`。
- 结论：**原生驱动器重定向 + 该映射盘内双向文件复制通过**。这只是小/中样本文本和二进制功能验证，不是吞吐量基准；FUSE 暴露的权限由映射呈现，不强称等同于 Windows NTFS ACL 的完整投影。

### 15.3 原生文件剪贴板：宿主 → Debian

- 第二轮使用新的非 sudo 临时账号 `hsgclipui`（前一个临时账号和文件已删除）。VMConnect 仍由管理员启动，读到之前由 GUI 保存的每 VM 配置后自动映射 C:；再次看到 `Detected remote drive 'C:'`。
- 在 Windows 用 STA 剪贴板 API 发布一个真实桌面测试文件的 `CF_HDROP`（`FileDrop` 格式及路径回读成功），这是资源管理器复制文件时提供的标准文件列表。
- 约 2.5 秒后来宾 X11 `TARGETS` 出现 `text/uri-list` 与 `x-special/gnome-copied-files`；URI 指向 `/home/hsgclipui/thinclient_drives/.clipboard/host-clipboard-small.txt`。来宾暂存文件为 82 字节，SHA-256 `ce94e0927250c975119865dbf015b1df6fe5b4f558c15e2f9e3b2cb9dcc46c07`，与宿主原文一致。
- 在客户机 PCManFM-Qt 的文件管理器里以真实按键事件发送 Ctrl+V，界面出现文件图标，来宾 `~/Desktop/host-clipboard-small.txt` 实际落盘，82 字节且 SHA-256 同上。**宿主 → Debian 的单文件原生文件剪贴板粘贴通过**，文件内容含中文、emoji、CRLF。
- 过程备注：首次自动按键只用组合键 API 时 Ctrl 未生效，字母进入文件管理器筛选框；改用显式按下/释放 Ctrl+V 后成功。这是测试输入方法的问题，不是剪贴板失败。

### 15.4 原生文件剪贴板：Debian → 宿主

- 在上述 Debian PCManFM-Qt 中选中已落盘的 `host-clipboard-small.txt`，发送显式 Ctrl+C。Windows 剪贴板所有者变成 VMConnect PID；格式为 `FileGroupDescriptorW, FileContents, DropEffect, CanIncludeInClipboardHistory, CanUploadToCloudClipboard`。这是延迟渲染的虚拟文件，因此 `GetFileDropList()` 返回 0 并不表示失败，支持延迟渲染格式的 OLE 消费者才可直接读取。
- 打开真实 Windows 资源管理器到专用空目录，显式置前并点击文件区后发送 Ctrl+V；目录出现 `host-clipboard-small.txt`，82 字节，SHA-256 与从 Debian 拷出的原件一致。证据：`files-clipboard-guest-selected-for-copy.png`、`files-host-explorer-paste-success.png`、`host-clipboard-after-guest-copy.txt`。
- 首次未显式聚焦 Explorer 文件区的粘贴未产生文件；置前并聚焦后的真实粘贴成功，因此**双向单文件原生剪贴板通过**。未验证多文件、零字节、大文件、重名覆盖、网络中断或非资源管理器消费端。

### 15.5 窗口级文件拖放：一次实测未产生传输

- 新建另一个仅用于探测的 `zz-drag-from-explorer.txt`（102 字节）放在 Explorer 当前目录。用前台 Explorer 的真实鼠标按下一段位移，将该项拖到仍可见的 VMConnect 增强会话桌面区域后释放；源文件仍在宿主原位置。搜索来宾家目录、临时目录及剪贴板暂存目录，没有该文件或新增暂存，来宾桌面也没有新增项。
- 这次尝试说明：**至少在这个 Windows 10 VMConnect 版本，本次 Explorer→VMConnect 窗口拖放没有交付文件**；驱动器映射与剪贴板文件复制仍然有效。自动化拖拽的鼠标轨迹无法等同于人工慢速拖放，且拖动中间截图被提权自动化控制台遮挡，因此不能把一次尝试扩大为对所有客户端/版本的绝对否定；窗口级拖放不计入已通过能力。

### 15.6 清理与还原

- 两轮临时来宾账号（`hsgfiletest`、`hsgclipui`）及其进程、会话、家目录、FUSE 挂载和测试文件全部删除；真实用户 `developer` 仍保留，xrdp 服务保持 active。未输出或保存任何真实用户密码。
- 宿主专用测试目录（临时目录及桌面的 `HSG-…`）、临时登录脚本、诊断凭据文件、为粘贴打开的 Explorer 窗口均已删除；Windows 测试剪贴板已清空。
- VMConnect 的每 VM XML 配置中 `RedirectedDrives` 已恢复为空并校验 XML，最终 VMConnect 进程数为 0；来宾已正常关机，最终 vmwp 进程数为 0，恢复为测试前 Off 状态。
- 结论汇总：**原生重定向共享驱动器通过；映射盘双向文件复制通过；原生文件剪贴板双向单文件通过；直接窗口文件拖放未验证通过。** HyperShellGui 当前仅通过 VMConnect 提供入口，并不会自动替用户配置驱动器和处理拖放事件。

## 16. T153 ADB 复合设备的 USB/IP 转发（当前联调环境）

验证日期：2026-12-31。目标是让 Debian 13 来宾使用 Linux 工具访问全志 T153 板载 ADB/下载口。选择 USB/IP 整设备转发；本节记录本机部署，不是 HyperShellGui 1.2.0 的 GUI 功能验收，也没有进行固件写入。

### 16.1 宿主：安装、目标识别与绑定

- 下载官方 `dorssel/usbipd-win` v5.3.0 的 `usbipd-win_5.3.0_x64.msi`，4,501,504 字节，SHA-256 `1C984914AEC944DE19B64EFF232421439629699F8138E3DDC29301175BC6D938`。Get-AuthenticodeSignature 为 `Valid`，签名者 `Open Source Developer, Frans van Dorsselaer`。安装物保存在被忽略的 `artifacts/usbip/`，不在应用便携发布包内。
- 以管理员调用 msiexec 静默安装，退出码 `0`。`C:\Program Files\usbipd-win\usbipd.exe --version` 返回 `5.3.0-54`；`Get-Service usbipd` 为 `Running / Automatic`。第一次自动安装调用的路径参数拼接错误，MSI 尚未运行；修正引号后重试成功。
- `usbipd list` 初次识别连接设备：摄像头 `2-6 30c9:00a9`、蓝牙 `2-10 8087:0033`、UAS 存储 `2-13 0781:55bb` 均为 `Not shared`；目标板 `3-4 18d1:0006` 为 `Remote NDIS Compatible Device #2, ADB Interface`、`Not shared`。没有通过硬件 ID 批量绑定。
- 管理员只执行 `usbipd bind --busid 3-4`，退出码 `0`。绑定前脚本再次确认 `3-4` 的 VID:PID 和设备名包含 `ADB Interface`，不匹配就中止。绑定后仅 `3-4` 为 `Shared`，另三个设备保持 `Not shared`。证据：`host-bind.log`。
- 开始前 Hyper-V `Lab-Debian` 为 Off、增强会话传输类型 HvSocket；通过管理员 Hyper-V 模块启动，返回 Running。证据：`host-start.txt`。Windows 前台终端会用它与本机 `192.0.2.1:3240` 建立通信，实际附着由 Linux 客户端发起；最终 `usbipd list` 显示仅目标 `3-4` 为 `Attached`。未在本轮做 Windows 重启后的自动恢复验收。

### 16.2 Debian：所需内核能力和软件

- 来宾当前地址 `192.0.2.39/20`，默认路由/宿主网关 `192.0.2.1`；从普通来宾用户发起 TCP 3240 连通测试返回成功。
- 内核 `6.12.74+deb13+1-amd64`，自带模块文件 `vhci-hcd.ko.xz`、`usbip-core.ko.xz`、`usbip-host.ko.xz`；配置 `CONFIG_USBIP_VHCI_HCD=m`。初始未加载 USB/IP 模块，也未安装 usbip/adb 客户端。
- 经已有受控 root 管理通道用 Debian 官方 apt 安装 `usbip 2.0+6.12.122-1`、`adb 1:34.0.5-12`、`android-udev-rules 0~20250314+ds-5` 及依赖。`usbip version` 为 `usbip (usbip-utils 2.0)`，`adb version` 为 Android Debug Bridge 1.0.41 / Version 34.0.5-debian。未安装全志厂商烧录器。证据：`guest-install.log`。
- `modprobe vhci-hcd` 成功，`/proc/modules` 中 `vhci_hcd` 被 `usbip_core` 引用，`/sys/devices/platform/vhci_hcd.0/status` 可用。已写 `/etc/modules-load.d/hsg-usbip-vhci.conf` 让之后引导自动加载该模块；本轮没有重启来宾去单独验收自动加载。证据：`guest-prepare.log`。

### 16.3 首次挂接与普通用户权限

- 在来宾 root 环境执行 `usbip attach -r 192.0.2.1 -b 3-4`，返回码 `0`。内核日志出现 `vhci_hcd.0: Device attached`、`new high-speed USB device number 2 using vhci_hcd`、`New USB device found, idVendor=18d1, idProduct=0006`、`Product: T153 ADB+RNDIS`，随后 `rndis_host 1-1:1.0 usb0: register rndis_host`。这是目标设备的全新枚举，并非 Windows 上某串口被映射为 COM。证据：`attach-first.log`。
- root adb 服务首次 `adb devices -l` 即看到 `DEMO00000001 device usb:1-1 transport_id:1`。停掉该 root 服务后，以真实普通用户 `developer` 启动自己的 adb 服务，输出 `DEMO00000001 no permissions (missing udev rules? user is in the plugdev group)`，命令未访问设备。`udevadm info` 显示设备被标准 Android 规则打了 `TAGS=:uaccess:seat:`，节点 root:root `0664`，ACL 授予当前本地活动座席；`developer` 的消息会话没有该 ACL。证据：`guest-user-adb.log`、`udev-diagnose.log`。
- 在来宾写 `/etc/udev/rules.d/70-hsg-t153-adb.rules`，仅匹配 `SUBSYSTEM=="usb"`、`ACTION=="add|change"`、`ATTR{idVendor}=="18d1"`、`ATTR{idProduct}=="0006"`、`ATTR{serial}=="DEMO00000001"`，设置 `GROUP="plugdev", MODE="0660"`。重新加载规则并触发 change 后节点为 `crw-rw----+ root plugdev`，mode 660。没有修改全局 `/dev/bus/usb` 权限，没有给普通用户 sudo 或 root；标准 Android 规则仍保留。证据：`guest-udev-fix.log`。
- 重启仅属于 `developer` 的 adb 服务后，普通用户 `adb devices -l` 输出 `DEMO00000001 device usb:1-1 transport_id:1`，守护进程属主 `developer`。`adb -s DEMO00000001 get-state` 返回 `device`。只读 `adb shell` 成功回显 `HSG_ADB_LINK_OK`，并返回来宾视角的远端输出 `uid=0(root)`、`Linux 5.10.198-rt97 armv7l`。这里 shell 的 root 是板载 adbd 的远端身份，不是 Debian 的 developer 被提权。证据：`guest-user-adb-after.log`、`guest-adb-channel.log`。
- 另外尝试的 `getprop ro.product.model/ro.product.board/ro.build.version.release` 均返回 `/bin/sh: getprop: command not found`。该固件没有提供这个 Android 属性工具，所以不能把这些查询算作成功，也不能据此宣称目标板是完整 Android 发行版；ADB 传输已由 `get-state`、设备可见性和真实 shell 回显单独证明。

### 16.4 断开、重新挂接与最终状态

- 来宾执行 `usbip detach -p 0`，返回 `Port 0 is now detached!`、退出码 `0`；随即再次 `usbip attach -r 192.0.2.1 -b 3-4`，返回码 `0`。内核再次枚举 `18d1:0006`、`Product: T153 ADB+RNDIS`，新设备节点为 `/dev/bus/usb/001/003`，属主 root、属组 plugdev、mode 660；规则按序列号自动重新生效，无需手动 chmod。证据：`reattach-test.log`。
- 不需要手动重启普通用户 adb 服务；重挂后 `adb devices -l` 输出 `DEMO00000001 device usb:1-1 transport_id:2`，只读 shell 回显 `HSG_REATTACH_OK` 和同一远端内核版本。证据：`guest-user-after-reattach.log`。
- 最终保持 VM Running，目标板绑定并挂接给 Debian，便于用户直接使用 Linux adb；宿主 `usbipd list` 中目标 `3-4` 为 `Attached`，其他三个连接的设备仍 `Not shared`。宿主 usbipd 服务保持自动启动；来宾安装的 usbip/adb 及规则是持久系统配置，vhci 临时的用户空间 adb 服务属于 developer。未卸载工具、未撤销绑定，因为这是本次交付的可用环境。
- **结论**：T153 的整设备 USB/IP 转发、Debian vhci 枚举、普通用户的 ADB 设备识别和只读 shell 通道均通过；一次断开再挂接恢复通过。只针对这一个 `3-4 / 18d1:0006 / 序列号 DEMO00000001` 设备，不是所有 USB 外设或串口转发测试。没有试用厂商镜像烧写、刷写分区、重启板子或验证其他下载模式的 VID:PID；这些操作和自动重挂策略不属于本次已完成验证。

## 17. HyperShellGui 1.3.0 每虚拟机 USB 转发集成验证

日期：2026-12-31。目标是把上一节手工环境变成可按虚拟机启用和操作的 GUI 功能。未恢复旧 autonomous goal；没有写入或擦除目标板固件。

### 17.1 界面和请求边界

- `MainWindow.xaml` 的每 VM 详情新增第四个页签“USB 转发”，标题右侧是“启用 USB 转发…”/“停用 USB 转发…”和“刷新状态”；启用后每台宿主设备一行，提供“转发到此虚拟机”“已转发”“重新连接”等状态与“停止转发并归还”。弱化/禁用状态由 `MainViewModel` 根据真实 Worker 返回的 `VmUsbForwardingStatus` 决定；演示后端另有内存模拟设备，不接触主机。
- `OperationId` 新增 `GetVmUsbForwarding`（只读）、`EnableVmUsbForwarding`、`DisableVmUsbForwarding`、`AttachVmUsbDevice`、`ReleaseVmUsbDevice`（写）。写操作由现有提权 Worker 和固定 PowerShell 宿主执行，不增加任意命令入口或密码字段。启用在 Running 状态开放；挂接为 Disruptive 并要求确认；单独归还和停用也提示来宾会突然断开。
- `RequestValidator` 校验：启用只接收 sshHost/sshPort/sshUser/keyPath，地址必须是单播 IPv4（不接收主机名、命令或回环/组播）；端口 1–65535；用户名只允许 `[a-z_][a-z0-9_-]*`；私钥必须是本机绝对路径且不含引号、通配符、控制符或 `..`。挂接只接收形如 `3-4` 的受限数字总线 ID，不接受硬件 ID、`--force` 或任意参数；归还只接收 GUID。未声明字段一律拒绝。
- `UsbForwardingContractTests` 增加目录风险/状态、合法配置、恶意 SSH 字段、非法总线/脚本/额外参数、缺少 VM GUID 等测试。全套单元测试由 64 增至 **88 项通过**；`scripts/test.ps1 -Configuration Debug` 还通过 Windows PowerShell 5.1 AST/BOM 检查、Hyper-V 元数据审计、模拟指标和写规则测试（112 个 Hyper-V 调用点等）。

### 17.2 来宾受控助手与配置

- 便携包新增 `guest/linux/hsg-usb-guest`。该 root 所有的固定脚本只支持 `status` 与 `attach <bus-id>`：attach 需要 root、验证 busid 正则、加载 `vhci-hcd`、取内核默认网关、调用 `/usr/sbin/usbip attach -r <gateway> -b <busid>` 并观察 `usbip port` 新增的占用端口；没有 shell、任意远程地址或任意命令参数。仅报告端口，实际归还由宿主的 usbipd 按持久 GUID 解绑。
- 通过已有受控来宾 root 管理通道把脚本安装为 `/usr/local/libexec/hsg-usb-guest`（root:root 0755），`bash -n`、visudo 解析及 root 状态探测通过（`READY=1`、`PORTS=00`）。新增 `/etc/sudoers.d/90-hsg-usb-guest`（root:root 0440），只允许真实用户 `developer` 免密以 root 调用该固定助手；没有改系统全局 sudoers、没有给普通用户 root shell。以 Windows 管理员同上下文 OpenSSH 使用用户现有密钥和严格主机校验实际返回 `READY=1`。证据：`artifacts/usbip/guest-helper-install.log`、`gui-agent-probe.log`。
- 后端调用 `ssh.exe -F NUL -T -x ... -i <配置路径> ... user@host sudo -n /usr/local/libexec/hsg-usb-guest status|attach`，禁用密码与交互，不读取私钥内容。配置只保存路径、IPv4、端口、用户名与归属 GUID 于管理员可写的 `%ProgramData%\HyperShellGui\usb-forwarding.json`。助手路径或 sudoers 被改坏会返回可读错误，不会宣称已转发。
- 环境注意：MSYS bash 会改写未加引号的 `/usr/local/...` 路径；实际 Worker 用 Windows `ProcessStartInfo.Arguments` 直接传单一远程命令，不经过 MSYS。初次用 bash 多参数探测出现的“需要密码”不是来宾策略本身的问题；同一命令作为一个远程参数已通过，并已由下列真实 Worker 挂接复核。

### 17.3 实际管理员 Worker 生命周期

- 用被忽略的测试驱动 `artifacts/usbip/UsbHarness` 按正常随机管道/令牌/协议启动 Debug `HyperShell.Worker.exe`，由 UAC 以管理员运行。驱动只调用固定的五个新操作，完整原始响应与状态保存于 `artifacts/usbip/harness.log`。开始前把先前手工挂接的 T153 通过来宾 root detach 归还宿主，使宿主保留持久绑定但不附着，其他设备始终未动。
- **初态与拒绝**：Get 返回 `host=True version=5.3.0`、`enabled=False configured=False`；四个宿主设备如实列出，仅 `3-4 / 18d1:0006 / guid 00000000-0000-4000-8000-000000000101` 为 Shared 未附着。提交带 `127.0.0.1;evil` 的启用请求在 Worker 校验层被拒绝 `VALIDATION_FAILED`，再次 Get 仍为未启用，未运行任何来宾命令。
- **启用**：提交真实地址 `192.0.2.39:22`、用户 `developer`、管理员当前 `id_ed25519` 路径，返回成功；Get 为 `enabled=True configured=True guestReady=True guestPorts=无`，客户机助手消息就绪。启用未改变四个设备的 Shared/Attached 状态，未移动设备。
- **逐台转发**：提交 `AttachVmUsbDevice {busId:"3-4"}` 返回成功。Get 显示目标 `shared=True attached=True ip=192.0.2.39 ownedHere=True activeHere=True port=00`，其他三个设备依然 `shared=False attached=False ownedHere=False`。再次提交同一设备返回幂等成功，没有多占端口。独立检查宿主 usbipd `state` 确认目标 GUID 与 ClientIP，来宾普通用户 `adb devices -l` 显示 `DEMO00000001 device usb:1-1 transport_id:4`，`sudo -n` 助手仅返回就绪和端口 `00`。
- **单设备归还**：提交 `ReleaseVmUsbDevice` 的目标 GUID 返回成功；后续 Get 为仍启用、guestPorts 无，T153 从宿主设备列表消失且其他设备未变（宿主恢复独占）。随后再次挂接成功，宿主和客户机重新枚举，设备的新绑定持久 GUID 为 `00000000-0000-4000-8000-000000000102`，登记与归还都按实际 GUID，而非假定它跨重新绑定不变。
- **停用时清理**：在目标再次实际附着时提交 `DisableVmUsbForwarding`，返回成功；Get 为 `enabled=False configured=True guestReady=False`，设备只有宿主独占的三项，目标不在 Shared/Attached，来宾端口 00 消失、普通用户 adb 不再列出目标。重新启用返回成功（guestReady、端口无），再次按 busId `3-4` 绑定并挂接成功；结束时新的持久 GUID `00000000-0000-4000-8000-000000000103`，登记 activeHere=true/port00。
- **最终真实状态**：目标 `3-4 18d1:0006` 为 Attached；摄像头 `2-6`、蓝牙 `2-10`、UAS 存储 `2-13` 均 Not shared；来宾 `adb devices -l` 显示同一 T153 `device usb:1-1`，助手 `READY=1 PORTS=00`。测试 GUI、Worker 与驱动进程均已退出；保留运行中的 VM、应用启用配置、应用管理的 T153 绑定与附着，供用户继续使用。

### 17.4 GUI 渲染与验收边界

- Debug 构建通过（0 警告 0 错误）。真实 GUI 由正常提权入口启动，从真实 Worker 读取状态并以 WPF 自渲染保存 `artifacts/usbip/gui-real-enabled.png`：可见每 VM“USB 转发”页签、标题“USB 转发已启用 · 客户机助手就绪”、来宾连接 `developer@192.0.2.39:22`、客户机占用端口 00；目标 T153 行显示“已转发到此虚拟机 · 客户机端口 00”，其“已转发”和“停止转发并归还”按钮状态与归属一致；其他宿主独占设备行“转发到此虚拟机”可用、“停止转发并归还”禁用。另以 `--demo` 自渲染 `gui-demo-disabled.png` 核对未启用文案、设备列表及禁用状态，演示数据明确标注且不访问真实设备。
- 限制说明：自动化会话中桌面捕获为锁屏蓝屏（此前同类现象），且 UI Automation 无法在该锁屏场景逐项操作页签内的按钮/对话框，所以**没有把启用对话框、确认框和鼠标点击宣称为人工 GUI 全程验收**。已验证的是编译后的 WPF 实际绑定与真实后端状态显示，以及 GUI 所调用的同一真实管理员 Worker 的全部新操作。密码/无密钥、主机指纹不匹配、真正未安装 usbipd 的写路径、客户机离线或 attach 失败后的回滚、多 VM 同时争抢同一设备、设备拔出重连与 Windows 来宾等边界未实机覆盖。没有运行厂商烧录程序。

## 18. HyperShellGui 1.3.1 生命周期工具栏图标

日期：2026-12-31。用户要求给顶部“启动、关机、强制断电、暂停、继续、硬重置、保存状态、丢弃保存”在中文之外加图标。范围限于这 8 个按钮，不改动操作语义、快捷键、危险确认或后端。

- `MainWindow.xaml` 为这组按钮使用统一的 `LifecycleIcon` 文字图标样式（Windows 自带 `Segoe MDL2 Assets`，14 px、垂直居中、图标与中文间距 6 px）；按钮仍是横向图标+中文标签，原有 Click、IsEnabled/Can* 绑定和粗体“启动”保留。`LifecycleButton` 稍微收紧这组按钮水平内边距，默认窗口宽度下不挤压右侧“重试连接/刷新/主题”。
- 图标映射：启动与继续用播放三角，关机用电源符号，强制断电用闪电，暂停用双竖条，硬重置用环形箭头，保存状态用软盘，丢弃保存用撤销样式符号。每个按钮同时设置 `AutomationProperties.Name` 和中文 ToolTip，保留机器可读名称并补充操作说明。图标与文字同属按钮内容，禁用时随现有模板整体透明度淡化，不另写颜色或资源，因此自动适配浅色/深色主题。
- 验证：Debug 构建 0 警告 0 错误。用 `HyperShellGui.exe --demo --theme light|dark --screenshot ...` 由 WPF 自身渲染，逐张检查 8 个图标字形、中文、间距、启/禁用对比度和右侧工具栏位置；渲染证据在忽略目录 `artifacts/ui-toolbar/icons-light.png`、`icons-dark.png`，状态栏均显示 v1.3.1。演示模式只渲染内存样例，未改动真实虚拟机或 USB 状态。当前示例截图已更新到 [demo-overview.png](images/demo-overview.png)。

## 19. HyperShellGui 1.4.0 虚拟机右键菜单与独立设置窗口

日期：2026-12-31。用户要求：右键一台虚拟机弹出包含开机、关机、设置等一系列操作的列表菜单；设置打开独立页面，集中放这台虚拟机的所有设置选项，不再像此前一样内嵌在主页。

### 19.1 实现范围

- **右键菜单**：`MainWindow.xaml` 为 `VmList` 的每个 `ListBoxItem` 设置共享 `VmContextMenu`；`PreviewMouseRightButtonDown` 先找到命中的 VM 行并选中，`Opened` 把共享菜单绑定到 `MainViewModel`，菜单动作仍调用原有按钮处理器与确认逻辑。共 14 个动作与 4 条分组线：启动、打开控制台、原生剪贴板；正常关机、强制断电、暂停、继续、硬重置；保存状态、丢弃保存；设置…；导出…、完整克隆…、删除…。图标继续使用 Windows 自带 `Segoe MDL2 Assets`，删除项用危险色；自定义紧凑菜单行高 30 px、主题画刷动态取浅/深色，并加 `ScrollViewer` 使较小工作区可滚动而不截断。
- **状态驱动**：菜单项绑定 `CanStart`、`CanShutdown`、`CanTurnOff`、`CanPause`、`CanResume`、`CanReset`、`CanSave`、`CanDiscardSaved`、`CanConsole`、`CanUseNativeClipboard`、`CanOpenSettings`、`CanExportClone`、`CanDeleteVm`。忙碌或 VM 状态变化时由原 `RaiseActionStates()` 刷新；不改变任何 OperationId、确认、参数校验或特权边界。
- **独立窗口**：新增 `Views/VmSettingsWindow.xaml(.cs)`，由 `MainWindow.Settings_Click` 创建并 `ShowDialog()`，Owner 为主窗口、ShowInTaskbar=False、模态，因此不会同时为两台 VM 打开两个设置窗口。header“设置…”按钮与右键菜单打开同一入口。MainWindow 的详情 TabControl 只剩“概览”“检查点”，原“硬件”“USB 转发”页签和概览里的“编辑备注/重命名”按钮全部移除；主页保留的配置读数只是概览，不可编辑。
- **所有原有 VM 设置入口迁入六分类**：常规（只读身份、重命名、备注显示/编辑）；处理器与内存（vCPU、动态内存/缓冲等读数与两个编辑对话框）；网络适配器（添加、连接、断开、移除）；存储与介质（挂载已有盘、新建空白盘、卸挂载、挂载/更换/弹出 ISO、移除光驱）；启动顺序（列表、调整对话框）；USB 转发（刷新、启用/停用、逐台转发/归还、整设备风险提示）。保留 `HardwareHint` 的关机要求及各按钮禁用状态；右键 Setting 使用同一 `MainViewModel`，不复制后端状态，不新增写权限。
- **窗口行为**：修改运行中 VM 的硬件按钮淡化且处理器内有防护；离线 VM 的硬件按钮可用。设置窗口内有与主窗口一致的不透明忙碌遮罩，耗时操作期间关闭窗口会弹出与主窗口相同的警告。确认/表单以设置窗口为 Owner，显示在设置窗口前方；详细成功/失败与技术信息仍写入共享任务中心。所有设置动作是 1.0–1.3 已存在的类型化操作，本次没有新增后端命令。

### 19.2 静态与构建验证

- Debug 构建多次：0 警告、0 错误。对 `git show HEAD:src/HyperShell.App/Views/MainWindow.xaml.cs` 的旧方法清单做审计：原方法无一丢失；跨两个类的同名 `Info/Warn/Confirm/PickFolder/SaveDiagnosticScreenshot` 是各自私有辅助或诊断方法，不是同一类重复定义。
- XAML 事件接线审计：`MainWindow.xaml`、`VmSettingsWindow.xaml` 中所有 Click/Opened/SelectionChanged/MouseRightButtonDown 等处理器都能在对应 code-behind 找到；MainWindow 不再包含 EditNotes/Rename/SetCpu/SetMemory/AddNic/AttachDisk/MountIso/BootOrder/RefreshUsb/ToggleUsb 等内联编辑入口，TabItem 仅概览/检查点。
- Release 验证：88/88 单元测试通过，PowerShell 5.1 AST/BOM、112 个 Hyper-V 调用点/276 个命名参数、反射属性与模拟写入规则全部 PASS。`scripts/publish.ps1 -Configuration Release` 生成自包含 win-x64 ZIP（479 个文件，70,800,792 字节，SHA-256 `dee028e6afe89ae26cacf68076f4152b860e02c49406bc733baf130c6dd17f1d`）。最终解压目录中的发布 EXE 以 `--demo --select Windows10-Base --theme dark` 一次运行实际自渲染了深色主窗口、存储与介质设置窗口及右键菜单，均成功退出 0；状态栏 v1.4.0，设置/菜单可读且无缺项。归档检查含新三张图片、主/Worker 程序、BOM Host 与来宾助手，不包含临时探针、备份、源代码、密钥或真实 USB 配置。本次没有修改 Contracts、Worker 或 Host 脚本。

### 19.3 实际 WPF 自渲染

本会话桌面仍为锁屏（LogonUI 在运行），继续采用真实编译后的 WPF 程序 `--demo` 进程内自渲染与交互探针，不宣称物理鼠标人工验收。截图原件在 ignored 的 `artifacts/settings-menu/`，README 采用的非敏感示例归档到 `docs/images/`：

- 主页面浅色：仅“概览”“检查点”，右上有“设置…”入口，状态栏 v1.4.0，无内联备注编辑或硬件/USB 页签；更新 `docs/images/demo-overview.png`。
- 独立设置窗口：浅色常规（运行中 Ubuntu 样例，身份信息、备注、操作入口完整）；浅色处理器与内存（运行中样例，按钮禁用并显示只读提示）；深色处理器与内存、网络、存储、启动（已关机样例，全部相应按钮可用，数据绑定与分类选择正确）；深色 USB 转发（演示样例的设备列表、说明与占位状态完整，无裁切或重叠）。新增 `docs/images/vm-settings.png`（常规浅色）与 `vm-settings-dark.png`（处理器与内存深色）。
- 右键菜单视觉：真实 `ContextMenu` 在 WPF 进程内打开并用 `RenderTargetBitmap` 对弹出菜单本身渲染。首版行高 34 px 在受限工作区被裁掉底部删除项；检查发现菜单测量为 481.6 px 而全部子项合计更高，因此把普通行收紧为 30 px、保留上下组距并给模板添加垂直滚动兜底，重新测量菜单 225.6 × 480.8 px，18 个子项全部在画面内。最终浅色已关机 VM 与深色运行中 VM 分别检查：禁用/可用项、图标、红字删除项、五处分组线均清晰，`docs/images/vm-context-menu.png` 为已关机浅色样例。
- 菜单绑定对照：运行中样例启动/继续/丢弃保存/导出/克隆/删除禁用，打开控制台、原生剪贴板、正常关机、强制断电、暂停、保存状态、硬重置、设置可用；已关机样例启动、打开控制台、设置、导出、克隆、删除可用，其余禁用。截图只证明演示数据绑定，未把这些样例当作真实 Hyper-V 状态。

### 19.4 菜单动作交互探针与边界

曾临时加入仅诊断参数 `--menu-test` 使用的应用内探针，在真实 Debug WPF 进程中用演示后端打开菜单，并对菜单的 `MenuItem.ClickEvent` 发出实际路由事件；探针结果保存在 ignored 的 `artifacts/settings-menu/menu-interaction.txt`，随后已把源码恢复为不含探针的最终实现。全部检查 PASS：

1. 选中模拟的已关机 Windows10-Base；菜单确有 18 项（14 动作+4 分隔符）。启动、设置、导出、克隆、删除可用；关机、暂停禁用。
2. 触发菜单“启动”→演示状态从 Off 到 Running→“启动”自动禁用，“正常关机/暂停”自动启用，“导出”自动禁用。
3. 再次打开菜单触发“暂停”→Paused→“继续”启用、“暂停”禁用；再触发“继续”→Running→“继续”禁用。
4. 整个状态变更后“设置…”仍启用；未向真实 Hyper-V 发出任何命令，未改真实 VM 或 USB 状态。强制断电、正常关机、硬重置、丢弃保存、删除仍会进入各自原有确认框，探针没有绕过或自动确认危险操作。

**验收边界**：上述交互是真实 WPF 路由/绑定/异步状态机验收，但不是锁屏桌面上的物理右键点击或真实管理员 Worker 写入验收。物理指针右键、设置窗口实际鼠标切换分类和逐项点击表单需解锁桌面后人工体验；所有后端处理器从旧窗口移动而来、参数未改，后端能力与限制仍以 §§16–17 为准。关闭独立窗口不会撤销已派发给 Hyper-V 的操作。

## 20. 1.5.0：在资源管理器中显示与移动虚拟机文件

### 20.1 真实 Hyper-V 行为与最终 cmdlet

- 只用专用测试 VM 做写验证；用户的 `Lab-Debian` 仅作只读查询。最初尝试 `Move-VM` 做本机重定位时，Hyper-V 对 localhost/本机主机目标返回 `VirtualizationException: 序列不包含任何匹配元素`，未移动任何文件。核对本机存储迁移语义后改用官方 **`Move-VMStorage -VM <VM> -DestinationStoragePath <最终根目录>`**。
- 在该主机对隔离的 `HSG-Test-Move-*` VM 试运行成功：`DestinationStoragePath` 直接成为新根目录；布局为 `<目标>\Virtual Hard Disks\system.vhdx` 与 `<目标>\Virtual Machines\<GUID>.vmcx/.vmgs/.VMRS`，没有多嵌套一层 VM 名。原位置的文件由 Hyper-V 移走，不是应用用 `Remove-Item` 删除。
- 实际 `.VMCX` 位置从 `root/virtualization/v2` 的 `Msvm_VirtualSystemSettingData`（Realized、匹配 VM 的 `ConfigurationID`）的 `ConfigurationDataRoot + ConfigurationFile` 解析；`Get-VM.ConfigurationLocation` 本身只是根目录。真实 Lab-Debian 的只读查询解析到了存在的 VMCX，且枚举到实际引用中的两块磁盘。

### 20.2 真实管理员 Worker 端到端

驱动为 ignored 的 `artifacts/vm-move/VmMoveHarness`：编译后以管理员上下文启动它，再启动仓库最新的真实 `HyperShell.Worker.exe`，使用命名管道握手、类型化请求和真实 `HyperShell.Host.ps1`。结果在 ignored 的 `artifacts/vm-move/real-worker.log`，退出码 0，`HARNESS_FAILURES=0`、`HARNESS_COMPLETE`。

1. `ListVms` 只匹配到一台专用 `HSG-Test-Move-258547`（GUID `d27193ca-59c7-49ef-922e-2ac8d6497843`），当时为 Off；`Lab-Debian` 同时可见，仅作为对照。
2. `GetVmFileLocations` 成功返回测试 VM 的实际 VMCX、所在目录、存储根和 VHDX，均存在且 SnapshotCount=0；对真实 Lab-Debian 的只读查询也成功。带多余 `path` 参数的位置读取被 `VALIDATION_FAILED` 拒绝。
3. 对运行中的真实 RK 发 `MoveVm` 做负向探测，在发出任何存储操作前被后端状态闸门拒绝 `INVALID_STATE`；其注册路径未被写入。
4. 对专用测试 VM 拒绝 `..\escape` 文件夹、UNC 父目录、不存在的父目录、已存在的最终目录、位于当前 VM 根目录内部的目标。每个拒绝后重新读取注册位置及实际文件，确认配置、磁盘、注册根均未改变。
5. 通过 Worker `MoveVm` 将测试 VM 从 `artifacts\vm-move\lab\destination` 实际迁移到 `artifacts\vm-move\lab\relocated\relocated-090102`，`success=true`。重新读取：新 `Virtual Machines\<GUID>.VMCX` 和 `Virtual Hard Disks\system.vhdx` 存在且非空，旧配置与旧磁盘已不存在；注册 ID 与名称不变，Off 状态、`GetVmDetail` 的磁盘路径和结果 `movedTo/movedDisks` 全部吻合。
6. 再次以同一目标请求被 `RESOURCE_BUSY` 拒绝，没有重试覆盖或搬动。之后第二次真正迁移到 `artifacts\vm-move\lab\second\round-trip` 成功；第一目标的磁盘已不在，第二目标的新配置和磁盘存在。
7. 两个移动完成后再次只读核对真实 Lab-Debian 的 VMCX、两个磁盘与注册位置，全部与开始前一致。应用没有发出任何针对真实 RK 的移动或写命令。

### 20.3 自动化合同与模拟安全检查

- `dotnet` Release 测试共 **111** 项通过，新增 `VmMoveContractTests`：操作种类/风险/电源约束、18 组路径和文件夹名正反例、缺 VM GUID、额外字段脚本/覆盖参数拒绝、预览只调用 `Move-VMStorage` 并对带单引号的目标正确转义、位置和结果 JSON 往返。
- 宿主静态审计仍通过：UTF-8 BOM 与 PowerShell 5.1 AST、124 个 Hyper-V cmdlet 调用点及 300 个命名参数解析、属性/指标检查。真实写命令仍仅静态审计和模拟执行，除已明确记录的专用测试 VM 外没有对其他真实 VM 做写验收。
- `scripts/test-host-rules.ps1` 新增离线迁移模拟：Running、检查点、其他 VM 直接共享盘、其他 VM 检查点引用的 VHD 父盘、已存在目标、目标嵌套、重解析点均被拒绝且 `Move-VMStorage` 未被调用；成功后返回/核验实际目标路径且无删除；模拟命令抛错返回 `MOVE_INCOMPLETE` 并带当前注册位置，未删除或重试；模拟返回后位置不一致得到 `MOVE_UNCONFIRMED`，不误报成功。最终规则脚本全部通过。

### 20.4 实际 WPF 菜单自渲染

- 重新用真实 Debug 构建的 `HyperShellGui.exe --demo --menu-shot` 渲染并读取 sidecar 的尺寸、子项列表与图像。菜单现有 **20 个子项（16 动作 + 4 分隔线）**；普通行高由 30 收紧到 26（实测 25.6），最终菜单约 **225.6 × 464.8 px**，desired 与 render 相等，全部行可见，无底部截断。
- 浅色、已关机演示 VM：`移动…`与`在资源管理器中显示`均启用；原已关机动作状态不变。图像更新为 `docs/images/vm-context-menu.png`。
- 深色、运行中演示 VM：`移动…`禁用，`在资源管理器中显示`仍启用；图标与中文单行并列，无缺字；原运行中动作状态不变。深色证据在 ignored `artifacts/vm-move/menu-running-dark.png`，未宣称它是实机右键鼠标点击结果。
- 新增两个入口图标使用 Segoe MDL2 Assets 的 `E8DE`（移动）和 `E838`（在资源管理器中显示）。代码中先读取并验证后端位置再进行本机 Explorer 启动；演示后端只返回内存路径，不实际打开窗口。此次没有在真实桌面上用物理鼠标逐项点击新的表单或 Explorer；真实路径读取与迁移由管理员 Worker 实测，表单/Explorer 启动路径与菜单绑定可编译并已自渲染，验收边界在此明确保留。

### 20.5 测试 VM 与临时文件清理

- 只对精确 GUID/名称 `HSG-Test-Move-258547` 且当时状态 Off 的专用 VM 执行 `Remove-VM -Force` 移除注册，没有碰其他 VM；清理结果记录 ignored `artifacts/vm-move/cleanup-result.txt`：`REMOVED_TEST_VM`、`REMAINING_HSG_TEST=0`、`REAL_STILL_PRESENT=1`。
- 删除仅用于测试的 ignored `artifacts/vm-move/lab` 目录；未对真实 Lab-Debian 运行、磁盘、USB 配置做任何移动/停用/重绑。保留 ignored 的日志、驱动源码与截图供审计，不纳入发布 ZIP。

## 21. 1.6.0：单一目标目录与受测的直接子目录迁移

### 21.1 1.5.0 限制的背景与原生实测

- 1.5.0 的对话框要求分别填写父目录和一个新文件夹名，后端把任何位于当前存储根目录内部的目标都保守拒绝；这个限制阻止用户把共享模板根下的 VM 整理到 `…\Hyper-V\Lab-Debian` 这样的直接子文件夹。§20 记录的是 1.5.0 当时的行为和测试。
- 1.6.0 在新建的专用 `HSG-Test-Move-*` VM 上实测原生 `Move-VMStorage`：当前根目录为 `artifacts\vm-move\lab2\source\empty-target`，目标是它的新直接子文件夹 `…\empty-target\Lab-Move-Test`。命令成功，重新 `Get-VM` 得到的注册根就是该目标，实际 VHDX 位于 `…\Lab-Move-Test\Virtual Hard Disks\system.vhdx`，配置及伴随状态位于其 `Virtual Machines\<GUID>.vmcx/.vmgs/.VMRS`。独立文件枚举确认旧根下只留下 Snapshots、Undo Log Configuration、Virtual Machines、Virtual Hard Disks 等空目录，原 VMCX/VHDX 已由 Hyper-V 移走，应用没有删源文件。
- 同一专用 VM 在原生探测中还成功迁入一个预先创建的空目录，并返回该目录为新的注册根；说明“浏览后选择一个现有的空文件夹”可以作为目标。

### 21.2 真实管理员 Worker 的单一 `destinationPath` 端到端

驱动仍在 ignored `artifacts/vm-move/VmMoveHarness`，重新编译后以管理员上下文启动它，加载最新 Debug `HyperShell.Worker.exe`、`HyperShell.Host.ps1` 与 Contracts。结果 `artifacts/vm-move/real-worker-v160.log`：进程退出 0，`HARNESS_FAILURES=0`、`HARNESS_COMPLETE`。专用 VM 为 `HSG-Test-Move-442037`（GUID `0a56df5e-b015-43a0-bfb0-dde5053040eb`，Off，无检查点）。当时真实 `Lab-Debian` 为 Off，测试只读取它的位置，没有向它发送任何写请求。

1. `GetVmFileLocations` 读取专用 VM 当时的嵌套存储根、存在的配置和唯一 VHDX，并确认 SnapshotCount=0。真实 Lab-Debian 仅作只读基线：注册根 `D:\Hyper-V`、VMCX 和两个现有磁盘路径均记录。
2. 旧的两字段 `destinationRoot/folderName` 报文被新校验拒绝 `VALIDATION_FAILED`，不能作为绕过。带 `..` 的路径、UNC、盘符根目录 `C:\`、含通配符的目录段都在契约层被拒绝。父目录不存在返回 `PATH_INVALID`；已有非空目录返回 `RESOURCE_BUSY`，其中标记文件保持原样；位于当前根内但超过一层的目标 `…\Virtual Hard Disks\too-deep` 返回 `PATH_INVALID`；以当前非空存储根自身为目标也被拒绝。每次拒绝后重读注册和文件，确认全在原位。
3. 正向一：直接传完整目标 `…\empty-target\Lab-Move-Test\Lab-Debian`（当时根下的新直接子目录）。Worker 返回 `success=true`，`movedTo` 精确等于目标，`movedDisks` 只有目标下 `Virtual Hard Disks\system.vhdx`。重读位置与详情确认 VMCX、VHDX 已在新目录且可读，旧位置的 VMCX、VHDX 不再存在，VM ID/名称/Off 状态不变。
4. 正向二：创建并确认 `artifacts\vm-move\lab2\picked-existing-empty` 完全为空，直接把它作为 `destinationPath`。Worker 迁移成功，`movedTo` 和新的注册根都是该已有空目录，Hyper-V 在其内生成了 `Virtual Machines\<GUID>.VMCX` 和 `Virtual Hard Disks\system.vhdx`；前一个直接子目录的配置与磁盘已不在。再次以现在已含文件的同一目录为目标，返回 `RESOURCE_BUSY`，注册和最终文件保持不动。
5. 收尾再次只读查询真实 Lab-Debian：存储根、VMCX 和两个 VHDX 路径与开始时相同，文件均存在。真实 VM 未被移动或改写。

### 21.3 合同与模拟安全规则

- `MoveVm` 白名单现只接受 `destinationPath`；新增 `InputRules.IsLocalDirectoryPath` 校验完整本机目录、禁止盘符根、目录穿越、通配符、保留设备名、尾部点/首尾空白；Host 独立做规范化、分段检查与父目录存在性验证。
- Release 全量测试 **113 项通过**。新增 Theory 覆盖有效含空格/中文/正斜杠/尾部分隔符路径，以及盘符根、相对/UNC、`..`、`.`、冒号、通配符、保留设备名、尾部点、前导空格等拒绝；另有旧字段注入、无 VM GUID、附带覆盖/脚本字段拒绝、完整目标作为单个原生参数且正确单引号转义、位置/结果序列化往返。
- `scripts/test-host-rules.ps1` 的模拟后端验证：Running、检查点、共享盘、其他 VM 检查点引用的父盘、非空目标、缺失父目录、已有非空祖先、比直接子目录更深的目标、重解析点磁盘均不会调用 `Move-VMStorage`，原磁盘和删除记录不变；成功场景包括新目录、已有空目录和当前根的新直接子目录，结果路径与磁盘一一匹配且没有调用删除；模拟抛错得到 `MOVE_INCOMPLETE` 并保留当前路径，模拟返回后位置不一致得到 `MOVE_UNCONFIRMED`，均不误报或自行清理。静态审计仍通过 PowerShell 5.1 BOM/AST、124 个 cmdlet 调用点、300 个命名参数。

### 21.4 实际 WPF 对话框自渲染

- 生产 `MoveVm_Click` 与诊断入口共用同一个 `CreateMoveVmDialog` 构建方法，避免演示截图与实际表单字段不同。仅新增 `--move-shot` 诊断参数构造并显示演示表单；它不点击确定、不调用 `MoveVm`，不操作真实 VM。
- 演示模式选中 Off 的 `Windows10-Base`，真实 Debug 构建自渲染到 ignored `artifacts/vm-move/move-dialog-final.png`：完整窗口约 540 × 529，浅色对话框中只有一个“目标目录（完整路径，可直接输入新路径或浏览选择已有空文件夹）”标签、一个带默认建议路径的可编辑文本框、一个“浏览…”按钮和取消/确定按钮。原先的“目标父目录”和“新的虚拟机文件夹名”两个字段不再出现。采用的非敏感演示截图归档为 `docs/images/vm-move-dialog.png`。
- 这说明最终编译的 WPF 表单布局/默认值绑定可正常渲染；没有声称进行了真实鼠标的浏览、输入和确认点击。真实目标路径处理和实际移动由上述 Worker 端到端覆盖。

### 21.5 本轮专用资源清理

- 测试结束只对精确 GUID/名称且状态 Off 的 `HSG-Test-Move-442037` 执行管理员 `Remove-VM -Force` 移除测试注册；ignored `artifacts/vm-move/cleanup-v160-result.txt`：`REMOVED_TEST_VM`、`REMAINING_HSG_TEST=0`、`REAL_STILL_PRESENT=1`、`REAL_STATE=Off`、`REAL_PATH=D:\Hyper-V`。
- 删除仅由本轮创建的 ignored `artifacts/vm-move/lab2` 测试目录。没有移动/编辑真实 Lab-Debian 的 VMCX/VHDX、没有更改其 USB 转发或其他设置；本轮没有执行任何实际用户 VM 的重定位。

## 22. 1.6.1：右键菜单按 VirtualBox 顺序重排

### 22.1 对照与最终顺序

用户提供了 VirtualBox 的右键菜单截图。只调整 HyperShellGui 已有条目的位置与分组，没有添加未实现的 VirtualBox 功能，也没有改写动作处理器、快捷键（截图里的访问键属于 VirtualBox）、启用条件或确认框。

| 顺序 | HyperShellGui 条目 | 与 VirtualBox 截图的对应关系 |
| --- | --- | --- |
| 第一组：管理 | 设置…、完整克隆…、移动…、导出…、删除… | 对应最上方“设置、复制、移动、导出、删除”。HyperShell 的克隆是完整离线克隆，导出是本机导出；保留现有名称和红色删除样式。 |
| 第二组：电源与运行状态 | 启动、暂停、继续、硬重置、正常关机、强制断电 | 对应启动、暂停、重置/重启、停止类动作，集中放在管理之后。我们保留独立的“继续”和两种关机；硬重置对应原生 Reset。 |
| 第三组：控制台 | 打开控制台、原生剪贴板 | VirtualBox 截图中没有这两个同名项，因此单列成组，不打断管理与电源区的顺序。原生剪贴板仅是运行中的 VMConnect 快捷入口。 |
| 第四组：保存状态 | 保存状态、丢弃保存 | 放在运行控制之后；丢弃保存对应 VirtualBox 的清除已保存状态一类操作。 |
| 第五组：文件位置 | 在资源管理器中显示 | 对应截图中靠下的同名操作，保留在底部独立一组。 |

VirtualBox 的导出到云、移动到编组、创建桌面快捷方式、排序、搜索等条目在 HyperShellGui 没有对应后端，本轮未加入；条目总数仍为 16 个动作 + 4 条分隔线。

### 22.2 最终 WPF 自渲染检查

- Debug 全解决方案构建成功，0 警告、0 错误。用真实 Debug `HyperShellGui.exe --demo --theme ... --select ... --menu-shot ...` 进程内打开实际 `ContextMenu` 并渲染；只读演示数据，没有操作真实 VM，也没有用物理鼠标点击菜单项。
- 浅色/已关机 `Windows10-Base`：ignored `artifacts/vm-move/menu-vb-off-light.png`。读图顺序确认为设置…、完整克隆…、移动…、导出…、删除… ｜ 启动、暂停、继续、硬重置、正常关机、强制断电 ｜ 打开控制台、原生剪贴板 ｜ 保存状态、丢弃保存 ｜ 在资源管理器中显示。管理动作和启动、打开控制台、显示文件可用；Off 不适用的暂停/继续/重置/关机、原生剪贴板及保存类动作淡化。此图归档为 `docs/images/vm-context-menu.png`。
- 深色/运行中 `Ubuntu-24.04-Lab`：ignored `artifacts/vm-move/menu-vb-running-dark.png`。顺序与浅色相同；设置、暂停、硬重置、正常关机、强制断电、打开控制台、原生剪贴板、保存状态、在资源管理器中显示可用；已运行的启动、不可用的继续、需要离线的克隆/移动/导出/删除及不适用的丢弃保存禁用，图标/中文/分隔线在深色下仍清晰。
- 两侧 sidecar 均为 `count=20`，desired 与 render 均为约 **225.6 × 464.8 px**，全部子项可见，无裁切；菜单模板、行高、图标及绑定未改。真实 VM 的 Hyper-V 注册、磁盘或 USB 状态未因本次 UI 检查改变。

## 23. 1.6.2：便携 ZIP 自带单一版本顶层目录

### 23.1 需求与实现

- 用户指出旧发布包把约 480 个文件直接放在 ZIP 根，选择“解压到当前目录”会把大量文件和目录散落到当前目录。1.6.2 起只改变归档布局：ZIP 包含显式顶层目录 `HyperShellGui-1.6.2-win-x64/`，全部程序、运行时、文档、截图和 `guest/linux/hsg-usb-guest` 都在其下。
- `scripts/publish.ps1` 不再直接采用会把 Windows 路径反斜线写入条目的调用；改为用 `ZipArchiveMode.Create` 写一个明确的 `HyperShellGui-1.6.2-win-x64/` 目录条目，再将发布目录的文件逐一保存为 `HyperShellGui-1.6.2-win-x64/<相对路径>`，统一使用正斜线。发布后脚本自己打开归档检查每个条目都在唯一前缀下，并统计非目录条目必须等于 bundle 的 480 个文件；任何散落根目录的条目、路径前缀不符或数量丢失都会使发布失败。
- 解压后的运行方式：打开唯一顶层文件夹，双击其中的 `HyperShellGui.exe`；与旧版的启动方式相同，只是双击前多进入一层版本目录。旧版本 ZIP 已发布且保持原样。

### 23.2 归档与真实解压烟测

- 最终 `artifacts/release/HyperShellGui-1.6.2-win-x64.zip` 独立只读检查：共 **481 个条目 = 1 个目录条目 + 480 个文件条目**；去除根自身后的 `TOP_LEVEL` 只返回 `HyperShellGui-1.6.2-win-x64`；`OUTSIDE_EXPECTED=0`、`BACKSLASH_ENTRIES=0`。确认 `HyperShellGui.exe`、`HyperShell.Worker.exe`、`HyperShell.Host.ps1`、`README.md`、`docs/VALIDATION.md`、菜单截图和 Linux 来宾助手都在版本目录内。
- 在全新的 ignored `artifacts/zip-extract-check` 空目录执行标准 Info-ZIP `unzip -q`（等价于把归档解压到当前空目录）：`UNZIP_EXIT=0`、无路径警告；解压根 `find -mindepth 1 -maxdepth 1` 只返回一个目录 `HyperShellGui-1.6.2-win-x64`；其下文件总数 480。
- 直接从解压后的嵌套路径运行 `HyperShellGui-1.6.2-win-x64\HyperShellGui.exe --demo --screenshot …`：进程退出 0，自包含运行与 WPF 界面成功，自渲染图状态栏显示 v1.6.2；非敏感演示截图更新 `docs/images/demo-overview.png`。这是演示模式烟测，没有对真实 VM 发出请求。
- 最终压缩包 SHA-256 以 `artifacts/release/HyperShellGui-1.6.2-win-x64.zip.sha256.txt` 为准；归档与发布目录中的 README、验证记录、截图及程序再次核验一致。构建与测试不改变真实 `Lab-Debian` 的注册、磁盘或 USB 状态。


## 24. 1.6.3：可执行文件与窗口的统一应用图标

### 24.1 图标设计与嵌入

- **问题**：1.6.2 发布的 `HyperShellGui.exe` 没有应用图标资源；用 `System.Drawing.Icon.ExtractAssociatedIcon` 从旧包提取，得到的是 Windows 默认的通用程序图标。Explorer、快捷方式及新启动的窗口因此没有 HyperShellGui 的辨识标识。
- **设计**：新增原创图标源预览 `docs/images/app-icon.png`，主图形是饱和蓝色圆角方块，上方偏亮的天蓝过渡到下方深蓝，带克制的亮边与内侧阴影；前景是粗圆端白色命令提示符 `>` 和青色圆端光标下划线 `_`，呼应 HyperShellGui 的本机命令行外壳管理界面。图标由脚本绘制，不包含第三方素材，不使用文字字体，不依赖生成式图片。
- **资源**：`src/HyperShell.App/Assets/HyperShellGui.ico` 共 174,896 字节，含 16、20、24、32、40、48、64、96、128、256 共十种尺寸；小尺寸为兼容传统 Win32 图标消费者的 32 位 BGRA DIB 帧（带 AND 透明度掩码），256 为 PNG 压缩帧。先生成 1024px 母版，再以 LANCZOS 缩放，16/20/24px 做轻微锐化，使任务栏小图标的白色箭头与青色光标仍可区分。
- **工程接入**：`HyperShell.App.csproj` 将 `Assets\HyperShellGui.ico` 同时设为 `ApplicationIcon`（由编译器嵌入 PE 图标组）与 WPF `Resource`。`MainWindow.xaml` 和独立 `VmSettingsWindow.xaml` 都设置同一 pack URI 的 `Icon`；这样应用 EXE、主窗口标题栏/任务栏与设置窗口视觉一致。后台 `HyperShell.Worker.exe` 不显示界面，未增加其图标。
- **发布回归闸门**：`scripts/publish.ps1` 打包前读取发布目录的 `HyperShellGui.exe` 内嵌图标，并与受版本控制的源 ICO 的 32px 帧比较全部 1024 个 ARGB 像素；不等或尺寸异常即发布失败。成功时日志明确输出 `Application icon: embedded (32x32 resource matches Assets/HyperShellGui.ico)`。

### 24.2 实际验证与边界

- Debug 构建 0 警告 0 错误；从 Debug EXE 提取的 32×32 图标中心色为 `#FF6A9BE3`，透明圆角外缘保留，画面是白色 `>` 与青色 `_`，不再出现旧包的通用占位图标。以 `System.Drawing.Icon` 独立加载源 ICO 的 16、20、24、32、40、48、64、96、128 帧均成功，32px 源帧与从 EXE 提取的 32px 位图 `DIFFERING_PIXELS=0`。
- `scripts/test.ps1 -Configuration Release`：**113 项测试通过**，0 失败；宿主 PowerShell 5.1 AST/BOM、124 个 Hyper-V cmdlet 调用点/300 个命名参数及模拟写规则全部通过。
- `scripts/publish.ps1 -Configuration Release` 退出 0，生成 1.6.3 自包含 win-x64 ZIP；日志确认版本顶层目录 `HyperShellGui-1.6.3-win-x64/`、图标资源匹配、bundle 481 个文件。归档终值见发布目录 `.sha256.txt`。
- 从最终自包含发布目录运行 `HyperShellGui.exe --demo --screenshot …` 退出 0，主窗口成功加载 pack 图标并正常渲染；自渲染图状态栏为 v1.6.3，`docs/images/demo-overview.png` 已更新。本轮没有向真实虚拟机或 USB 设备发送操作；窗口/任务栏图标的 OS 外观由 WPF `Window.Icon` 和嵌入资源保证，未把应用内自渲染图当作 Windows 标题栏截图。
- 验证时检测到已有较早启动的 HyperShellGui 实例在运行（早于本轮修改），没有关闭或打断它；新图标需退出旧实例并运行 1.6.3 后可见。


## 25. 1.6.4：“硬重置”更名为“重启电源”

### 25.1 用户意图与实现

- 用户指出“硬重置”容易被误解为把系统或磁盘重置/格式化，明确要求改名为 **“重启电源”**。这是术语澄清，不更改底层动作。
- `OperationId.ResetVm` 枚举与请求协议保持原名以兼容已有记录；只把面向用户的目录标题改为“重启电源”。工具栏中文标签、`AutomationProperties.Name` 读屏名称、工具提示、右键菜单和确认框标题/问题全部同步。
- 后端原有实现实际调用 `Restart-VM -VM $vm -Force -Confirm:$false -ErrorAction Stop`（此前口头将其说成 `Reset-VM` 不准确）；`Restart-VM -Force` 的强制重启语义、Running 状态闸门和 Disruptive 风险等级均不变。宿主无效状态与操作成功消息也改用“重启电源”。
- 工具提示说明“类似断电后立即重新上电；不会清除虚拟磁盘”。确认框明确说明：强制重启虚拟机电源，类似突然断电后立即上电，不是客户机内部正常重启；未保存内存数据可能丢失，写入中的磁盘可能受损；**不会格式化虚拟磁盘或还原检查点**，虚拟机会从现有启动盘重新启动。风险确认仍默认危险样式，行为没有放宽。
- README 功能列表、操作步骤、风险说明与截图同步使用新名称，并新增“清晰的电源术语”说明。`docs/development-plan.md` 是历史计划原始记录，保留其旧称。

### 25.2 验证与边界

- `ContractTests` 在原有风险断言旁追加 `OperationCatalog.Get(OperationId.ResetVm).Title == "重启电源"`，防止目录标题回退。1.6.4 Release 回归 **113 项通过**、0 失败；PowerShell 5.1 AST/UTF-8 BOM、124 个 Hyper-V 调用点/300 个命名参数及模拟写规则均通过。
- 发布脚本成功生成 `HyperShellGui-1.6.4-win-x64`，归档仍只有一个版本顶层目录，EXE 嵌入图标逐像素核验通过。
- 从自包含发布版真实 WPF 演示模式自渲染：主窗退出 0，顶部八个生命周期按钮仍单行，原位置现在显示环箭头图标与“重启电源”；独立渲染右键菜单退出 0，尺寸 225.6×464.8、20 个子项全部容纳，电源组显示“重启电源 / 正常关机 / 强制断电”。`docs/images/demo-overview.png` 与 `docs/images/vm-context-menu.png` 已刷新为 1.6.4 截图。
- 本次未对真实虚拟机执行重启电源（只改名称/说明和既有命令的调用转发），没有改变真实 VM、USB 或磁盘状态。


## 26. 1.6.5：首次公开 GitHub 仓库的脱敏与源码发布

### 26.1 公开范围与脱敏处理

- 用户要求把项目推送到其 GitHub 账号并作为公共仓库。推送前只读核对：GitHub CLI 已登录账号 `vbcssc`，同名仓库尚不存在，本地没有 remote，工作树干净。
- 公开的是 **源码、文档和脱敏截图**。`artifacts/`、构建输出、安装缓存、开发期测试账本、原始日志、真实配置和私钥从不纳入 Git 跟踪。便携 ZIP 不提交进仓库，README 已明确克隆后需从源码构建；没有自动创建 GitHub Release 或上传二进制附件。
- 公开前审计发现，积累式验证文档含实际个人用户名、内网 IP、USB 设备序列号、VM 显示名/GUID 和本机目录，旧截图还含真实主机名、来宾登录名/IP/设备列表。为避免把这些信息发布到不可撤回的公开历史，保留本地原始历史为私有分支，公开 `main` 采用**脱敏工作树的单一无父初始提交**；旧提交、旧截图 blob 和开发日志不上传。公共提交作者邮箱使用 GitHub noreply 地址。
- 文本脱敏范围：个人登录名统一为 `developer`；本地私有 IP 和宿主网关映射为 RFC 5737 文档地址 `192.0.2.39` / `192.0.2.1`；USB 设备序列号改为 `DEMO00000001`；真实 VM 名称/磁盘样例名改为 `Lab-Debian` 等通用名称，个人示例路径改为 `D:\Hyper-V`，VM GUID 前缀改为 `A1B2C3D4`；验证文档中历史持久化设备 GUID 改为合成值。契约测试只改输入夹具，仍覆盖合法私钥、非法主机/端口/用户名/路径与 USB 注入拒绝，不改变校验规则。
- `DemoBackend` 的演示主机名固定为 `DEMO-HOST`，不再读 `Environment.MachineName`；演示 USB 序列号改为合成值。这既避免截图/演示泄露运行者主机身份，也不接触真实 Hyper-V 或 USB。
- 移除 `docs/images/usb-forwarding.png`（真实环境旧界面）、`docs/images/demo-dark-hardware.png` 和 `docs/images/vm-settings-dark.png`（过期版本且未被当前 README 使用）。`docs/images/vm-settings.png` 由修改后的脱敏演示后端重新自渲染，显示 `DEMO-HOST` 与内存随机合成 GUID；`demo-overview.png` 更新为 1.6.5，其他保留截图为已检查的演示/合成内容。验证记录保留历史测试事实，但顶部和 README 均声明地址、账号、序列号是脱敏占位值，不是可连接凭据。

### 26.2 回归验证

- 脱敏后 Debug 构建成功；`scripts/test.ps1 -Configuration Release`：**113 项通过**、0 失败；PowerShell 5.1 AST/UTF-8 BOM、124 个 Hyper-V cmdlet 调用点/300 个命名参数和模拟写规则均通过。
- 脱敏版 1.6.5 的自包含发布脚本退出 0，图标资源核验通过，归档保留单一版本顶层目录，bundle 为 478 个文件（移除三张不公开的旧截图）。从发布目录运行 `--demo --screenshot` 退出 0，状态栏 v1.6.5；设置窗口演示自渲染退出 0，显示脱敏的 `DEMO-HOST`。本轮只做本地构建、演示渲染和发布校验，没有对真实 VM/USB 发命令。


## 27. 1.6.5：采用 MIT License

- 用户明确选择 MIT License。仓库根新增标准 SPDX `MIT License` 原文，版权声明为 `Copyright (c) 2026 vbcssc`；README 新增“许可证”说明，既概述允许的使用、修改、分发、再许可和销售权利及保留声明义务，也明确软件按“原样”提供、不附带担保，完整条款链接到根 `LICENSE`。
- `scripts/publish.ps1` 在生成 ZIP 前将根 `LICENSE` 复制到版本目录，并把 `LICENSE` 纳入必需文件列表；以后若漏打许可证，发布校验会失败。自包含便携包因此同时包含程序、文档与许可证文本。
- 这是许可与归档元数据变更，不改变应用逻辑。此前 1.6.5 脱敏后 Release 回归的 113 项通过结果继续适用；本轮重新运行发布脚本复核归档仍为单一版本顶层目录、图标和必需文件校验通过，并确认 `.zip` 内的 `LICENSE` 与仓库原文 SHA-256 一致。


## 28. 1.6.6：关闭主窗口最小化到系统托盘

### 28.1 行为与实现

- 用户要求允许点击关闭按钮最小化到托盘。普通启动下，点击主窗口 X 或按 Alt+F4 触发 WPF `Closing` 时取消真正关闭，停止界面轮询定时器，调用 `Hide()` 从任务栏隐藏，并保持主视图模型、管理员 Worker、常驻宿主和所有虚拟机运行。后台正在执行的已提交操作不会被取消。
- 新增 `Services/TrayIconHost.cs`：使用 .NET Windows Desktop 自带的 WinForms `NotifyIcon` 托管系统托盘图标，图标从已嵌入的 `Assets/HyperShellGui.ico` 按当前小图标尺寸载入。右键菜单只有“显示主窗口”和“退出 HyperShellGui”；左键单击图标触发恢复事件。托盘宿主只在首次关闭到托盘时创建，`IDisposable` 负责移除图标并释放菜单/图标。
- 恢复时 `Show()`、必要时从 Minimized 恢复为 Normal、激活并调用 `SetForegroundWindow`，随后重新启动轮询定时器。首次隐藏调用一次 `ShowBalloonTip` 告知仍在运行及如何退出；Windows 通知设置可能抑制气泡，但托盘图标和菜单独立存在。活动面板记录“主窗口已最小化到托盘”。
- 只有托盘菜单“退出 HyperShellGui”（以及系统注销/关机触发的 `SessionEnding`）设置真实退出标志并关闭窗口；`Closed` 释放托盘图标和后台后端。若 `MainViewModel.IsBusy`，托盘退出先恢复主窗口并沿用原来的警告确认，选“否”保持驻留，选“是”才退出。诊断截图启动（`--screenshot`、`--menu-shot`、`--settings-shot`、`--move-shot` 等）不启用托盘拦截，保证自动退出的开发烟测仍正常结束。
- `HyperShell.App.csproj` 启用 `UseWindowsForms` 并移除其隐式全局 `System.Windows.Forms` / `System.Drawing` using，避免与 WPF 的 `Application`、`Button`、`Brush` 等类型冲突；共享运行时图标和托管在 Windows Desktop 内，不需要新增第三方 NuGet。发布脚本要求 bundle 包含 `System.Windows.Forms.dll` 与 `System.Drawing.Common.dll`，并继续校验图标、许可证、宿主 BOM 和归档根目录。

### 28.2 实际验证与边界

- Debug 与 Release 构建均 0 警告 0 错误。真实 WPF 进程内诊断开关 `--tray-self-test <结果文件>` 使用正常深色/浅色窗口和 DemoBackend，但启用与普通启动相同的关闭到托盘路径：先调用 WPF `Close()`（与标题栏关闭进入同一 `Closing` 生命周期），再由实际托盘右键菜单项 `PerformClick()` 恢复和退出。结果文件记录：
  ```text
  STARTED visible=True state=Normal
  AFTER_CLOSE visible=False hidden=True trayCreated=True exitRequested=False
  AFTER_SHOW_MENU visible=True state=Normal timer=True exitRequested=False
  ```
  进程在菜单退出后正常结束，退出码 0；Debug 与最终自包含 Release 发布版各实测一次，均得到相同结果。说明关闭被拦截为隐藏而非退出、托盘宿主确已创建、恢复后窗口可见且轮询恢复、菜单退出会释放进程。
- `scripts/test.ps1 -Configuration Release`：**113 项测试通过**，0 失败；PowerShell 5.1 AST/BOM、124 个 Hyper-V cmdlet 调用点/300 个命名参数及模拟写规则通过。自包含 `--demo --screenshot` 诊断仍退出 0，概览图状态栏更新为 v1.6.6；更新 `docs/images/demo-overview.png`。
- 验证边界：上述为真实 WPF/WinForms 进程和菜单事件级自动验证，不是对物理鼠标在任务栏单击图标、系统通知气泡外观或 Windows 专注助手行为的截图验收；“操作进行中”模态确认分支也未在真实长任务中自动点击（未干扰真实 VM 或 USB）。实现不关闭虚拟机，真正的进程退出只由托盘退出或系统结束会话触发。

## 29. 1.7.0：动态 VHDX 离线回收空间

### 29.1 需求与界面

- 用户要求在各虚拟机的“设置 → 存储与介质”页为每块磁盘增加“回收空间”按钮并实现功能。目标是在不删除磁盘、不格式化来宾文件系统的前提下缩小宿主机上的动态 VHDX 文件。
- `OperationId.ReclaimVmDiskSpace` 加入类型化白名单，目录标题“回收磁盘空间”、写操作、风险等级 Disruptive，只允许 `Off` 状态且必须携带目标 VM GUID。请求只接受一个经校验的本机绝对 `.vhdx` 路径，拒绝 `.vhd`、UNC、`..`、额外参数、脚本覆盖或缺失/非法 VM。只读预览展示只读挂载、`Optimize-VHD -Mode Full`、卸载，不包含删除命令。
- 宿主 `GetVmDetail` 对每个挂载盘只读查询 `Get-VHD` 的 `VhdFormat/VhdType` 与 `Get-Item.Length`，在 `VmDiskInfo` 中返回格式、类型、宿主实际文件大小。设置页磁盘行显示例如“SCSI 控制器 0 / 位置 0 · 动态扩展 VHDX · 宿主文件 26.90 GB”，旁边有“回收空间”和“移除挂载”两个按钮。仅 `VHDX + Dynamic` 且 VM 已关机、没有检查点、当前不忙时新按钮启用；固定盘、差异盘、旧式 VHD、运行中或带检查点 VM 的按钮禁用并显示解释性工具提示。
- 点击后先显示确认框，明确只读挂载与完整压缩、磁盘归属 VM 必须保持关机、可能耗时较长、勿强制终止、建议备份。仍只清理由来宾已丢弃或清零的宿主空闲块，不登录来宾；若 Debian 等删除了文件但未 `fstrim`/清零，文件未必变小。
- 成功后以信息框和主窗口任务中心同时反馈。结果新增 `diskPath/beforeBytes/afterBytes/freedBytes`；释放为正时显示前后实际大小和释放量，为零时明确说明 Hyper-V 已完成但宿主文件没有变小，不伪装节省。失败时警告查看任务中心；不自动重试或删除磁盘。
- `MainViewModel` 的按钮可用性使用磁盘类型与当前 VM 状态/检查点数量的多值绑定；`DemoBackend` 也模拟动态盘的元数据与回收会计，仅改内存，不读写真实文件。Worker 对这一个操作把等待上限从 30 分钟提高到 6 小时；GUI 保持异步等待和忙碌遮罩，没有新增取消或进度通道。

### 29.2 宿主安全实现

- `Invoke-ReclaimVmDiskSpace` 在任何写操作前逐项验证：VM 已关机；路径是当前 VM 唯一挂载项且为 `.vhdx`；VM 无检查点；文件存在且非重解析点；`Get-VHD` 确认格式为 VHDX、类型恰为 Dynamic、没有 `ParentPath`。固定 VHDX、差异/检查点盘、旧式 VHD、缺失文件、非挂载到本 VM 的磁盘全部拒绝。
- `Assert-CompactDiskUnreferenced` 枚举其他每台 VM 的当前硬盘与检查点 `HardDrives`，沿每条链逐级读取 `ParentPath`：目标路径若是其他 VM 的直接磁盘、其差异盘或检查点链的父盘即 `RESOURCE_BUSY`。其他 VM 枚举、链读取、缺失父盘或循环导致无法确认时同样 fail closed，尚未执行挂载。没有父链的无关 VM 不影响目标。
- 实际调用顺序严格为 `Mount-VHD -Path <选中路径> -ReadOnly` → `Optimize-VHD -Path <同一路径> -Mode Full` → `Dismount-VHD -Path <同一路径>`。宿主不接收用户选择的 cmdlet 或 Mode，不调用 `New-VHD`、`Resize-VHD`、格式化、删除或重命名磁盘/C: 下其他文件。操作只改变 VHDX 的宿主文件分配，最大容量保持不变。
- 错误区分：`INVALID_STATE`（状态或检查点）、`VM_NOT_FOUND`（不归属当前 VM）、`VALIDATION_FAILED`（不支持的格式/类型/重解析点）、`PATH_INVALID`（文件缺失或不可读）、`RESOURCE_BUSY`（共享/父链依赖或无法核对）、`COMPACT_MOUNT_FAILED`（只读挂载失败，未压缩）、`COMPACT_FAILED`（压缩命令失败）、`COMPACT_UNMOUNT_FAILED`（Optimize 返回但卸载失败，不能确认最终状态）、`COMPACT_UNCONFIRMED`（返回后无法重读文件长度）。挂载成功后无论 Optimize 成功或抛错都会尝试卸载；失败不会伪报释放量。

### 29.3 测试与真实压缩证据

- `scripts/test.ps1 -Configuration Release`：**122 项单元/合同测试通过**，0 失败。新增 `DiskReclaimContractTests` 覆盖目录属性、只接受本 VM 的 `.vhdx` 路径及拒绝额外键/脚本/UNC/穿越、带单引号路径的只读挂载/Full/Dismount 预览、只有动态 VHDX 合格、磁盘元数据和结果字段往返。原有 113 项继续通过。
- PowerShell 5.1 静态审计与 BOM 检查通过；Hyper-V 模块元数据反射核对 **135 个 cmdlet 调用点、323 个命名参数**，包含 `Mount-VHD`、`Optimize-VHD`、`Dismount-VHD`；模拟写规则全部通过。`scripts/test-host-rules.ps1` 抽取真实 `Assert-CompactDiskUnreferenced`、`Invoke-ReclaimVmDiskSpace`，用内存 cmdlet 模拟验证：成功时只读挂载正确、`Mode=Full`、已卸载、字节差额与实际缩小的模拟文件一致；无收益返回 0；Running、带检查点、未挂载到所选 VM、`.vhd`、固定/差异/VHD、带父盘、缺失文件、重解析点均不调用挂载；其他 VM 直接共享、作为其差异子盘或多级父盘、检查点父链依赖均拒绝且不挂载；其他 VM 枚举或链读取失败也不挂载；无关有效链允许；挂载失败无压缩/卸载；Optimize 失败仍卸载；Optimize 已返回但卸载失败报独立非成功状态；全路径没有删除测试磁盘或 VM 的调用。
- **真实 Hyper-V 端到端探针（仅专用一次性资源）**：在 ignored 的测试目录创建唯一 `HSG-Test-Compact-a7f3c9e1`，新建 128 MiB 动态 VHDX，最初文件 4,194,304 字节。仅以管理员身份把该专用测试盘临时宿主挂载为可写，直接向对应物理盘对象顺序写入约 48 MiB 非零模式；分配后的 VHDX 为 **71,303,168 字节**。再回到偏移 0 写入零覆盖同一区域、刷新并卸载，模拟宿主可识别的空闲零块。随后创建同名的 Off 状态第 2 代临时 VM 并挂载该 VHDX，用 UTF-8 JSON 通过真实管理员 `HyperShell.Host.ps1` 进程发送 `ReclaimVmDiskSpace`，没有绕过宿主直接调用压缩函数。
- 真实宿主返回 `ok=true`，`beforeBytes=71303168`、`afterBytes=4194304`、`freedBytes=67108864`（64 MiB）；宿主内 `Get-Item.Length` 实测同值，`Get-VHD` 显示仍为 Dynamic/VHDX、已不挂在宿主机，VM 仍 Off。探针日志记录 `REAL_PROBE_PASS`。`finally` 中按本次 VM ID 移除临时注册并清理本次唯一工作目录，记录 `CLEANUP_VM_OK`、`CLEANUP_VHD_OK`、`CLEANUP_WORK_REMOVED=True`。未对用户的真实业务 VM 执行压缩、挂载写、格式化或删除。
- **证据边界**：真实实验证明产品宿主可在当前 Hyper-V 上实际回收已清零块并正确报告大小；它没有证明 Debian/ext4 在此配置下会自动把删除文件的全部空闲块交给 VHDX。来宾内 `fstrim`、ext4 清零、LUKS、多分区、大文件长时间运行、超时或物理断电中断仍属于使用条件/未自动化验收范围，不应把探针结果解读为对这些场景的保证。物理鼠标点击新按钮、确认框和信息框外观未做人工验收；界面通过真实 WPF 自渲染、绑定检查和 handler 编译确认。
- 调试版 `--demo --select Windows10-Base --settings-shot ... --settings-section storage` 自渲染退出 0，实际画面显示动态扩展 VHDX、宿主文件 26.90 GB 与可用的“回收空间”按钮；`docs/images/vm-settings.png` 更新为这张存储页，`docs/images/demo-overview.png` 更新为主状态栏 v1.7.0。两者均为脱敏 Demo 的内存数据。
- 真实写入只用于明确命名的 `HSG-Test-Compact-*` 临时磁盘/VM；探针早期版本因测试脚本写入偏移与标准输入编码问题失败时均已清理，没有留下测试 VM 或工作 VHDX，也没有改写任何用户 VM。

### 29.4 1.7.0 发布回归

- 最终 Release 树运行 `scripts/test.ps1 -Configuration Release`：122 项通过、0 失败；静态审计 135 个 Hyper-V 调用点/323 个命名参数与全部模拟写规则通过。
- `scripts/publish.ps1 -Configuration Release` 退出 0，自包含 win-x64 bundle 共 **479 个文件**；32×32 可执行文件图标与源 ICO 全像素一致，`LICENSE`、Host BOM、运行库、单版本顶层目录与 ZIP 文件数检查通过。`unzip -t` 无压缩数据错误，`sha256sum -c` 返回 OK。
- 最终包为 `artifacts/release/HyperShellGui-1.7.0-win-x64.zip`，同目录生成同名 `.sha256.txt`；最终文件字节数与 SHA-256 以发布脚本输出和 sidecar 为准，不写入会被打进同一 ZIP 的本文档（避免文档内容改变压缩包哈希的自引用问题）。构建产物、探针脚本、日志和截图仍只在 ignored 的 `artifacts/`，未纳入版本控制。
- 自包含发布版 `--demo` 实际进程以管理员运行：主界面 `--screenshot` 退出 0，状态栏显示 v1.7.0；`--select Windows10-Base --settings-section storage --settings-shot` 退出 0，生成的存储页截图与仓库 `docs/images/vm-settings.png` SHA-256 相同，确认发布包 UI 含新按钮。该轮发布后验证没有启动真实虚拟机或调用压缩，真实压缩证据来自 §29.3 的独立一次性探针。
- 本轮未创建 Git 提交、未推送远端、未发布 GitHub Release；交付为工作树改动与本机生成的自包含 1.7.0 包。

## 30. 1.8.0：离线转换磁盘格式

### 30.1 需求、界面与用户可见行为

- 用户在确认推荐的“转换并切换新盘”方案后要求开始开发。范围为 Hyper-V 原生独立 VHD/VHDX 的离线格式或分配类型转换：VHD ↔ VHDX、固定大小 ↔ 动态扩展；目标是始终保留源文件的新文件。第三方 VDI/VMDK/QCOW2/raw 转换、差异盘转换和独立磁盘工具不在此版本范围。
- 契约新增写操作 `ConvertVmDisk`（显示名“转换磁盘格式”，Disruptive，仅允许 Off）。参数严格限定为源与目标 `.vhd`/`.vhdx` 路径、`vhdType` 恰为 `Dynamic`/`Fixed`、以及布尔 `switchToConverted`；拒绝额外参数和任意脚本。新增只读宿主级操作 `GetDiskConversionRecovery`，读取本轮启动时的恢复通知。
- 设置 → 存储与介质：每块磁盘行现在显示实际格式/类型、宿主文件大小和虚拟容量，并在“回收空间”旁增加“转换格式…”。仅当 VM 已关机、没有检查点、磁盘是独立固定/动态 VHD/VHDX 且非忙时启用；后端再次校验真实状态与归属。
- 新增原生 WPF `DiskConvertDialog`：只读显示源路径、格式/类型、虚拟容量、实际宿主大小及控制器位置；可选 VHDX（推荐）或旧式 VHD，动态扩展（推荐）或固定大小；目标路径可编辑或浏览另存。同目录新文件名建议随选项更新并避免格式/类型与源完全相同的默认无操作。
- 向导显示目标卷可用空间和预检下限：固定目标按虚拟容量预留，动态目标按源盘当前宿主大小加 64 MiB 估算。正式模式阻止不存在目录、无绝对路径、错误扩展名、同源路径、已有目标、无操作、旧式 VHD 超过 2040 GB 和已知空间不足。演示模式不读取真实卷或磁盘、不写入文件，只验证交互和自渲染。
- “成功后让虚拟机改用新磁盘（原文件始终保留）”默认勾选。取消勾选仍执行转换和校验，但重新挂回原盘，只留下独立新文件。成功、失败、结果核对字段不完整都分别反馈；成功信息列出新旧路径、目标类型/格式、虚拟容量和实际文件大小，并建议先启动验证新盘。全程没有删除原盘的界面选项或后端参数。

### 30.2 宿主编排、失败语义与持久化恢复

- `Invoke-ConvertVmDisk` 在写前预检：VM Off、源是当前 VM 唯一挂载的独立盘、无检查点、目标不存在且父目录存在、源文件存在且非重解析点、实际格式与扩展名一致、类型是 Fixed/Dynamic、无父盘、目标组合确实不同、旧 VHD 容量限制、目标卷空间下限及现有引用扫描。扫描复用 `Assert-CompactDiskUnreferenced`（仅增加用途文案参数），同样沿其他 VM/检查点的整条父链 fail closed。
- 记录写入 `%ProgramData%\HyperShellGui\pending-disk-conversion.json`，内容包括版本、VM GUID/名称、源与目标绝对路径、目标类型/格式、是否切换、控制器类型/编号/位置、启动项签名、UTC 开始时间和阶段。先在同目录写临时文件，再用原子替换更新，避免半写；这是本机运行恢复数据，不在公开仓库或 ZIP。
- 执行顺序：写 `prepared` → `Remove-VMHardDiskDrive` 解除唯一源挂载并校验 → 更新 `sourceDetached` → `Convert-VHD -Path <源> -DestinationPath <新> -VHDType Dynamic|Fixed`。代码固定白名单命令，没有 `-DeleteSource`、删除、格式化、初始化或用户选择脚本。Worker 对该操作的等待上限提高到与回收相同的 6 小时；界面异步不确定忙碌，无取消或字节进度。
- 转换返回后 `Get-VHD` 核对目标存在、非重解析点、VHDX/VHD、目标类型、ParentPath 为空、虚拟容量与源完全相同，并读取实际文件大小。成功后经 `Add-VMHardDiskDrive -ControllerType -ControllerNumber -ControllerLocation` 挂回原槽位并重新枚举确认。原启动项签名由 `Get-VMFirmware.BootOrder`（Gen2）或 `Get-VMBios.StartupOrder`（Gen1）在解除挂载前捕获；挂新盘或恢复原盘后用 `Set-VMFirmware`/`Set-VMBios` 按签名恢复并回读，无法核对即不报成功。
- 失败语义：`Convert-VHD` 抛错立即用持久化记录恢复原盘；目标若留下未完成文件保留并在错误中说明，不挂载、不删除。新盘校验失败同样回滚原盘且保留无效目标供检查。新盘挂载或启动顺序核对失败时删除的只是本次新挂载关系，再恢复原盘；已生成的新文件保留。若回滚本身失败，返回 `CONVERSION_RECOVERY_REQUIRED` 并保留原/目标路径、控制器位置与恢复记录，不伪报成功。
- 成功后先写 `completed` 阶段再删恢复记录；仅删除记录失败或阶段已完成的遗留记录，下次启动只清理通知，不回切已成功的新盘。其他中断由下次 Host 启动的 `Invoke-PendingConversionRecovery` 读取：原盘已在位则核对启动顺序后清记录；只有新盘仍挂载时仅移除该新挂载并恢复原盘；VM 非 Off 时返回 `pending`、保留记录且不改 VM；记录不可读或缺字段时返回 `error` 并保留证据；绝不删除业务或新磁盘文件。
- 恢复通知在 GUI 连接后经只读操作读取一次，写入主窗口任务中心的“已恢复/已清理/等待处理/需要检查”活动。DemoBackend 只返回 none，不读取本机恢复文件。所有宿主路径只在本机管理员上下文内使用，不向公开文档写入实际环境路径。

### 30.3 自动测试、模拟回滚与真实数据一致性探针

- `scripts/test.ps1 -Configuration Release`：**138 项单元/合同测试通过**，0 失败。新增 `DiskConvertContractTests`（16 个用例/理论数据行）覆盖目录属性、只读恢复查询、合法组合与严格参数拒绝、额外删除/脚本参数/UNC/穿越拒绝、预览的引号转义与无删除语义、四种原生固定/动态组合的可转换资格、元数据/会计/恢复通知 JSON 往返；原 122 项继续通过。
- PowerShell 5.1 AST/BOM 与真实 Hyper-V 元数据审计通过：**158 个 cmdlet 调用点、379 个命名参数**全部解析到真实命令参数或别名；新增要求核对的 `Convert-VHD`、`Add-VMHardDiskDrive`、`Remove-VMHardDiskDrive` 均在列。审计同时反射了固件/BIOS 等实际对象。
- `scripts/test-host-rules.ps1` 从真实 Host AST 提取新函数并用内存/真实临时文件的模拟组合验证：①旧式固定 VHD → 动态 VHDX 成功，源在调用 Convert 前已解除、新盘在 SCSI 0:0、源及目标保留、验证记账真实、记录清除；②VHDX 动态 → 旧式固定 VHD 的容量与实际大小；③仅转换模式恢复原盘且保留新副本；④Running、有检查点、未挂载到所选 VM、同路径、已有目标、无操作、差异盘、带父盘、扩展名/实际格式不符、缺失、重解析点、父目录缺失、共享盘、非法目标类型、旧 VHD 超容量、已有恢复记录都在解除挂载前拒绝。
- 模拟故障验证 Convert 异常回滚原盘并保留部分目标；返回类型不符触发校验失败、新盘不挂载不删除；新盘挂载失败恢复原盘；启动项签名变化恢复原盘及启动顺序；挂载与回滚均失败时保留记录和两份文件。随后调用实际 `Invoke-PendingConversionRecovery` 模拟重启：恢复原盘到原槽、保留新文件、清除记录并报告 recovered。还验证中断在已挂新盘阶段时只移除新挂载并回原盘；completed 记录只清理不改成功挂载；VM 运行中保持 pending 不改配置、关机后可恢复；损坏记录报错且不改动任何挂载。模拟也证明各路径没有删除源或新目标文件的调用。
- **真实 Hyper-V 端到端探针（仅一次性 `HSG-Test-Convert-*`）**：在 ignored 的专用工作目录创建 64 MiB 固定旧式 VHD（实际文件 67,109,376 字节）。把该新建专用测试盘临时以管理员宿主挂载为裸盘，向磁盘偏移 0 写入一个确定性的 1 MiB 模式（前部含测试标记），哈希期望为 `gOp362sjIW0NyqLcF5UiaodUzHos2sN9WFn8qF9yKe8=`，卸载后记录原文件 SHA-256 `791E4A25BF3841D8F3AE58699236327B01E25C66C15977A91FFA6DF1FAD11494`。创建同名 Off 第 2 代临时 VM，以唯一 SCSI 0:0 挂载该 VHD。
- 用 Windows PowerShell 5.1 启动真实管理员 `HyperShell.Host.ps1`，经标准输入发送 UTF-8 JSON `ConvertVmDisk` 请求（源为专用 VHD、目标为新 `.vhdx`、Dynamic、切换 true），不是绕过 Host 直接执行内部函数。Host 先返回真实 `GetVmDetail`，显示 VHD/Fixed、虚拟容量 67,108,864、宿主文件 67,109,376。转换请求约 5,505 ms 后返回 `ok=true`、`switchedToConverted=true`、`originalRetained=true`、目标 VHDX/Dynamic、实际新文件 37,748,736 字节、虚拟容量仍 67,108,864，并给出完整保留原盘的说明。
- 独立用真实 Hyper-V/文件系统核对：VM 仍 Off，唯一挂载是目标 `.vhdx` 且位于 SCSI 0:0；源 `.vhd` 仍存在，仍报告 VHD/Fixed/64 MiB，整个文件 SHA-256 与转换前一致；目标报告 VHDX/Dynamic、无父盘、相同虚拟容量，实际长度等于返回的 `destinationFileBytes`。只读宿主挂载目标并读取首个 1 MiB，SHA-256 与源写入的确定性模式完全相同，证明该路径的数据内容经转换保留。成功后恢复记录不存在，探针日志 `REAL_PROBE_PASS`。
- 探针 `finally` 以本次唯一名称/GUID 清理自己的测试 VM、磁盘和工作目录，最终确认无 `HSG-Test-Convert-*` 遗留、无恢复记录、无本次 Host 进程。早期探针运行因 PowerShell 5.1 默认重定向输入带 UTF-8 BOM 及被中断留下专用测试对象，问题限定在探针输入/测试夹具；最终版显式设定无 BOM 输入。中断轮次的专用 VM 和临时工作文件随后逐一按本轮记录清理，未触碰用户真实 VM 或业务磁盘。
- **证据边界**：真实实验证明产品 Host 在专用测试盘上完成固定旧 VHD → 动态 VHDX、回原槽、保留原文件与读取数据一致；没有在真实 Hyper-V 上穷举全部格式/类型组合，没有把无操作系统的测试盘实际引导进来宾，也没有故意杀进程来实测生产恢复。异常、回滚及恢复命令路径由 simulated-host 规则覆盖；不以模拟替代真实成功路径，也不以一次真实成功夸大全部场景。
- 真实 WPF 自渲染（1.8.0、Demo 脱敏数据）：加宽后的存储页显示“转换格式… / 回收空间 / 移除挂载”；实际实例化 `DiskConvertDialog` 并渲染，窗口约 660×646，源摘要、格式/类型选项、目标文件、空间估算、保留源盘复选框、黄色警告及开始按钮均可见且未截断。最终 `docs/images/disk-convert-dialog.png` 61,006 字节 SHA-256 `47375230bbede932ac01564b899036e65ea78d30dc3cae83067396c594355c03`，只显示虚构演示路径，卷空间文字为“演示模式：不读取真实磁盘或卷空间，也不会写入文件”。`docs/images/vm-settings.png` 90,106 字节 SHA-256 `00ee562fe8453c58cd4536fc0c33ddf8f6dcdd4a65eac263ea53a78b53782b49`；`docs/images/demo-overview.png` 148,413 字节 SHA-256 `ea9548fb32fb48e43366255feca36531689f565dba5d0d622eed5c534dfbd5e2`。未用物理鼠标操作任务栏或向导按钮；选项事件、验证、宿主协议、模拟执行与真实转换分别验证。

### 30.4 1.8.0 发布回归

- 最终 Release 树运行 `scripts/test.ps1 -Configuration Release`：138 项通过、0 失败；静态审计 158 个 Hyper-V 调用点/379 个命名参数与全部模拟写规则通过。自包含 win-x64 发布包由 `scripts/publish.ps1 -Configuration Release` 生成，bundle 文件数、32×32 图标逐像素核对、Host BOM、LICENSE、单版本顶层目录、归档条目与文件数一致；`unzip -t` 与 `sha256sum -c` 核验见最终发布输出。
- 最终附件是 `artifacts/release/HyperShellGui-1.8.0-win-x64.zip` 及同目录 `HyperShellGui-1.8.0-win-x64.sha256.txt`；实际字节数和 SHA-256 以发布脚本输出/sidecar 为准，不写回会被打进同一 ZIP 的本文档。自包含发布版还以 `--demo` 实际启动验证主界面、存储页和转换向导自渲染退出 0；产物、探针脚本及日志仅在 ignored `artifacts/`，不纳入版本控制或公开上传。
- 1.8.0 源码工作树同时包含 §29 的“回收与虚拟容量元数据”改动（此前未提交，现与转换功能一起构成待交付源代码）；两者互不混淆：回收仅优化既有动态 VHDX 的宿主分配，转换只写新文件并保留源盘。没有对用户的真实虚拟机执行转换、回收、挂载写或删除。

## 31. 1.9.0：不依赖 VM 归属的通用独立映像转换

### 31.1 范围、契约与原生界面

- 需求从“转换非当前 VM 的 Hyper-V 磁盘”扩展到 VirtualBox、VMware 等异构格式的独立文件。1.8.0 的 VM 设置内原生 `ConvertVmDisk` 保留；1.9.0 新增 host-level 的 `GetImageConverterStatus`（ReadOnly）、`InspectImageFile`（ReadOnly）、`ConvertImageFile`（Normal 写）。请求不需要也不接受 VM GUID，新增 host-level 路由直接进入 `QemuImageEngine`，不发送管理员 PowerShell Host，不调用任何 Hyper-V cmdlet。
- 共享模型在 `src/HyperShell.Contracts/ImageConversion.cs`：引擎状态、检测信息、转换结果及 canonical 格式规则。参数白名单严格为状态无参数、检测仅 `sourcePath`、转换仅 `sourcePath,destinationPath,targetFormat,verify`；拒绝额外 `options/qemuArgs/script/deleteSource/compression/vmId` 等、相对/UNC/`..`、错误扩展名和 JSON 字符串形式的布尔值。目标是六种小写 canonical 格式；VHD 只在 qemu 参数中映射为 `vpc`。预览不访问 VM，描述实际固定命令，不承诺输出自动注册。
- 主窗口顶部增加全局“映像转换…”按钮。新的原生 WPF `DiskImageConvertWindow` 显示引擎状态/版本；引擎不可用、哈希不符时不开放操作。源浏览后只读检测并显示实际格式、虚拟容量、宿主文件大小及拒绝原因；目标六格式、可选另存为、默认深比较；必须单独勾选离线确认。开始后窗口不可关闭且控件禁用，结果用原生信息/警告框区分成功与失败，不自动注册或覆盖。演示后端只作内存模拟并明确标为“演示模拟器”。Windows PowerShell 保持不变且仍为 UTF-8 BOM。

### 31.2 引擎实现、信任与残余风险

- `src/HyperShell.Images` 为无 NuGet 的 .NET 8 类库。默认 `ProcessImageProcessRunner` 使用 `UseShellExecute=false`、重定向 UTF-8 标准流、`ArgumentList` 逐参数传递、无 shell；超时/取消杀进程树。`QemuImageEngine` 使用固定白名单 `info --output=json`、`convert -f <源> -O <目标> <源> <同目录暂存>`、可选 `compare -f <源> -F <目标> <源> <暂存>`，从不说用户选项，不向 PATH 查找引擎。
- 引擎路径由 Worker 固定为输出目录的 `qemu/qemu-img.exe`，每次可用性检查计算 SHA-256 并要求等于 `d248c5850385c93e74eeb6d33b86052733d03f4c73c89513757998de0ca00f9a`；不匹配返回 `IMAGE_ENGINE_UNTRUSTED`，缺文件/不可执行返回 `IMAGE_ENGINE_UNAVAILABLE`，均不启动。状态解析版本；检测以结构化 JSON 识别格式、虚拟容量、backing/parent 与 encrypted；不合格是正常结果而非崩溃。
- 输出只写同目标目录的 `.hsg-img-<32hex>.partial`。转换失败、超时、比较失败或提升失败均保留实际存在的暂存、不创建/覆盖最终目标；成功转换且可选 compare 通过后才 `File.Move(overwrite:false)`。`verify:false` 明确 `deepVerified=false`，不冒称完整比较。失败消息仅在实际检测到普通暂存文件时报告已保留路径。
- **真实探针发现并修复的问题**：qemu-img 对无法识别的字节可回退报告为 raw；仅看 canonical 六格式会把损坏或错标 `.vdi` 当作原始磁盘转换。引擎现要求内容格式与扩展名相符（`.vhd/.vhdx/.vdi/.vmdk/.qcow2` 对应自身，`.raw/.img` 对应 raw），不一致为不合格，`ConvertAsync` 返回 `IMAGE_INVALID_SOURCE` 且不启动 convert。新增 4 组参数化检测用例与 1 个转换拒绝用例，合计 5 个新用例，防止回归。
- **第三方供应与许可**：Windows 构建来自 Stefan Weil 的 qemu.weilnetz.de/w64，安装器 `qemu-w64-setup-20261218.exe` 的分段下载按发布方 `.sha512` 核对为 `ce9e978ccf715a9cb987c7097ce7e99eb60567af771672eb215895943e89e3e0fa86dafa21394cd4dcfcb9b3f796515c43daa3dd1bef8983917bcc0466a6d2c8`。仅在 ignored 目录展开安装器，按其 PE 导入表取得 qemu-img 与 26 个非系统 DLL 闭包（27 个二进制合计 24,449,944 字节），连同原始 `COPYING`、`COPYING.LIB`、`README.rst`、`VERSION` 固定到 Worker vendor 目录，33 个文件合计 24,499,825 字节。仓库未纳入安装器、整套 1.2 GiB QEMU 或临时探针。根目录 `THIRD-PARTY-NOTICES.md` 写明来源、GPLv2/LGPL 许可材料、版本、哈希和担保边界；不改写 HyperShell 自身 MIT 许可。
- **未实现的安全加固**：按推荐设计，解析不可信第三方映像的引擎应与管理员 Hyper-V 后端隔离；本次 Engine/Worker 的实际接线仍是提权 Worker 的普通子进程，继承高完整性令牌。它不是 AppContainer/受限令牌/沙箱，也没有自动关联 VirtualBox/VMware 进程或扫描 Hyper-V 挂载证明静默；离线确认是用户明确勾选的声明。该残余风险已在窗口警告、README 安全段与第三方声明中明确披露，不能把哈希固定等同于漏洞隔离。正式对外部署前应优先实现低权限 helper 或独立服务，并完成相应安全测试。

### 31.3 自动测试与发布前回归

- `scripts/test.ps1 -Configuration Release` 最终日志 `artifacts/test-1.9-final.log`：**202 项单元/合同测试通过，0 失败**。其中原 138 项全部保留；新增 `DiskImageContractTests` 25 个用例覆盖 host-level 目录、状态/检测/转换参数白名单、跨平台扩展名、大小写键拒绝、预览实际命令/引号及模型 JSON；`QemuImageEngineTests` 39 项（含新增 5 项）用假 runner 覆盖哈希信任、结构化 info、backing/encrypted、命令精确参数、暂存成功/失败/超时/比较/提升、路径与扩展名拒绝及内容不一致。它们不冒充真实引擎执行。
- 同次 `test.ps1` 的 PowerShell 5.1 AST/BOM、真实 Hyper-V 元数据与模拟写规则继续全部通过：158 个 cmdlet 调用点、379 个命名参数；原有回收、原生转换、回滚和恢复规则未回退。
- 手工中间编译：Release 单测从最初 2 条失败（匿名对象序列化驼峰化使大小写测试构造无效、成功文案断言与实际措辞不同）修为通过；Debug App、Release Worker/Images 零编译错误。`git diff --check` 与最终发布脚本补丁的语法在发布回归中检查。

### 31.4 真实 qemu-img 11.2.0 矩阵与负例

- 验收工具是 ignored 的 `artifacts/image-real-probe` .NET 程序，直接引用产品 `QemuImageEngine`，指向同一 SHA-256 的独立最小运行时。它先用真实 qemu-img 生成六个独立自包含源，再调用产品引擎，不替换默认 runner。原始模式是一份 16,537,600 字节 sparse raw，在开始、中部和尾部写入确定性非零 256 KiB 模式；该容量取 VPC CHS 对齐固定点，避免 VHD 几何补齐造成虚假设差异。源实际大小观测：VHD 8,393,216；VHDX 25,165,824；VDI 4,195,328；VMDK 1,048,576；QCOW2 1,310,720；raw 16,537,600 字节。由此可见 VHDX 实际占用可以大于虚拟容量，界面不把虚拟容量称为输出上限。
- `artifacts/image-real-probe/real-results.json` 与 `real-probe.log`：`matrixTotal=36 ok=36 failures=0`，`REAL_IMAGE_PROBE_PASS`。源与目标各为 VHD、VHDX、VDI、VMDK、QCOW2、raw，每路 `DeepVerified=true`、`SourceRetained=true`、格式映射及会计大小一致、同进程无残留 `.partial`。产品内 compare 之外，探针再用独立 qemu-img 将每个目标转回 raw，其 SHA-256 均等于原始模式；同时重算源文件哈希确认无一被改写。
- 同一真实探针：取消深验证的一路成功且 `deep=False`；含中文目录和含中文/空格源/目标文件名的一路 `DeepVerified=true`。已有目标写入哨兵内容，返回 `IMAGE_DESTINATION_EXISTS` 且内容仍为 `do-not-overwrite`；真实创建的 qcow2 overlay 被检测为 `HasBackingFile=true, Eligible=false`，转换被 `IMAGE_HAS_BACKING` 拒绝且无输出；真实 LUKS 加密 qcow2 被检测为 `Encrypted=true, Eligible=false`（提示先自行解密），转换被 `IMAGE_ENCRYPTED` 拒绝；4096 字节非映像 `.vdi` 被真实 qemu-img 回退识别为 raw，产品以内容/扩展名不一致判为不合格并返回 `IMAGE_INVALID_SOURCE`，无目标；错误 SHA-256 引擎 `Available=false`、检测为 `IMAGE_ENGINE_UNTRUSTED`，不存在路径 `Available=false`。
- 瑕疵与边界：初次探针的创建辅助函数先启动进程后追加参数导致自身 `Not enough arguments`，修正探针后真实命令成功，这不是产品 runner 的缺陷；真实首次矩阵暴露的错标/损坏分类问题则已按上节修复并重跑全部通过。矩阵的输入由 qemu-img 自己生成，不等同于真实 VirtualBox/VMware 产品导出镜像；未验证所有 VMDK 子格式、多 extent、快照/父链合并或转换后的来宾可启动性。

### 31.5 真实管理员 Worker 管道端到端

- ignored `artifacts/worker-e2e` 探针启动 Release 构建的真实 `HyperShell.Worker.exe`（不是直接调用 Engine 库），以随机命名管道完成 hello/ready 握手后发送正常 `RequestEnvelope`。真实 Worker 的 HostEngine 正常就绪，`artifacts/worker-e2e/e2e.log` 显示 `IMAGE_WORKER_E2E_PASS`，`failures=0`。
- `GetImageConverterStatus` 返回可用、版本 11.2.0、深验证可用、六格式；`InspectImageFile` 对上一节真实 VDI 返回 detected=vdi、虚拟 16,537,600、实际 4,195,328、eligible=true；`ConvertImageFile` 在 Worker 串行协议中实际生成 `worker-vdi-to-vmdk.vmdk`：源 VDI 4,195,328 字节保留、目标 VMDK 1,048,576 字节、虚拟容量不变、`deepVerified=true`、无暂存残留（该路耗时约 0.193 秒，仅为本机小模式的观测）。后续向既有目标转换返回 `IMAGE_DESTINATION_EXISTS`；注入额外 `options` 与 UNC 目标在契约验证即返回 `VALIDATION_FAILED`（消息明确“不接受参数 options”）；不存在源返回 `IMAGE_INVALID_SOURCE`。
- 该验收只发送 host-level 通用映像请求，未创建或操作任何真实业务 VM；Worker 及其子树在探针 finally 中按自有 PID 清理。真实 Worker 与真实引擎组合只覆盖上述 VDI→VMDK 一路，完整 36 组合由 Engine 探针覆盖；两者互不替代。

### 31.6 1.9.0 发布回归与边界

- 发布脚本升级版本 1.9.0，复制固定第三方运行时和原始许可，强制检查 `qemu-img.exe` SHA-256、恰好 26 个非系统 DLL、契约/Images/Worker 必需文件、Host BOM、自包含 runtimeconfig 与嵌入图标；最终 ZIP 和 sidecar 位于 `artifacts/release/HyperShellGui-1.9.0-win-x64.zip`，字节数、文件数、ZIP 完整性、解压后的真实 WPF 演示诊断将由发布回归实测并写入最终交付说明。打包文档不嵌入最终 ZIP 自身的 SHA-256，避免循环改写。
- 发布验证与实际局限以当时日志及最终交付说明为准；WPF 通用窗口的最终截图来自实际 Release 解压包 `--demo --image-convert-shot` 自渲染，模拟引擎不会写真实映像。真实管理员 Worker 管道确认后端集成，但没有声称已由人工在完整提权 GUI 中逐项点击所有六格式；低权限隔离是仍未实现的加固项。
