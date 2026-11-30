<picture>
  <source media="(max-width: 600px)" srcset="docs/reading-preview-mobile.png">
  <img src="docs/reading-preview.png" alt="FloatLeaf · 浮页，Windows 悬浮 EPUB 阅读器。半透明的阅读窗叠在深色编辑器的工作笔记上。">
</picture>

<p align="center">
  <strong><a href="https://github.com/LeFeuFollet/FloatLeaf/releases/latest/download/FloatLeaf-Windows.zip">下载 Windows 便携版 ↓</a></strong><br>
  <sub>Windows 10 / 11 &nbsp;·&nbsp; .NET Framework 4.8</sub>
</p>

解压后双击 `FloatLeaf.exe`，拖进一本 EPUB，或点「内置试读」翻开《窗边手记》。

## 鼠标移开，书就收起来

点顶栏的小方框，切到虚线。指针移出小窗，正文和工具栏一起隐去，露出底下的桌面。移回原处，还是刚才那一行。

<p align="center">
  <img src="docs/hover-hide.gif" width="680" alt="打开移开鼠标时隐藏，将指针移出阅读窗，整扇小窗消失。指针移回后，原来的段落重新出现。">
</p>

## 把底色调淡，只留几行字

在设置里分别拖动「背景不透明度」和「文字不透明度」。想只留正文，就关掉「移开鼠标时隐藏」，把背景调到 0%，再移开鼠标。

<p align="center">
  <img src="docs/opacity.gif" width="680" alt="在深色桌面上调节背景和文字的不透明度，查看书页底色、字迹与桌面的叠加效果。">
</p>

## 点一下上标，就地读注释

“檐溜”怎么读？点字旁的上标，读音和释义就在段落边展开。看完点回正文，接着往下读。

<p align="center">
  <img src="docs/inline-note.gif" width="580" alt="点击 EPUB 正文中的上标，在原段旁读到注释，再点正文收起弹窗。">
</p>

## 前文和后文，分开找

**向前搜索**　读到《旧车票》，想起前一章那盆薄荷。按 `Ctrl+F` 搜「薄荷」，结果直接列出章名和摘录。点一下回看，按 `Alt+←` 回到刚才那一段。

<p align="center">
  <img src="docs/search-earlier.gif" width="580" alt="向前搜索显示读过的段落和摘录，点一下结果回看，再返回搜索前的位置。">
</p>

**向后搜索**　搜「车票」时，后文先藏着。第一次点结果，章名和命中句子的前后文会在列表里展开。再点同一条，才翻到书里。

<p align="center">
  <img src="docs/search-demo.gif" width="580" alt="向后搜索时先看到隐藏的结果。第一次点击展开真实摘录，第二次点击同一条才跳到原文。">
</p>

---

[使用指南](docs/guide.md) · [从源码构建](docs/guide.md#从源码构建) · [版本记录](https://github.com/LeFeuFollet/FloatLeaf/releases) · [反馈问题](https://github.com/LeFeuFollet/FloatLeaf/issues)

源码采用 [MIT 许可证](LICENSE)。[内置字体与许可](assets/fonts/README.md)
