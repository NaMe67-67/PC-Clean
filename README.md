# PCClean BETA · Windows 电脑清理工具

[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](#系统要求)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)](#技术实现)
[![License](https://img.shields.io/badge/License-MIT-green)](LICENSE)

一个给 Windows 用的**免费开源电脑垃圾清理工具**：打开即用，一键扫描并清理 C 盘垃圾、临时文件、浏览器缓存和着色器缓存，界面简洁，清理结果直接显示在窗口里。

> 关键词：电脑清理 / C盘清理 / 垃圾清理 / Windows 清理工具 / 磁盘清理 / 免费开源

![界面预览](docs/preview.png)

## 功能

- **一键扫描 + 清理**：用户临时文件、系统临时文件、Windows 更新缓存、DirectX / NVIDIA 着色器缓存、缩略图缓存、系统日志、错误报告（WER）、蓝屏转储、Chrome / Edge 缓存
- **按本机情况显示**：清理项不是固定写死的。NVIDIA 等显卡缓存只在检测到对应硬件/驱动、或缓存目录确实存在时出现；Chrome、Edge 也按实际存在的用户配置文件列出，没有的项目不会占一行
- **回收站单独处理**：回收站不参与自动清理，需手动确认，清空时进度条按真实进度推进
- **管理员模式**：普通权限下自动跳过需要提权的项目，点「管理员模式重启」即可全量清理
- **清理报告**：结果和日志路径直接显示在窗口报告区，不弹窗打断
- **主题切换**：深色 / 浅色主题，强调色可自定义
- **系统适配**：仅调用 Win11 专属 DWM 圆角能力，Win10 上自动降级，两套系统都能正常显示
- **无边框自绘窗口**：不依赖系统原生窗口，拖动、最大化、最小化均为自绘

## 下载安装

1. 打开 [Releases](../../releases) 页面，下载最新版本的 `PCClean.BETA.exe`
2. 双击运行即可，**免安装、无需 .NET 运行时额外安装**（Win10 1809+ / Win11 自带 .NET Framework 4.8）
3. 需要清理系统级项目时，点界面上的「管理员模式重启」

> 建议只从本仓库 Releases 下载，第三方转载的 exe 不保证安全。

## 使用说明

| 按钮 | 作用 |
| --- | --- |
| 重新扫描 | 只读扫描，不删除任何文件 |
| 开始清理 | 直接按当前扫描结果清理（回收站除外） |
| 管理员模式重启 | 以管理员权限重新启动，可清理系统级项目 |
| 打开回收站 | 打开系统回收站 |
| 清空回收站 | 需在应用内二次确认，删除后不可恢复 |

清理不会触碰个人文档、桌面文件、已安装程序本体。

## 系统要求

- Windows 10（1809 及以上）或 Windows 11，64 位
- 无需额外运行时，无需联网
- 建议屏幕缩放 100%～150%

## 技术实现

- C# / WinForms，单文件编译，零第三方依赖
- `csc.exe` 直接编译，产物约 130 KB
- 自绘窗口：ULW 分层窗口 + GDI 文本绘制，深/浅主题共用同一套字体渲染
- 版本判定使用 `RtlGetVersion`，Win11 专属能力按系统版本条件调用
- 回收站清空进度取 `SHQueryRecycleBin` 的剩余字节与项目数双指标推进

## 从源码编译

```powershell
# 需要 .NET Framework 4.x 自带的 csc.exe
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /target:winexe /out:PCClean.BETA.exe /win32icon:app.ico `
  /win32manifest:app.manifest /optimize+ /platform:anycpu `
  /reference:System.dll,System.Drawing.dll,System.Windows.Forms.dll `
  PCClean.cs
```

> 提示：请把工程放在纯英文路径下编译，中文路径可能触发 `CS1567 生成 Win32 资源时出错`。

## 目录结构

```
PCClean.cs         主程序源码（UI + 扫描 + 清理逻辑）
app.manifest       应用清单（管理员权限声明等）
app.ico            应用图标
pc-clean.png       图标源图
docs/preview.png   界面预览
.github/workflows  自动构建
```

## 参与贡献

欢迎提 Issue 反馈问题或建议功能。提交代码前请保证：能通过上面的命令编译、不引入第三方依赖、不改动清理目标的删除策略。

## 免责声明

本工具会删除系统临时文件、缓存和日志，这些内容通常可安全删除，但**任何清理操作都存在风险**。请在使用前自行确认重要数据已备份，作者不对因使用本工具造成的数据丢失负责。回收站清空不可恢复。

## 许可证

[MIT](LICENSE)

## 致谢

界面与代码在开发过程中使用了豆包（Doubao）与 DeepSeek 辅助生成和调试。
