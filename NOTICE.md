# NOTICE / 署名与来源

阅己 Reader (Yueji Reader)
Copyright (c) 2026 jackadmi11 及贡献者
维护者：jackadmi11 (https://github.com/jackadmi11)

## 开发方式披露
本项目的代码实现、电子书格式解析移植、构建与部署由 AI 助手（千问 Qwen4-Max）辅助完成；
产品需求、功能取舍、真机验收与发布决策由项目维护者（人类）主导。
按开源社区透明性惯例在此如实披露。

## 第三方组件与署名（许可证强制保留）
1. KindleUnpack — https://github.com/kevinhendricks/KindleUnpack
   许可：GPLv3。本项目 MOBI/AZW3(KF8) 解析核心（INDX/TAGX/CTOC、FDST/skeleton/fragment
   重组、Huffman/CDIC 解码、资源表与引用映射）为其算法的 C# 移植。
   因包含该移植，本项目整体以 GPLv3 发布（见 COPYING.txt）。
2. Universal.WebP — https://github.com/haroldma-zz/Universal.WebP （MIT）
   及其内含 libwebp（BSD 类许可）。用于 WebP 图像解码。
3. 其余代码为原创；书籍内容版权归原作者，本项目不分发任何书籍。

## 复用条件
- 保留本 NOTICE 与 COPYING.txt；
- 衍生作品同样以 GPLv3 发布；
- 不得移除第三方署名。
