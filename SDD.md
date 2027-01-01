# 绿色访问 GreenView 软件设计说明

版本：0.1.0  
路径：`D:\ideaproject\study\greenview`  
日期：2026-12-27

这份文档按实际落地的顺序写。每一层都说明要解决什么、用什么技术、为什么这样选，以及在这台电脑上验证后的结果。

## 1. 目标

做一个 Windows 本机程序。用户访问黑名单里的网站时，立刻给出安全提示；继续访问时只拦住这个网站，不断开整机网络。

第一版范围：

- Windows 桌面 EXE，托盘常驻
- 域名黑名单和白名单
- 管理密码保护设置、暂停和退出
- 本地访问记录，不上传

明确不做：

- Chrome 插件
- 页面正文识别、截图识别
- HTTPS 解密
- 整机断网
- 远程监控和云端同步

## 2. 技术选型

| 层次 | 选用 | 原因 |
|---|---|---|
| 语言和运行时 | C# / .NET 8，`net8.0-windows` | 要改注册表、托盘、hosts、本机代理，Windows API 直接可用 |
| 界面 | WPF | 设置窗口、密码框、提示窗口 |
| 托盘 | Windows Forms `NotifyIcon` | WPF 没有现成托盘控件，同一个 exe 里同时引用 WinForms |
| 图标 | `greenview.ico`，工程属性 `ApplicationIcon` | exe、窗口、任务栏、托盘共用 |
| 数据 | JSON 文件 | 名单、密码和设置量很小，不引入数据库 |
| 密码 | PBKDF2-SHA256，10 万次，16 字节盐，32 字节结果 | 只存哈希，不存明文 |
| 打包 | `dotnet publish -c Release -r win-x64 --self-contained false` | 依赖本机已安装的 .NET 8 桌面运行时 |

本机原来没有 .NET SDK。开发前通过 winget 安装了 `Microsoft.DotNet.SDK.8` 8.0.428，运行时是 8.0.34。

没有使用 Java、Electron、SQLite 或第三方 NuGet 包。名单匹配、代理、hosts 都是自己写的。

## 3. 目录

```text
greenview
  GreenView.sln
  SDD.md
  README.md
  data\blocklist.txt          首次运行时复制进用户数据的内置名单
  src\GreenView.App           唯一工程，界面和拦截都在这里
  publish\GreenView.exe       当前发布结果
```

运行时数据在 `%LocalAppData%\GreenView`：

- `state.json`：密码哈希、开关、文案、黑白名单
- `access.log`：时间、动作、域名，最多保留 2000 行
- `proxy-backup.json`：改系统代理前的原值
- `browser-policy-backup.json`：改浏览器策略前的原值

## 4. 模块

所有代码都在命名空间 `GreenView`。

| 文件 | 职责 |
|---|---|
| `App.xaml.cs` | 启动、单实例、托盘、保护开关、三种启动参数 |
| `MainWindow` | 名单、记录、设置 |
| `PasswordWindow` | 设密码和校验密码 |
| `WarningWindow` | 拦截后的置顶提示 |
| `DomainMatcher` | 域名规范化、主域名匹配、白名单优先 |
| `AppStore` | 读写 `state.json` 和日志 |
| `PasswordHasher` | PBKDF2 |
| `Autostart` | 当前用户开机启动项 |
| `SystemProxy` | 开关系统代理并备份恢复 |
| `FilterService` | 本机 HTTP 代理和提示页 |
| `HostsFile` | 写入和清除 hosts 规则 |
| `BrowserPolicy` | 写入 Chrome / Edge 的机器级策略 |
| `SelfCheck` | `--self-check` 自检 |

启动参数：

- `--self-check`：只跑匹配和密码自检，不改系统
- `--dev`：启动界面和代理，不改系统代理
- `--hosts-on` / `--hosts-off`：提权后的短进程，只写或清 hosts 和浏览器策略，然后退出

单实例用互斥量 `GreenView.SingleInstance`。第二个进程直接提示已在运行。

## 5. 分步设计

