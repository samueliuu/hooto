# hooto 品牌素材

| | 红脸 · 听写 | 黑脸 · 待机 |
|---|---|---|
| 静态 | ![红脸](hooto-128.png) | ![黑脸](hooto-standby-128.png) |
| 动画 | ![红脸动画](hooto-animated-64.webp) | ![黑脸动画](hooto-standby-animated-64.webp) |
| 网页矢量图 | [静态 SVG](hooto.svg) · [动画 SVG](hooto-animated.svg) · [无光晕动画 SVG](hooto-animated-no-glow.svg) | [静态 SVG](hooto-standby.svg) · [动画 SVG](hooto-standby-animated.svg) |
| 透明 PNG | [2048](hooto.png) · [512](hooto-512.png) · [256](hooto-256.png) · [128](hooto-128.png) · [64](hooto-64.png) · [32](hooto-32.png) | [2048](hooto-standby.png) · [512](hooto-standby-512.png) · [256](hooto-standby-256.png) · [128](hooto-standby-128.png) · [64](hooto-standby-64.png) · [32](hooto-standby-32.png) |
| 透明动画 WebP | [1024](hooto-animated-1024.webp) · [256](hooto-animated-256.webp) · [64](hooto-animated-64.webp) | [1024](hooto-standby-animated-1024.webp) · [256](hooto-standby-animated-256.webp) · [64](hooto-standby-animated-64.webp) |

网站优先使用 SVG，按正方形画布等比缩放。需要固定像素时，选择不小于目标尺寸的 PNG 或 WebP。深色背景展示黑脸时，建议在图标后面留一块浅色底。

官网统一使用[无光晕动画 SVG](hooto-animated-no-glow.svg)：保留红脸的呼吸、视线移动和眨眼，只去掉外圈光晕。APP 界面和小尺寸品牌图标继续使用带光晕的动画 SVG。

静态红脸取自[桌面动画](../../src/hooto/Tray/Face.cs)第 3.84 秒，去掉光晕。独立使用、与 hooto 字标组合及 [Windows 图标](../../src/hooto/Tray/hooto.ico)均向右看。静态黑脸取自第 0.8 秒，平视。两张脸睁眼时都用竖椭圆，眼睛高度约为宽度的 1.3 倍。动画保留视线移动和眨眼，红脸另有呼吸，默认动画带光晕。完整循环为 38.4 秒。

网页可按访客的减少动态效果偏好切换到静态图。

```html
<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="hooto.svg">
  <img src="hooto-animated.svg" width="96" height="96" alt="hooto">
</picture>
```

官网页面使用 `hooto-animated-no-glow.svg`，静态回退保持不变。
