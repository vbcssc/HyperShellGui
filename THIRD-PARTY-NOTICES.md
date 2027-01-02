# 第三方组件与许可声明

HyperShell GUI 自身仍按其根目录 [LICENSE](LICENSE) 发布。本文件说明随 Windows 便携包附带的可选磁盘映像转换引擎；它不是对 HyperShell GUI 整体重新许可。

## QEMU `qemu-img` 11.2.0（Windows x64，第三方可执行文件）

- 组件：`qemu-img.exe`（磁盘映像检测、格式转换、内容比较），以及它启动所需的 26 个非系统 DLL。仅这些文件被放入发布包的 `qemu/` 子目录；没有携带 QEMU 的系统模拟器、固件、网络服务、菜单快捷方式或安装器。
- 版本输出：`qemu-img version 11.2.0 (v11.2.0-12142-g6a538989ad)`。
- 上游项目：QEMU，<https://www.qemu.org/>；源码入口：<https://www.qemu.org/download/#source>。
- Windows 构建提供方：Stefan Weil，<https://qemu.weilnetz.de/w64/>。本次使用的原始安装器为 `qemu-w64-setup-20261218.exe`（2026-12-18）。下载后按发布方同目录的 SHA-512 侧文件核对，结果一致：

  `ce9e978ccf715a9cb987c7097ce7e99eb60567af771672eb215895943e89e3e0fa86dafa21394cd4dcfcb9b3f796515c43daa3dd1bef8983917bcc0466a6d2c8`

- 从该安装器取得原始 `qemu-img.exe`，未修改二进制。其 SHA-256 为：

  `d248c5850385c93e74eeb6d33b86052733d03f4c73c89513757998de0ca00f9a`

- Worker 在每次使用前核对 `qemu-img.exe` 的这个 SHA-256；不匹配就不启动引擎。哈希固定只证明文件身份与完整性，不等于代码审计、杀毒扫描或数字签名。
- 所附 DLL 由 PE 导入表闭包从同一安装器中选择；它们是第三方库（包括 GLib、GnuTLS、GnuTLS 的依赖、Brotli、zstd、zlib、bzip2、PCRE2、libssh/libcurl 及其传输依赖、OpenSSL 等）。各库版权归相应作者，具体许可以其随附及上游许可文本为准。
- 随包原始材料位于 `qemu/COPYING`（GNU GPL v2）、`qemu/COPYING.LIB`（GNU LGPL v2.1）、`qemu/README.rst` 与 `qemu/VERSION`。QEMU 以 GPLv2 发布；其他动态库可能适用 LGPL、MIT、BSD、ISC、Apache 或其他兼容许可。再分发时请保留这些材料并遵守各组件许可；本说明不构成法律意见。
- 引擎按原样提供，不附带任何担保。引擎的安装包与完整源码可从上述上游取得；HyperShell GUI 未修改引擎源码。

## Windows 与 .NET

系统 DLL、.NET 运行时及 WPF 组件的权利归 Microsoft 及其许可方；它们依据相应 Microsoft 许可随自包含应用分发。

