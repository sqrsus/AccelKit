# NOTICE

## 本项目

**AccelKit** —— 一个仅保留「网络加速」能力的桌面代理工具。

## 上游来源

本项目源自以下开源项目，并在此基础上做了大幅裁剪与重构：

| 项目 | 地址 | 许可 |
|---|---|---|
| Watt Toolkit（原名 Steam++ / SteamTools） | https://github.com/BeyondDimension/SteamTools | GPL-3.0 |

上游版权归 **BeyondDimension（SteamTools-Team / 软妹币玩家）** 及其贡献者所有。
原始许可全文见本仓库根目录的 [`LICENSE`](./LICENSE)（GNU General Public License v3.0）。

## 改造说明

本项目**不是** Watt Toolkit 的官方发行版，与上游团队无隶属关系。相对上游的主要改动：

### 保留

- 网络加速核心：主进程插件 `BD.WTTS.Client.Plugins.Accelerator` + 特权子进程
  `BD.WTTS.Client.Plugins.Accelerator.ReverseProxy`
- 加速界面（布局、控件、交互与原版一致）：`AcceleratorPage2`、`ProxySettingsPage`、
  `MainFramePage`
- 四种代理模式（Hosts / DNS 拦截 / PAC / 系统代理）、二级代理、DoH、开机自启、流量统计、
  网络检测、加速日志

### 移除

- 除网络加速外的全部插件：ArchiSteamFarmPlus、Authenticator、GameAccount、GameList、
  GameTools、SteamIdleCard、PluginStore
- 游戏加速（迅游 SDK）与加速脚本（JS 注入）功能
- **证书体系**：根证书生成/安装/信任、TLS 中间人（MITM）解密链路
- 框架层 Steam 运行时依赖（Steamworks / SteamKit2 / BD.SteamClient）
- 遥测（Visual Studio App Center）

### 新增

- **SNI 透传引擎**：不终结 TLS，读取 ClientHello 提取 SNI 后按规则转发字节流
- **ClientHello 分片**：按规则可选开启，用于缓解基于 SNI 明文匹配的链路阻断
- **内置规则集**：加速规则编译进程序集（`Rulesets/accelerate-projects.json`），
  运行期不访问服务端

## 关键技术变更

| 维度 | 上游 | 本项目 |
|---|---|---|
| HTTPS 处理 | 动态签发域名证书 + TLS 终结 | 不终结 TLS，SNI 透传 |
| 规则集来源 | 服务端接口 + 本地缓存 | 编译期 `EmbeddedResource`，只读 |
| 可用性判定 | 运行期按证书覆盖情况计算 | 规则集内置 `passthroughStatus` 字段 |
| 遥测 | App Center | 无 |

## 第三方组件

本项目使用大量开源组件（通过 NuGet 包与 `ref/` 子模块引入），它们各自遵循其原始许可。
主要组件与其许可类型：

| 组件 | 许可 |
|---|---|
| .NET / ASP.NET Core（Kestrel） | MIT |
| Avalonia UI | MIT |
| FluentAvalonia | MIT |
| YARP（Yet Another Reverse Proxy） | MIT |
| ReactiveUI | MIT |
| MemoryPack | MIT |
| MessagePack for C# | Apache-2.0 |
| NLog | BSD-3-Clause |
| SkiaSharp / HarfBuzzSharp | MIT |
| AngleSharp | MIT |
| sqlite-net | MIT |
| dotnetCampus.Ipc | MIT |

完整清单与版本请参见各项目文件的 `PackageReference` / `ProjectReference` 条目，以及
`ref/` 目录下各子模块的许可文件。

## 合规提示

本项目以 **GPL-3.0** 分发。若您分发本项目的二进制产物，依据 GPL-3.0 的要求，您需要：

1. 一并提供（或以书面要约方式提供）完整的对应源代码；
2. 保留本 `NOTICE.md`、`LICENSE` 及所有上游版权声明；
3. 不得对收到的源代码附加额外限制。

## 免责声明

本项目仅供学习与网络调试使用，请遵守您所在地区的法律法规与相关服务的使用条款。
因使用本软件产生的任何后果由使用者自行承担。
