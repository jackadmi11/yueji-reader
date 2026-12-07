# 阅己 Reader (Yueji Reader)

面向 **Windows 10 Mobile** 与 **Windows 10 桌面（x86）** 的本地电子书阅读器。
完全免费、无内购、无会员、无广告；**全程本地运行，不联网、不上传任何书籍或个人数据**。

> Win10 Mobile 商店已关闭，本项目以侧载方式分发，填补该平台全格式开源阅读器的空白。

## 支持格式
CBZ / ZIP / PDF / EPUB / TXT / MOBI / AZW / AZW3
- 纯文字书、图文混排书、纯图片书（写真/漫画）自动分类，也可手动切换 文本/漫画 阅读方式
- MOBI/AZW3 含 Huffman(KF8) 解码、组合文件跨段资源回退、CRES 容器、style/SVG 背景图引用
- DRM 加密书明确拒绝（法律边界）

## 功能
- 主界面 UWP 风格 Pivot 四标签：书库 / 标签 / 统计 / 设置；继续阅读卡片、今日进度、底部命令栏
- 书架：封面/进度/系列/标签/搜索/筛选；批量导入
- 长按（触摸/平板）或右键（键鼠）统一菜单：打开 / 编辑信息 / 移出书架 / 书签 / 标注
- 删除只移书架记录，**不删源文件**
- **每本书专属阅读设置面板**：阅读页点「⚙ 设置」整屏弹出，大按钮竖屏友好；本书设置自动记忆，只影响这本书
- 全局设置页：分组可视化、即时生效、实时预览、一键恢复默认
- 漫画/PDF：点按左右翻页、**左右滑动跟手翻页动画**、捏合缩放、深/黑/纸底色、**条漫连续滚动模式**（按屏幕物理像素解码，高分屏不模糊）
- 文本：**分页阅读（CSS 分栏+翻页动画）/ 滚动阅读双模式**每本可切换；目录、**字号 14–40 滑条**、四套主题（纸色/夜间/白/绿）、章节滑条；调字号/换主题/切模式**保持当前阅读进度**
- **日本漫画右开（RTL）**：全局默认 + 每本书覆盖，点按/滑动/滑条全镜像
- **沉浸式阅读**：上下工具栏悬浮半透明、点中间显隐、自动淡出；鼠标悬停边缘唤出（小说/漫画通用）
- 书签 + 文字标注（笔记），统计面板可查看/跳转/删除
- 阅读统计：今日时长/目标进度、累计、阅读天数、月日历
- 日志一键导出排错

## 安装
见 [使用文档.md](使用文档.md)。手机需开发者模式 + USB 侧载；电脑双击 appx（首次需信任随附开发证书）。

## 构建
- Visual Studio 2019 + Windows 10 SDK 19041（UWP 工作负载 + C++ UWP 工具）
- 打开 `ReaderApp.sln`，选 Release + ARM（手机）或 x86（桌面）构建
- 目标平台 min 10.0.10586 / target 10.0.19041；界面仅用 10586 时代 API 以兼容 15254

## 许可与来源
- 本项目整体 **GPLv3**（见 [COPYING.txt](COPYING.txt)）
- MOBI/AZW3 解析核心移植自 [KindleUnpack](https://github.com/kevinhendricks/KindleUnpack)（GPLv3）
- WebP 解码使用 [Universal.WebP](https://github.com/haroldma-zz/Universal.WebP) / libwebp（MIT/BSD）
- 其余代码原创；书籍内容版权归原作者

## 开发方式与署名
- 本项目由 **AI 辅助开发**（千问 Qwen4-Max）完成代码实现、格式解析移植与构建部署；
  需求定义、真机验收、体验决策与发布由项目维护者（本仓库所有者）主导。
- 版权与维护责任归项目维护者及贡献者；整体以 GPLv3 发布。
- MOBI/AZW3 解析核心移植自 KindleUnpack（GPLv3），版权归原作者；
  WebP 解码使用 Universal.WebP / libwebp（MIT/BSD），版权归原作者。
- 复用本项目代码请保留上述署名与许可证；详见 [NOTICE.md](NOTICE.md)。

## 已知限制
- 仅侧载分发（平台商店已关闭）
- 个别引用指向非图片资源的插图会跳过（容错）
- Win10 Mobile 15254 的 WebView 为老 EdgeHTML 内核，已针对其视口缩放、首帧渲染、触控事件缺失做专门适配；其他未测试的旧版本不保证体验

## English
A local-only, free, open-source ebook reader for Windows 10 Mobile (Lumia) and Windows 10 desktop.
Supports CBZ/ZIP/PDF/EPUB/TXT/MOBI/AZW/AZW3, auto classifies text/mixed/image-only books.
Per-book settings panel (font 14–40, themes, paged/scroll layout, RTL for manga), swipe page-turn
with follow-finger animation, webtoon strip mode, immersive auto-hiding toolbars,
long-press/right-click context menu, bookmarks & notes, reading stats. GPL-3.0. Sideload only.
