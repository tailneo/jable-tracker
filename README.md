# Jable 新片助手 (Android)

一款轻量级原生安卓应用（支持 Android 7.0 – 15），用于追踪关注女优的最新发售与预约作品，支持自定义名单联想补全、外部浏览器选择跳转、每日定时提醒、微信推送以及基于 **GitHub Releases** 的应用内自动更新。

## 核心功能

- **多源新片抓取**：直接并发检索 DMM 官方 DVD 目录与 AV-Wiki，自动清洗番号前缀并去重。
- **自定义追踪名单 + 智能联想**：支持不限人数自由增删排序；输入中文、繁体、日文、曾用名或拼音首字母即时联想，并联网兜底补全中文全名与精确日文检索名。
- **外部浏览器选择跳转**：点击观看/详情时列出手机内已安装的全部浏览器（带图标），通过独立任务栈在外部浏览器打开，支持“记住选择”或“每次询问”。
- **每日 20:00 定时与微信推送**：内置 WorkManager 定时任务，支持系统通知及 PushPlus / Server酱 / 企业微信群机器人推送。
- **GitHub Releases 自动更新**：在应用右上角菜单点击「检查应用更新 (GitHub)」，自动检测最新版本、展示更新日志、应用内下载进度条并拉起系统覆盖安装（同时支持公开仓库与私有仓库只读 Token）。

## 手机端首次配置 GitHub 更新

1. 安装本仓库 **Releases** 页面中最新发布的 `JableTop20新片助手-vX.Y.Z.apk`。
2. 打开 App，点击右上角 `⋮` → **检查应用更新 (GitHub)**。
3. 输入本仓库地址（格式：`用户名/仓库名`，或直接粘贴完整 GitHub 链接；公开仓库 Token 留空）并保存。
4. 以后每次本仓库发布新 Release，手机端都会自动提示升级，点击「立即下载更新」即可无损覆盖安装（保留已自定义的女优名单、浏览器偏好与已看记录）。

## 开发者发版流程（本地一键打包）

1. 修改 `app/build.gradle` 中的 `versionCode`（每次 +1）和 `versionName`（例如 `"1.4.0"`）。
2. 运行打包脚本：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\release_build.ps1
   ```
3. 脚本会使用本地固定签名密钥（`keystore/jable-release.jks`，不入库）离线编译并校验签名，生成 `dist/JableTop20新片助手-vX.Y.Z.apk`。
4. 在 GitHub 仓库点击 **Releases → Draft a new release**：
   - Tag 填写 `vX.Y.Z`（例如 `v1.4.0`）
   - 填写本次更新日志
   - 上传 `dist/JableTop20新片助手-vX.Y.Z.apk` 并点击 **Publish release**
5. 手机端即可立即收到新版本推送。

> **重要提醒**：请务必妥善备份本地的 `keystore/jable-release.jks` 与 `keystore.properties`（已被 `.gitignore` 排除，切勿上传到公开仓库）。丢失签名密钥会导致后续版本无法覆盖安装。
