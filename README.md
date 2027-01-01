# 绿色访问 GreenView

## 这个软件是干什么的

绿色访问是一个本机网站限制工具。用户打开黑名单里的网站时，程序拦住这次访问，并弹出安全提示；其它网站继续按原来的方式上网，不会把整机网络断开。

它面向需要自我约束或家长管理的场景：内置一批成人站点，也可以自己添加黑名单、白名单。名单按域名匹配，主域名会覆盖其子域名。`www.example.com` 和 `example.com` 视为同一站点。

主要能力：

- 托盘常驻，可开机自启
- 内置名单，支持添加、导入、导出黑名单，以及添加白名单
- 界面不能删除名单，避免随手关掉限制
- 命中名单后弹出提示窗口；走本机代理的 HTTP 访问会跳到提示页
- 打开设置、暂停保护、退出程序都要输入管理密码
- 暂停或退出前会再确认一次，并显示已坚持天数
- 访问记录只保存在本机，不上传

首次启动必须设置管理密码。数据目录是 `%LocalAppData%\GreenView`，其中有 `state.json`（密码哈希、开关、文案、名单）和 `access.log`。

明确不做：Chrome 插件、页面正文识别、HTTPS 解密、整机断网、远程监控和云端同步。

## 在什么平台运行

只在 **Windows** 上运行。

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 10 / 11 |
| 运行时 | [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0) |
| 开发构建 | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) |
| 程序形态 | 桌面 EXE（`GreenView.exe`），WPF 界面 + 系统托盘 |
| 目标框架 | `net8.0-windows` |
| 发布目标 | `win-x64`，依赖本机已安装的 .NET 8 桌面运行时 |

不支持 macOS、Linux，也不提供浏览器扩展。程序会改当前用户的系统代理、开机启动项，以及系统 `hosts` 文件和 Chrome / Edge 的机器级策略，所以写 `hosts` 和浏览器策略时需要管理员确认。

日常以普通权限运行。单实例：已经在运行时，再启动会提示“绿色访问已经在运行”。

## 实现思路

不扫描网页文字，也不解密 HTTPS。判断依据只有域名：规范化主机名后，看它是否命中名单。白名单优先于黑名单。`127.0.0.1`、`localhost` 永不拦截，以免把本机提示页拦掉。

保护开启后，拦截分三层，覆盖不同上网路径：

```text
用户访问某个网站
        |
        v
  域名规范化、名单匹配
        |
        +-- Chrome / Edge
        |     机器级策略 URLBlocklist / URLAllowlist
        |     关闭 DNS over HTTPS
        |     浏览器自己拦截页面
        |
        +-- 走系统 DNS 的程序
        |     hosts 把名单域名指到 127.0.0.1 和 ::1
        |     解析到本机后连接失败
        |
        +-- 走系统代理的程序
              系统代理指向 127.0.0.1:17890
              HTTP 命中：302 跳到本机提示页 17891
              HTTPS CONNECT 命中：返回 403
              未命中：原样转发
              同时弹出提示窗口和托盘气泡
```

各层具体做法：

1. **域名匹配**（`DomainMatcher`）  
   去掉协议、路径、端口，转小写，国际域名转 ASCII，再去掉开头的 `www.`。`example.com` 能拦住 `www.example.com` 和其它子域名，`notexample.com` 不能命中 `example.com`。

2. **本机 HTTP 代理**（`FilterService` + `SystemProxy`）  
   在 `127.0.0.1` 监听 `17890`（代理）和 `17891`（提示页）。保护开启时，把当前用户的 Internet Settings 改成走这个代理，并备份原来的值。暂停、退出，或下次启动发现上次异常退出时，按备份恢复。这条路只处理走进系统代理的流量；HTTPS 只看 `CONNECT` 里的主机名。

3. **hosts**（`HostsFile`）  
   在 `C:\Windows\System32\drivers\etc\hosts` 末尾写入 `# GreenView begin` 到 `# GreenView end` 一段。每个黑名单域名写主域名和 `www` 前缀，同时写 IPv4 和 IPv6。白名单里的域名不写。暂停或退出时只删这一段，保留文件里其它内容。写完后刷新 DNS。普通进程写失败时，会提权启动同一个 EXE 的 `--hosts-on` / `--hosts-off`。

4. **Chrome / Edge 策略**（`BrowserPolicy`）  
   向 `HKLM\SOFTWARE\Policies\Google\Chrome` 和 `HKLM\SOFTWARE\Policies\Microsoft\Edge` 写入 `URLBlocklist`、`URLAllowlist`，并设置 `DnsOverHttpsMode=off`。策略在页面加载前判断网址，不依赖流量是否进入绿色访问。改完后通常需要完全退出并重新打开浏览器。暂停或退出时按备份恢复策略。

5. **管理与本地数据**  
   密码用 PBKDF2-SHA256（10 万次）只存盐和哈希。开机启动写在当前用户注册表 `HKCU\...\Run\GreenView`。名单、开关、日志都在本机 JSON / 文本文件中。

技术选型：C# / .NET 8、WPF、Windows Forms 托盘。没有第三方 NuGet 包。

## 运行

构建并启动：

```bat
dotnet run --project src\GreenView.App\GreenView.App.csproj
```

自检（不改系统代理、hosts 或注册表）：

```bat
dotnet run --project src\GreenView.App\GreenView.App.csproj -- --self-check
```

开发时如果不想改系统代理：

```bat
dotnet run --project src\GreenView.App\GreenView.App.csproj -- --dev
```

发布：

```bat
dotnet publish src\GreenView.App\GreenView.App.csproj -c Release -r win-x64 --self-contained false -o publish
```

然后运行 `publish\GreenView.exe`。

## 已知限制

- Chrome / Edge 走 URL 黑名单；其它程序主要靠 hosts。未列入名单的网站保持原来的访问路径
- 不解密 HTTPS。拦住后浏览器可能显示无法访问、证书警告，或浏览器自己的拦截页
- Firefox 等不读 Chrome / Edge 策略的程序，主要依赖 hosts 或系统代理
- 如果进程被强制结束，系统代理可能暂时停在 `127.0.0.1:17890`，hosts 拦截仍会保留。再打开一次绿色访问即可恢复代理；暂停保护会清除 hosts 规则
- 写 hosts 和浏览器策略需要管理员确认；拒绝后浏览器拦截可能不生效