### 5.1 第一步：只做 EXE

插件只能管 Chrome，用户关掉扩展或换浏览器就失效，插件也断不了系统连接。

EXE 常驻在本机，名单和记录都留在本地。开机启动写在：

`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GreenView`

值是带引号的 `GreenView.exe` 完整路径。

### 5.2 第二步：用域名名单判断

不扫描页面文字。成人站没有统一页面特征，HTTPS 下也拿不到正文。

`DomainMatcher.NormalizeHost` 做这些事：

- 去掉协议、路径、端口，转小写
- 国际域名转 ASCII
- 去掉开头的 `www.`，`www.example.com` 和 `example.com` 视为同一站点
- `www.example.com` 能命中名单里的 `example.com`，反过来也一样
- `notexample.com` 不能命中 `example.com`
- `127.0.0.1`、`localhost` 永不拦截，避免把本机提示页拦掉
- 白名单优先于黑名单

内置名单在 `data\blocklist.txt`。只有用户目录里还没有 `state.json` 时才导入一次。之后以 `state.json` 为准。

### 5.3 第三步：本机 HTTP 代理

这是最初的拦截方式。

`FilterService` 在 `127.0.0.1` 上开两个端口：

- `17890`：HTTP 代理
- `17891`：安全提示页

`SystemProxy` 把当前用户的 Internet Settings 改成：

- `ProxyEnable = 1`
- `ProxyServer = 127.0.0.1:17890`
- `ProxyOverride = localhost;127.*;<local>`

改之前把原来的三项写进 `proxy-backup.json`。暂停、退出，或下次启动发现上次异常退出时，按备份恢复。刷新用 `wininet.dll` 的 `InternetSetOption`，选项 39 和 37。

代理处理两类请求：

- 普通 HTTP：命中名单就返回 302，跳到 `http://127.0.0.1:17891/warn?host=域名`
- `CONNECT host:443`：命中名单就返回 `403`，不建立隧道；未命中就连接目标并双向转发

提示页是代理进程里直接拼出来的 HTML，不单独起 Web 服务器。命中后还会弹出 `WarningWindow`，并在托盘冒泡。同一域名 2 秒内不重复弹窗。

这条路只拦走进系统代理的程序。它不解密 HTTPS，只看 `CONNECT` 里的主机名。

验证结果：用 `curl -x http://127.0.0.1:17890` 访问名单站点会得到 403，普通站点能返回 200。Chrome 在这台电脑上没有走这个代理。

### 5.4 第四步：hosts

这台电脑安装了深信服 aTrust。Chrome 的外部连接走到 `112.13.223.157:6523`，不进入 `17890`。系统代理因此失效。

第二层改 hosts。保护开启时，在 `C:\Windows\System32\drivers\etc\hosts` 末尾写入一段：

```text
# GreenView begin
127.0.0.1 pornhub.com
::1 pornhub.com
127.0.0.1 www.pornhub.com
::1 www.pornhub.com
# GreenView end
```

每个黑名单域名写主域名和 `www` 前缀，同时写 IPv4 和 IPv6。白名单里的域名不写。暂停或退出时只删除这一段，保留文件里其他程序写的内容，例如 aTrust 自己的行。

写完后执行 `ipconfig /flushdns`。

hosts 需要管理员权限。普通进程先直接写；失败再用 `runas` 启动同一个 exe 的 `--hosts-on` 或 `--hosts-off`。当前 Windows 账户在管理员组里，但日常进程是中等完整性级别，所以会弹出提权确认。

验证结果：Windows 自己的解析把 `www.pornhub.com` 解析成 `127.0.0.1` 和 `::1`，不用代理的 `curl` 连接 443 失败。Chrome 仍然能打开网站。

### 5.5 第五步：Chrome 解析规则

hosts 对 Windows 解析器有效，对这台 Chrome 无效。`nslookup` 使用 `114.114.114.114`，返回真实地址 `66.254.114.41`，说明绕过 hosts 的解析还在。

于是在机器级注册表写入：

