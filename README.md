<picture>
  <source media="(max-width: 600px)" srcset="docs/reading-preview-mobile.png">
  <img src="docs/reading-preview.png" alt="FloatLeaf 浮页，摸鱼专用epub阅读器。深绿色背景上的半透明窗口里是《浮页》第一章「读书人的事不叫摸」，正文写着「上班不摸鱼，那我不白上了」和「摸了......」。">
</picture>

<p align="center">
  <strong><a href="https://github.com/LeFeuFollet/FloatLeaf_epubReader/releases/latest/download/FloatLeaf-Windows.zip">下载 Windows 便携版 ↓</a></strong>
  &nbsp;·&nbsp; <strong><a href="https://github.com/LeFeuFollet/FloatLeaf_epubReader/releases/latest/download/FloatLeaf-macOS-arm64.dmg">下载 macOS 版（Apple 芯片）↓</a></strong>
</p>

浮页是一个可以置顶的 EPUB 阅读器。把电子书拖进小窗就能读。

<a name="移开鼠标隐藏书窗"></a>

## 自动隐藏

点顶栏的方框开启自动隐藏。鼠标移出时，阅读窗口会隐藏，移回原来的位置就会出现。

<p align="center">
  <img src="docs/hover-hide.gif" width="740" alt="鼠标移开后，底下编辑器里的六行字完整露出。移回原处，《基督山伯爵》的书页重新出现。">
</p>

## 按住阅读

按住 `Alt+Q`（Mac 上是 `⌥Q`）显示书页，松手就隐藏。鼠标可以留在别的窗口，用 `J`、`L` 或滚轮翻页。想用单键，在阅读设置里选「单键」，默认是 `C`。

<p align="center">
  <img src="docs/hold-to-read.gif" width="740" alt="在编辑器里按住 Alt+Q 显示书页，鼠标留在窗外翻页，松开后书窗隐藏。">
</p>

想回到普通阅读，按住显示键时点一下 `Esc`。书窗已经隐藏时，也可以右键 Windows 托盘或 Mac 程序坞里的浮页图标，选「退出按住阅读」。

## 透明度

背景和文字可以分开调，搜索、摘抄本和脚注也跟着变。把「背景不透明度」拉到 0%，文字就直接浮在其他窗口上。

<p align="center">
  <img src="docs/opacity.gif" width="740" alt="背景不透明度从 100% 降到 0%，露出底下的编辑器。随后文字不透明度也从 100% 降到 0%。">
</p>

## 脚注

点正文里的上标，脚注就在旁边展开。再点一下正文就能收起。

<p align="center">
  <img src="docs/inline-note.gif" width="740" alt="点「士麦那」旁的上标，脚注显示这座港口现在叫伊兹密尔。">
</p>

## 摘抄本

选中一段文字后松开鼠标，点「摘抄」保存，或点「复制」放进剪贴板。

按 `Ctrl+B`（Mac 上按 `⌘B`）打开摘抄本。摘抄按书归类，点其中一条就会跳回原文，高亮当时选中的那段文字。

<p align="center">
  <img src="docs/excerpts.gif" width="740" alt="从《基督山伯爵》摘下「守护圣母院的瞭望哨打出了信号」。点开这条摘抄，书页回到第一章并标出原句。">
</p>

## 书内搜索

按 `Ctrl+F`（Mac 上按 `⌘F`）打开搜索，可以从当前阅读位置向前或向后找。

**向前搜索**直接列出前文中匹配的段落。点一条跳到原文，按 `Alt+←` 回到搜索前的位置。

<p align="center">
  <img src="docs/search-earlier.gif" width="740" alt="从第二章向前搜「领港员」，点结果回看第一章法老号进港的段落，再返回第二章。">
</p>

**向后搜索**默认只列出结果编号。点一次看章名和正文预览，再点同一条才会跳到原文。

<p align="center">
  <img src="docs/search-demo.gif" width="740" alt="从第一章向后搜「楼梯」。点一次结果预览唐泰斯回家的段落，再点一次跳到第二章。">
</p>

---

[使用指南](docs/guide.md) · [从源码构建](docs/guide.md#从源码构建) · [历史版本源码](https://github.com/LeFeuFollet/FloatLeaf_epubReader/tags) · [反馈问题](https://github.com/LeFeuFollet/FloatLeaf_epubReader/issues)

源码采用 [MIT 许可证](LICENSE)。[内置字体与许可](assets/fonts/README.md)
