# 阅己 Reader (Yueji Reader)

面向 **Windows 10 Mobile（Lumia 950 等，1709/15254）** 与 **Windows 10 桌面（x86）** 的本地电子书阅读器。
完全免费、无内购、无会员、无广告；**全程本地运行，不联网、不上传任何书籍或个人数据**。

> Win10 Mobile 商店已关闭，本项目以侧载方式分发，填补该平台全格式开源阅读器的空白。

## 支持格式
CBZ / ZIP / PDF / EPUB / TXT / MOBI / AZW / AZW3
- 纯文字书、图文混排书、纯图片书（写真/漫画）自动分类，也可手动切换 文本/漫画 阅读方式
- MOBI/AZW3 含 Huffman(KF8) 解码、组合文件跨段资源回退、CRES 容器、style/SVG 背景图引用
- DRM 加密书明确拒绝（法律边界）

## 功能
- 书架：封面/进度/系列/标签/搜索/筛选；批量导入
- 长按（触摸/平板）或右键（键鼠）统一菜单：打开 / 编辑信息 / 移出书架 / 书签 / 标注
- 删除只移书架记录，**不删源文件**
- 漫画/PDF：点按左右翻页、中间放大、捏合缩放、深/黑/纸底色
- 文本：目录、字号循环、四套主题（纸色/夜间/白/绿）、章节滑条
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
- 本项目由 **AI 辅助开发**（千问 Qwen 大模型）完成代码实现、格式解析移植与构建部署；
  需求定义、真机验收、体验决策与发布由项目维护者（本仓库所有者）主导。
- 版权与维护责任归项目维护者及贡献者；整体以 GPLv3 发布。
- MOBI/AZW3 解析核心移植自 KindleUnpack（GPLv3），版权归原作者；
  WebP 解码使用 Universal.WebP / libwebp（MIT/BSD），版权归原作者。
- 复用本项目代码请保留上述署名与许可证；详见 [NOTICE.md](NOTICE.md)。

## 已知限制
- 滑动翻页、条漫连续滚动：挂起待优化（当前点按/按钮/滑条翻页）
- 仅侧载分发（平台商店已关闭）
- 个别引用指向非图片资源的插图会跳过（容错）

## English
A local-only, free, open-source ebook reader for Windows 10 Mobile (Lumia) and Windows 10 desktop.
Supports CBZ/ZIP/PDF/EPUB/TXT/MOBI/AZW/AZW3, auto classifies text/mixed/image-only books,
long-press/right-click context menu, bookmarks & notes, reading stats. GPL-3.0. Sideload only.