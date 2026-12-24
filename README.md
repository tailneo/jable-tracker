# J助手（Android + Windows 便携版）

一款轻量级跨平台新片追踪助手（支持 **Android 7.0 – 15** 原生 App 与 **Windows 10/11** 免安装单文件 `.exe`），内置 **顶级施法材料** 与 **强力新晋法师** 双模块，支持自定义名单中/日文全名联想补全、Jable 收录核验与中文化、高清封面预览、外部浏览器跳转、每日定时提醒、微信推送以及基于 **GitHub Releases** 的应用内自动更新。

## 客户端下载

当前最新版本：**[v1.5.0](https://github.com/tailneo/jable-tracker/releases/tag/v1.5.0)**（[查看全部历史版本 / 最新 Release](https://github.com/tailneo/jable-tracker/releases/latest)）

| 平台 | 适用系统 | 安装包下载（v1.5.0） |
| :--- | :--- | :--- |
| **Android 手机端（APK）** | Android 7.0 – 15 | [下载 JableTracker-v1.5.0.apk](https://github.com/tailneo/jable-tracker/releases/download/v1.5.0/JableTracker-v1.5.0.apk) |
| **Windows 电脑端（EXE）** | Windows 10 / 11（免安装便携版） | [下载 JableTracker-Windows-v1.5.0.exe](https://github.com/tailneo/jable-tracker/releases/download/v1.5.0/JableTracker-Windows-v1.5.0.exe) |

> 提示：所有安装包均保留完整版本号后缀；每次通过 GitHub Actions 发布新版本后，会自动将上方 `README.md` 中的带版本号直链同步更新为最新版本。

## 更新日志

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
  - **云端发版自动同步下载链接**：GitHub Actions 每次发版保持安装包带版本号后缀（`JableTracker-vX.Y.Z.apk` / `JableTracker-Windows-vX.Y.Z.exe`），并自动同步更新 `README.md` 中的版本号直链。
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
3. 自动创建 GitHub Release 并上传带版本号的 `JableTracker-vX.Y.Z.apk` 与 `JableTracker-Windows-vX.Y.Z.exe`，同时自动同步更新 `README.md` 中的下载链接版本号；
4. 几分钟后手机打开 App 即可直接收到新版本更新弹窗！

*(也可以直接在 GitHub 网页的 **Actions → Build & Publish Release → Run workflow** 手动触发云端编译发版。)*
