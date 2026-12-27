# 品牌资源边界

当前只使用文字和五根自绘电平条。主窗口与设置窗口从 WPF 资源键 Logo 读取 DrawingImage。源文件 mark.xaml 通过项目的 Page 链接编译。应用程序图标由同一组矢量轮廓渲染到 16 至 256 像素的 PNG 帧，再封装为 lilier.ico。

授权确认后，可在不改动业务代码的前提下替换这个资源字典，保留同名 DrawingImage 键。重建图标使用 tests/WindowProbe 的 --icon 选项，再复核图标来源、散列与 ASSET_LICENSE.md。不要将未经许可的立绘、字体或人物带入构建目录。