- `HKLM\SOFTWARE\Policies\Google\Chrome`
- `HKLM\SOFTWARE\Policies\Microsoft\Edge`

写入两项：

- `HostResolverRules`：`MAP pornhub.com 127.0.0.1,MAP *.pornhub.com 127.0.0.1,...`
- `DnsOverHttpsMode=off`

这项设计是错的。`HostResolverRules` 只是 Chrome 的命令行参数 `--host-resolver-rules`，不是企业策略。官方策略页不存在，Chrome 158 会忽略这个注册表值。`DnsOverHttpsMode` 是正式策略，但关掉加密 DNS 不能阻止 aTrust 自己解析域名。

所以 Chrome 重启后仍然只有到 aTrust `6523` 的连接，绿色访问日志没有新的拦截记录。

### 5.6 管理保护

首次启动要求设置至少 4 位密码，并再输入一次确认。密码用 PBKDF2 保存盐和哈希。

打开主窗口、暂停保护、退出程序都要重新输入密码。密码错误就停在当前状态。

托盘菜单只有“打开设置”和“退出”。主窗口可以添加黑白名单、导入导出黑名单、查看和清空记录、改提示文案、开关开机启动。界面不能删除名单。改名单后会重新写 hosts 和浏览器策略。

## 6. 一次访问实际走过的路

```text
Chrome
  -> aTrust 本地通道 112.13.223.157:6523
  -> aTrust 自己解析域名
  -> 网站真实地址

Windows 其他按系统解析的程序
  -> hosts
  -> 127.0.0.1
  -> 本机 443 没有绿色访问的服务，连接失败

按系统代理上网的程序
  -> 127.0.0.1:17890
  -> 命中名单：HTTP 跳到提示页，HTTPS 返回 403，并弹提示窗
  -> 未命中：原样转发
```

绿色访问当前只能稳定拦住第二、第三条路。用户实际使用的 Chrome 走第一条，所以网站还能打开，也没有提示。

## 7. 这台电脑上已经确认的事实

- 绿色访问进程、开机启动、系统代理 `127.0.0.1:17890` 都在
- hosts 段已写入，系统解析结果是本机地址
- Chrome 158.0.8127.108 从策略写入之后重新启动过
- Chrome 的活动连接在 aTrust 的 `6523`，不在 `17890`
- 访问日志最后一条仍是开发时的探测，不是用户后来的浏览
- 本机 `443` 曾被 VMware `vmware-hostd` 占用，所以即使解析到本机，也不适合在 `443` 上放提示页

## 8. 下一步应改的设计

Chrome 正式策略里能按网址拦截的是 `URLBlocklist`，注册表位置是：

`HKLM\SOFTWARE\Policies\Google\Chrome\URLBlocklist`

它在页面加载前判断网址，不依赖 hosts，也不依赖流量有没有进绿色访问。Edge 对应 `HKLM\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist`。策略变更后 Chrome 通常要完全退出再打开。

这一步还没写进当前程序。现有的 `HostResolverRules` 应视为无效设计，不能再当作拦截手段。

即使加上 `URLBlocklist`，也只覆盖 Chrome 和 Edge。Firefox 或其他不读这两项策略的程序，仍然要靠 hosts 或它们自己的过滤。aTrust 继续转发时，绿色访问自己的提示页不一定出现，浏览器会显示 Chrome 自己的拦截页。

## 9. 构建和检查

```bat
dotnet build D:\ideaproject\study\greenview\GreenView.sln -c Debug
D:\ideaproject\study\greenview\src\GreenView.App\bin\Debug\net8.0-windows\GreenView.exe --self-check

dotnet publish D:\ideaproject\study\greenview\src\GreenView.App\GreenView.App.csproj ^
  -c Release -r win-x64 --self-contained false ^
  -o D:\ideaproject\study\greenview\publish
```

自检覆盖域名规范化、子域名匹配、白名单优先、密码校验、hosts 文本和 Chrome 规则字符串。自检不修改系统代理、hosts 或注册表。
