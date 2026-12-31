# 绿色访问 GreenView

Windows 本机网站限制工具。命中名单后弹出安全提示，并拦截该网站，不断开整机网络。

## 运行

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```bat
cd D:\ideaproject\study\greenview
dotnet run --project src\GreenView.App\GreenView.App.csproj
```

自检：

```bat
dotnet run --project src\GreenView.App\GreenView.App.csproj -- --self-check
```

开发时如果不想改系统代理：

```bat
dotnet run --project src\GreenView.App\GreenView.App.csproj -- --dev
```

已发布版本：

```bat
D:\ideaproject\study\greenview\publish\GreenView.exe
```

首次运行会要求设置管理密码。打开设置、暂停保护和退出都需要这个密码。暂停或退出前会再提示已坚持天数，默认选择继续坚持。

## 第一版能力

- 托盘常驻、开机自启
- 内置名单 + 自定义黑白名单
- 本机代理识别访问域名
- 安全提示窗口 / 提示页
- 只拦截名单网站
- 管理密码保护设置、暂停、退出
- 本地访问记录

数据目录：`%LocalAppData%\GreenView`

## 已知限制

- 保护开启时只拦截名单中的网站。Chrome / Edge 使用 URL 黑名单，其它程序主要靠 hosts。未列入名单的网站保持原来的访问路径，包括 aTrust
- 改完后需要完全退出并重新打开 Chrome / Edge。若弹出管理员确认，请选择允许
- 未做 HTTPS 解密。拦住后浏览器可能显示无法访问或证书警告
- 如果进程被强制结束，系统代理可能暂时停在 `127.0.0.1:17890`，hosts 拦截仍会保留。再打开一次绿色访问即可恢复代理；暂停保护会清除 hosts 规则
