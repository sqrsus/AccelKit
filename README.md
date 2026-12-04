# AccelKit

仅保留「网络加速」能力的桌面代理工具，源自 [Watt Toolkit](https://github.com/BeyondDimension/SteamTools) 的裁剪与重构。

> 本项目不是 Watt Toolkit 的官方发行版，与上游团队无隶属关系。改造范围详见 [NOTICE.md](./NOTICE.md)。

## 这是什么

一个本地运行的 SNI 透传型加速器：

- 在 443 端口监听，读取 TLS ClientHello 中的 SNI，按内置规则决定上游地址，**不终结 TLS**、不安装任何证书
- 不命中规则时按原目标直连，命中时转发到规则指定的 IP 或域名
- 可选对指定域名做 **ClientHello 分段发送**，缓解基于 SNI 明文匹配的链路阻断
- 支持 Hosts / DNS 拦截 / PAC / 系统代理四种代理模式

## 与原版的关键差异

| 维度 | 原版 Watt Toolkit | 本项目 |
|---|---|---|
| HTTPS 处理 | 动态签发域名证书，TLS 中间人解密 | 不终结 TLS，SNI 透传 |
| 证书 | 需生成并安装根证书 | **完全不需要** |
| 规则集 | 服务端接口拉取 + 本地缓存 | 编译进程序集，只读 |
| 功能范围 | 工具箱（账号、游戏、脚本、插件市场…） | 仅网络加速 |
| 遥测 | Visual Studio App Center | 无 |

## 目录结构

```
src/
├─ BD.WTTS.Client/                            框架层（设置、日志、平台服务）
├─ BD.WTTS.Client.Avalonia/                   UI 框架（控件、样式、转换器）
├─ BD.WTTS.Client.Avalonia.App/               主程序入口（输出 AccelKit）
├─ BD.WTTS.Client.Plugins.Accelerator/        加速插件：界面 + 规则集 + ProxyService
├─ BD.WTTS.Client.Plugins.Accelerator.ReverseProxy/
│                                             特权子进程：Kestrel + SNI 透传（输出 AccelKit.Accelerator）
└─ BD.WTTS.UnitTest/                          单元测试
docs/
└─ 网络加速改造开发文档.md                     完整改造方案、模块划分与规则集维护说明
```

## 构建

前置：.NET SDK 11.0.100（见 `global.json`）、Windows（当前仅支持 Windows 目标）。

```bash
# 拉取 submodule（只需一次）
git submodule update --init --recursive ref/Common ref/WTTS.MicroServices.ClientSDK ref/dotnetCampus.Ipc ref/appcenter-sdk-dotnet

# 主程序
dotnet build src/BD.WTTS.Client.Avalonia.App/BD.WTTS.Client.Avalonia.App.csproj -c Release

# 特权子进程
dotnet build src/BD.WTTS.Client.Plugins.Accelerator.ReverseProxy/BD.WTTS.Client.Plugins.Accelerator.ReverseProxy.csproj -c Release
```

产物：`AccelKit.exe` 与 `modules/Accelerator/AccelKit.Accelerator.exe`。

## 规则集

规则集位于 `src/BD.WTTS.Client.Plugins.Accelerator/Rulesets/accelerate-projects.json`，
以 `EmbeddedResource` 编译进程序集，运行期只读、不联网更新。

每条规则带可用性标记：

| `passthroughStatus` | 含义 |
|---|---|
| `usable` | 透传模式下可直接工作，界面默认勾选 |
| `needs-mitm` | 依赖 TLS 解密（已移除该能力），界面灰显 |
| `needs-server` | 需要服务端中转，界面灰显 |
| `unreachable` | 上游不可达，界面灰显 |

`sniBlockMitigation: "client-hello-fragmentation"` 表示该规则默认开启 ClientHello 分片。

维护流程与字段说明见 [`docs/网络加速改造开发文档.md`](./docs/网络加速改造开发文档.md) 第 5 章。

## 许可

[GPL-3.0](./LICENSE)。分发二进制产物时须同时提供对应源代码并保留上游版权声明，
详见 [NOTICE.md](./NOTICE.md)。

## 免责声明

仅供学习与网络调试使用。请遵守所在地区法律法规及相关服务的使用条款。
