# J助手（Android + Windows）

一款轻量级跨平台新片追踪助手（支持 **Android 7.0 – 15** 原生 App 与 **Windows 10/11** 免安装单文件 `.exe`），内置 **顶级施法材料** 与 **强力新晋法师** 双模块，支持自定义名单中/日文全名联想补全、Jable 收录核验与中文化、高清封面预览、外部浏览器跳转、每日定时提醒、微信推送以及基于 **GitHub Releases** 的应用内自动更新。

## 客户端下载

当前最新版本：**[v1.6.8](https://github.com/tailneo/jable-tracker/releases/tag/v1.6.8)**（[查看全部历史版本 / 最新 Release](https://github.com/tailneo/jable-tracker/releases/latest)）

| 平台 | 适用系统 | 安装包下载（v1.6.8） |
| :--- | :--- | :--- |
| **Android 手机端（APK）** | Android 7.0 – 15 | [J助手-v1.6.8.apk](https://github.com/tailneo/jable-tracker/releases/download/v1.6.8/JableTracker-v1.6.8.apk) |
| **Windows 电脑端（EXE）** | Windows 10 / 11 | [J助手-v1.6.8.exe](https://github.com/tailneo/jable-tracker/releases/download/v1.6.8/JableTracker-v1.6.8.exe) |

> 提示：所有安装包均保留完整版本号后缀；每次通过 GitHub Actions 发布新版本后，会自动将上方 `README.md` 中的带版本号直链同步更新为最新版本。

## 更新日志

- **v1.6.9**
  - **彻底修复部分影片「Jable发布」仍显示相对时间（如 `ROYD-371` 显示 `1个月前` 而非 `2026/11/19`）**：
    - 升级双端精确「上市於」日期提取为 **3 级瀑布流**：① 4 番号批量锚定 `("上市於" OR "発売された")` → ② 批内未命中自动执行**单条精确补查**（彻底解决批内热门片挤出导致 `ROYD-371` / `JUR-899` 等被跳过的问题）→ ③ 针对摘要截断或中文字幕更新版（Jable 隐藏上市日期）自动回退免费的 `AV-Wiki` 配信開始日并按 JST→UTC `-1天` 精准换算，近乎 100% 展示精确 `YYYY/MM/DD` 上市日期；
    - 缓存版本升级至 `listingDateVer=2`，升级后自动对此前仅停留在相对时间的历史缓存一次性补全精确日期。
- **v1.6.8**
  - **「Jable发布」全面切换为 Jable 精确「上市於」日期（`YYYY/MM/DD`）**：
    - 调整双端发布时间提取优先级，最高优先提取 Jable 页面上的精确「`上市於 YYYY-MM-DD` / `発売された YYYY-MM-DD` / `Released on`」上市日期与明确日历日期，直接替换原先的相对时间（如 `1周前` → `2026/12/17`、`2个月前` → `2026/10/08`）；
    - 新增 **4 番号批量「上市於」自动补齐（每片仅查一次并永久缓存）**：对于因标题过长导致默认摘要截断在「上市於」之前的已收录影片（如 `SNOS-384`/`SNOS-313`/`SNOS-461`/`SNOS-422` 等），自动通过 `("上市於" OR "発売された")` 批量锚定补齐精确上市日期；已有本地缓存中的摘要亦无缝即时升级；
    - 对于已更新为中文字幕版（Jable 用「此作品曾在本站上傳，現已更新至中文字幕版」替代了上市日期）的影片，平滑保留原有相对发布时间，绝不留空。
- **v1.6.7**
  - **面向公开 GitHub 仓库全面重写双端软件更新模块（零配置、免 Token、防限流）**：
    - 彻底移除旧版私密仓库 PAT Token、好友口令 (`JABLE-UPDATE::`) 与剪贴板嗅探等繁琐流程；点击「检查更新」一键直连公开仓库 `tailneo/jable-tracker` 检测新版，弹窗内直接提供「启动时自动检查」开关与「浏览器打开发布页」。
    - 新增 **GitHub API + 零限流公开网页（`/releases/latest` 302 跳转 + `/releases/expanded_assets/` + Release 正文）双通道自动回退**，彻底解决共享代理出口 IP 触发 `api.github.com` 每小时 60 次限流（HTTP 403）导致无法更新的问题。
    - 升级下载与安装体验：实时显示百分比、MB 进度与**实时下载速度（KB/s / MB/s）**、断连自动重试、严格字节数完整性校验（Windows 校验 PE 头 `MZ` 并启动自动清理 `.old`/残留下载；Android 校验 ZIP 头 `PK` 与 `PackageManager` 解析校验）。
    - GitHub Actions 自动从 `README.md` 提取对应版本的中文更新日志写入 Release 正文，应用内弹窗直接呈现完整中文更新说明。
- **v1.6.6**
  - **双端全面支持 Jable `/s0/videos/` 镜像路径索引**：修复此前检索限定 `site:jable.tv/videos/` 与 URL 正则拒绝 `jable.tv/s0/videos/<slug>/` 导致大量真实在库正片漏检的隐藏缺陷（全量 21 位女优实测一次额外找回 `IPZZ-876`/`IPZZ-827`/`IPZZ-802`/`IPZZ-778`/`ROE-499`/`PRED-906`/`DASS-787`/`JUR-719`/`DASS-886`/`ACHJ-080`/`MNGS-089`/`MNGS-034` 等十余部正片）。
  - **修复 Windows 批量 `OR` 核验漏判与高并发软限流**：将 API 并发度由 6 降为 3 防突发软限流，且对所有多番号 `OR` 批内未命中番号无条件执行单条精确补查，彻底消除批内漏判（立即找回 `FNS-256`/`FNS-247`/`IPZZ-971`/`IPZZ-854`/`MIRD-284` 等已收录正片）。
  - **全量 21 位女优实测补齐跨厂牌复刻/合集/写真降权规则**：拦截 `【ベストヒッツ】`、`【特選アウトレット】`、`作品集`、`厳選セレクト`、`20時間25分`/`240分`、`合計XX回`、`XXタイトル` 以及 `IPOK-`/`BMW-`/`HMIX-`/`RROY-`/`ATKD-`/`KRBV-` 合集厂牌和 `REBDB-`/`MARR-`/`MARN-` 写真蓝光 DVD；修复 `\bBEST` 在日文后（如 `種付けBEST`）因 Unicode 词边界失效的问题，并将 Windows AV-Wiki 超时放宽至 9 秒。
- **v1.6.5**
  - **彻底修复当红女优近期新作漏抓（如河北彩花 `SNOS-535`、瀬戸環奈 `SNOS-384`/`SNOS-313` 等）**：
    - DMM DVD 搜索升级为 `/limit=120/sort=date/`，避免热门女优（尤其是 S1 / MOODYZ 系）首页前 30 条被 `OFJE-*`/`MIZD-*` 多人合集与蓝光/特典重复版占满导致 1～3 个月内新作根本无法进入视野；
    - 建立**正片 / VR与写真DVD / 合集复刻**三级目录优先级（自动将 `SIVR-*`/`*VR-*`、`OAE-*`/`FWAY-*` 等 Jable 极少收录的 VR/写真 DVD 以及 `OFJE-*`/`MIZD-*`/`JUSD-*` 等合集降权，且抓取配额仅统计正片，杜绝非正片挤占 `maxPerActress` 名额）；
    - 精准化合集关键词规则，消除对单人新作常见词的误伤（如 `ベストマッチ`、`ズリネタコンプリート`、`24時間パイズリ/犯してあげる` 等），并保留 DMM `sort=date` 对已发售无日期新作的原生最新顺位。
  - **全面强化 Jable 发布时间解析与防评论时间串扰**：新增繁体中文 `X 星期前` / `禮拜前` 与日文 `X 週間前` 精准识别；引入 4 级可信度提取与跨多语言命中择优合并（优先采用「相对时间 + 播放量」与 `上市於/発売された YYYY-MM-DD`），彻底避免页面末尾网友评论时间或 Google `date` 重抓时间覆盖真实影片上传时间。
- **v1.6.4**
  - **搜索逻辑与防旧片优化（彻底过滤 1 年前旧片）**：DMM 抓取自动剔除超 1 年旧目录并将多女优合集/BEST 降权，限制 AV-Wiki 无日期旧文数量并不再伪造「最新收录」日期；双端新增**时间范围筛选**（默认 **1年内 / ≤360天**，自动过滤 Jable 上标注「1年前 / 数年前」的旧片，支持一键切换 `近3个月` / `近半年` / `1年内` / `全部`，后台定时与微信推送同步生效）。
  - **「发售」模块全面升级为「Jable发布」时间**：双端自动从 Jable 索引结果（支持中/日/英相对上传时间、明确上市日期、Serper/Brave API 日期并跨多条命中合并，无缝兼容旧缓存）提取真实上传时间，Windows 表格列头/详情栏/HTML 报告/微信推送与 Android 卡片/详情弹窗及排序（`Jable最新`）全面切换展示 Jable 发布时间。
- **v1.6.3**
  - **双端改名女优别名互认与 AV-Wiki/DMM 别名并发补查**：内置 15 组常见日文改名女优映射（`河北彩花 ↔ 河北彩伽`、`新ありな ↔ 橋本ありな`、`凪ひかる ↔ 汐世/有栖花あか`、`楓カレン ↔ 田中レモン`、`本郷愛 ↔ 二階堂夢`、`美谷朱音 ↔ 美谷朱里`、`miru ↔ 坂道みる`、`山岸あや花 ↔ 山岸逢花`、`葵いぶき ↔ 翼あおい` 等），无论名单中保存新名还是旧名，抓取时均会并发补查别名源并去重汇总，彻底解决改名导致的漏抓问题；同时放宽 Windows 端 AV-Wiki 超时并同步默认 Top 20 名单。
- **v1.6.2**
  - **Windows 端高 DPI 窗口与全屏完整适配**：修复 200%/150% 等高缩放屏幕下默认窗口高度超出屏幕工作区导致底部状态栏与按钮被任务栏遮挡的问题；默认以最大化完整展示全部界面，还原窗口与全部设置弹窗均自动约束在当前屏幕可用工作区内；右侧封面区域按实际标题栏、操作按钮栏高度动态计算，避免简介区被挤压。
- **v1.6.1**
  - **彻底修复双端封面加载失败**：将 AV-Wiki 抓取的 `awsimgsrc.dmm.co.jp/pics_dig/...?...&f=webp` 封面自动改写为稳定直出的 `pics.dmm.co.jp` 高清 JPEG（`pl.jpg`），修复 Windows 正则吃掉 `?` 导致 URL 损坏的 Bug，新增基于 `DetailUrl`/`CoverUrl`/番号的多候选高清封面兜底、瞬断自动重试以及 Windows 封面失败「点击重试」。
  - **双端新增 IPv4 优先防污染链路，彻底解决代理 Fake-IP 下的搜索引擎与源站超时**：Windows 端通过 `BindIPEndPointDelegate`、Android 端通过 OkHttp `IPv4FirstDns` 自动优先连接 IPv4（兼容纯 IPv6 网络），修复 Clash/TUN Fake-IP 环境下被 IPv6 穿透导致的 Yahoo Japan 超时、FANZA 配信与封面连接重置问题，免费引擎探测瞬间满血恢复。
  - **修复 Bing 国际版解析与跳转问题**：补全国际版英文 Cookie、修复多条 `u=a1` Base64 重定向仅解首条与嵌套 `<li>` 截断问题、支持 `global.bing.com` 回退，并防止被代理分流直连 `cn.bing.com` 时误判成功缓存为未收录。
- **v1.6.0**
  - **Windows 端应用内自动更新与模块化架构重构**：将 5,400+ 行单文件拆分为 15 个高内聚模块（仍保持系统 `.NET 4.x` 零依赖便携编译）；新增 GitHub Releases 应用内自动检查更新、私有库 PAT、剪贴板自动识别 `JABLE-UPDATE::` 好友更新口令与带进度条自替换重启，EXE 内嵌正式版本号元数据。
  - **双端 Jable 核验引擎全面修复与提速**：Windows 端新增 **Yahoo Japan** 免费主核验引擎；Android 端修复 Yahoo 无命中/遇验证码时不回退 Bing / DDG 的缺陷，并移植 Bing `u=a1` 解码、DDG Lite POST、4 番号批量 `OR` 查询、跳过已看加速及 **Serper / Brave API 配置与诊断面板**；双端统一支持 `-c1`/`-c2`/`%2F` 中字匹配、无中字缓存自动过期升级与 API 失败自动回退。
  - **双端抓取与翻译性能跃升**：DMM DVD + **FANZA Digital** + AV-Wiki 并发抓取，修复 `4k/8k/bd` 与 `T28`/`259LUXU` 等番号解析，Android 新人页并发抓取提速 3–5 倍；移植 8 标题批量翻译与长文分段（消除 414 与 MyMemory 截断）。
  - **Android 端高清大图 + 影片详情弹窗 + 流畅度升级**：封面加载升级高清 `pl.jpg` + 本地磁盘缓存 + 点击全屏大图预览；新增 BottomSheet 影片详情页（按需拉取并缓存 DMM 完整剧情、片商、时长，支持中日原文切换与单条重验）；列表升级 `DiffUtil` 无闪烁刷新，女优管理支持长按拖拽排序。
  - **双端实用新功能与跨设备互通**：双端新增 **★ 收藏夹**、**仅看中字**、**4 种排序模式**、**撤销已看 / 已看记录管理**、**新人一键「+ 加入追踪」**、**`watchlist.json` 导出/导入（Windows ↔ Android 互通）**、**缓存管理**与**深浅色主题手动切换**；Windows 端补全全部弹窗深色模式、窗口位置/分栏记忆、快捷键（`F5`/`Ctrl+F`/`Enter`/`Esc`）、自定义浏览器/无痕模式与磁盘封面缓存。
  - **稳定性、安全与 Android 13–15 适配**：修复 Windows GDI 字体/HTTP 连接泄漏、原子写盘+损坏恢复+命名互斥锁；修复 Android 首选浏览器失效、系统切换深浅色丢失扫描结果、未知来源授权后安装中断、云备份排除敏感 Token、关闭全局明文流量、暗黑模式对比度与小屏按钮溢出；双端修复微信推送（`[中字]` 标签、企微 4KB 防超限、返回码校验、测试推送、推送成功后再标已看）。
- **v1.5.1**
  - **品牌与模块更名**：软件与 Android App 统一更名为 **J助手**，双端顶部双模块更名为 **顶级施法材料** 与 **强力新晋法师**。
  - **系统自动深浅色模式（白天/黑夜自适应）**：Windows 端与 Android 端均根据系统主题自动切换白天/黑夜模式（Windows 端支持标题栏与界面实时跟随系统切换）。
  - **Windows 端极致大封面左右分栏与简介去重**：移除冗余模块提示，压缩左侧列表列宽与筛选栏并将模块切换与筛选收归左侧，右侧约 2/3 区域专门最大化展示高清封面与去重后的中文简介，点击封面可弹窗查看大图。
  - **「强力新晋法师」全面升级**：自动收录范围扩大至**近半年（多页并发抓取 FANZA 出道人气榜/发售榜 + DMM/AV-Wiki 新人）**，并新增重点潜力新人追踪（收录 桐谷エマ、一宮留衣 等）。
- **v1.5.0**
  - **新增「实力新人」模块（Android + Windows 双端同步）**：自动收录潜力新人女优，完整复用 Jable 收录核验、中文标题/简介翻译、封面预览、已看去重、筛选、微信推送与一键播放体验。
  - 在 `README.md` 新增完整版本更新信息。
- **v1.4.1**
  - **Windows 端影片介绍新增封面预览**：底部「影片中文介绍」面板左侧新增异步封面展示（优先高清封面 + 本地内存缓存），支持点击封面弹出高清大图窗口。
  - **云端发版自动同步下载链接**：GitHub Actions 每次发版保持安装包带版本号后缀（`JableTracker-vX.Y.Z.apk` / `JableTracker-vX.Y.Z.exe`），并自动同步更新 `README.md` 中的版本号直链。
- **v1.4.0**
  - 双端新增 Jable 公开索引核验与未收录自动过滤、一键直达默认浏览器播放、标题与简介自动中文化。
- **v1.3.1**
  - Android 端新增好友更新口令一键复制与剪贴板自动识别导入。
- **v1.3.0**
  - 首发 GitHub Releases 应用内自动更新、外部浏览器选择、女优全名联想补全与默认热门 Top 20 名单，并接入 GitHub Actions 云端自动签名发版。

## 目录结构

- `app/` — 原生 Android（Java 17 + Material 3）项目源码
- `windows/` — Windows 便携版（C# WinForms，使用系统自带 `.NET 4.x` 零依赖编译）源码
- `.github/workflows/release.yml` — GitHub Actions 云端自动签名编译与发版流水线

## 手机端自动更新

1. 安装本仓库 [**Releases**](https://github.com/tailneo/jable-tracker/releases/latest) 页面中最新发布的 `JableTracker-vX.Y.Z.apk`。
2. App 已内置默认更新源 `tailneo/jable-tracker`，打开即支持自动检查更新；也可在右上角 `⋮` → **检查应用更新 (GitHub)** 手动检查或修改更新源。
3. 以后每次本仓库发布新 Release，手机端都会自动提示升级，点击「立即下载更新」即可无损覆盖安装（保留已自定义的女优名单、浏览器偏好与已看记录）。

## 多台电脑无缝开发与云端一键发版（GitHub Actions）

### 首次在新电脑拉取代码
```powershell
git clone https://github.com/tailneo/jable-tracker.git
cd jable-tracker
```
换电脑继续开发前先执行 `git pull`，改完代码 `git push` 即可。

### 发布新版本（任意电脑均可，无需安装 Android SDK）
确保仓库 `Settings → Secrets and variables → Actions` 已配置 4 个签名机密变量：
- `ANDROID_KEYSTORE_BASE64`
- `ANDROID_KEYSTORE_PASSWORD`
- `ANDROID_KEY_ALIAS`
- `ANDROID_KEY_PASSWORD`

在任意电脑改完代码并推送后，只需打一个新版本标签并推送：
```powershell
git tag v1.4.0
git push origin v1.4.0
```
GitHub Actions 云端会自动完成：
1. 自动按标签号递增 `versionName` 与 `versionCode`，使用正式密钥编译并校验 **Android Release APK**；
2. 在 Windows 云端编译 **Windows 便携版 `.exe`**；
3. 自动创建 GitHub Release 并上传带版本号的 `JableTracker-vX.Y.Z.apk` 与 `JableTracker-vX.Y.Z.exe`，同时自动同步更新 `README.md` 中的下载链接版本号；
4. 几分钟后手机打开 App 即可直接收到新版本更新弹窗！

*(也可以直接在 GitHub 网页的 **Actions → Build & Publish Release → Run workflow** 手动触发云端编译发版。)*
