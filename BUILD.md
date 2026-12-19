# Windows 编译与验证

需要 64 位 Windows、.NET Framework 4.8（含 WPF 与 C# 编译器）、Visual Studio 2022 的 C++ 桌面组件和 Windows SDK。运行程序依赖 Windows Media Foundation。使用 x64 Native Tools Command Prompt 开始，或让脚本尝试标准 Community 安装目录。

    build.cmd

生成 bin\Cinema.exe、bin\CinemaCLI.exe 和 bin\CinemaCore.dll。构建原生库使用 /MT。找不到 C++ 编译器但 bin 里已有 CinemaCore.dll 时，脚本会跳过原生库，只用系统自带的 csc 编译界面。注意 Windows 自带 csc 只支持 C# 5，不要使用字符串插值、?. 等新语法。只改 C#、XAML 和 Lua 模板时可以执行 build.cmd ui。不要把单独一个 EXE 作为完整工具发布。

从源码根目录使用 PowerShell 验证 CLI：

    .\bin\CinemaCLI.exe check .\example.json
    .\bin\CinemaCLI.exe export .\example.json .\ExampleOutput

运行不弹窗的桌面与引擎自测。测试会使用内置示例，检查打点、范围过滤、2 秒试转、分屏对比、逐帧步进、取消、容量和字幕校验。可选参数为尚不存在的 PNG 路径，可保存界面验证图。

    .\tests\smoke.cmd

若 PATH 中有 LuaJIT，可在 PowerShell 用以下命令执行播放器模拟。仅对自己刚生成的脚本运行。

    $source = @('tests\mock.lua', 'ExampleOutput\Player.lua', 'tests\verify.lua') | ForEach-Object { [IO.File]::ReadAllText((Resolve-Path $_).Path) }
    [IO.File]::WriteAllText((Join-Path $PWD 'ExampleTest.lua'), ($source -join [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    luajit .\ExampleTest.lua

模拟验证帧解码终态、预热期间合并、播放中断、自然结束、重复播放和销毁。模拟不替代千星内实测。

## 目录说明

- src/reader.cpp 使用系统媒体框架解码，按时间戳选帧，输出 704 × 396 BGR。
- 拟合分辨率：reader.cpp 的 movieReadSized 按指定尺寸输出，shapes.cpp 的 deltaSized 在该尺寸上拟合，形状坐标仍按 704 宽的网格存储（k = 宽度 / 704），所以压缩格式和播放器不变；宽度 704 时走原来的代码路径，输出逐字节一致。
- src/writer.cpp 使用系统媒体框架把 1280 × 720 画面编码成 H.264 MP4，供预览视频使用。和 reader.cpp、shapes.cpp 一起编进 CinemaCore.dll。
- src/shapes.cpp 提供六种基础形状、拟合、参考图元筛选、透明区域约束与本机预览。
- src/Engine.cs 管理 JSON、分组、块运动搜索、拟合调度和程序生成的示例。
- src/Pack.cs 使用自适应调色板、参数量化、帧级 rANS、Base92 文本和脚本字节预算。
- src/Tracks.cs 读取 SRT 与标准 MIDI，src/AudioFit.cs 做旋律拟合和鼓点。src/Cuts.cs 检测画面突变点。src/Metrics.cs 计算 SSIM、PSNR。src/Music.cs 和 src/music.lua.in 生成独立音乐脚本，src/Still.cs 和 src/image.lua.in 生成单张图片脚本，src/ImageFile.cs 给命令行读取图片。src/DesktopModes.cs 是模式切换、音乐界面、保存图片和联合导出。assets/app.ico 是程序图标（16–256 像素，由 assets/make_icon.py 生成），编译时用 /win32icon 嵌入两个 exe，窗口和任务栏沿用。src/Queue.cs 是批量队列窗口，src/Preview.cs 生成预览视频。src/player.lua.in 是自包含播放器模板。导出时嵌入编码帧表。
- src/Export.cs 生成 AI 文档与清单，提供命令行入口。src/Desktop.cs 和 src/Main.xaml 是 WPF 界面。
- 交付程序目录应包含两个 EXE、原生 DLL、audio_library.json、使用说明.txt、AI_TOOL.md、BENCHMARK.md、example.json。可附自己生成的示例目录。发布前请核对权限与许可。
## 对比自己的素材

把 tests/Benchmark.cs 与要测试的版本放在同一项目目录。先编译工具，再运行以下 PowerShell 命令。把 clip.json 改成已有的不透明视频项目。若比较多个版本，使用相同项目参数和素材，并用各自的 CLI 和原生库分别编译测试程序。

    $f = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
    & "$f\csc.exe" /nologo /codepage:65001 /optimize+ /platform:x64 /r:bin\CinemaCLI.exe /out:bin\Benchmark.exe tests\Benchmark.cs
    .\bin\Benchmark.exe clip.json

测试会在内存中转换和比较画面，无需创建导出目录。单帧或纯色素材可能没有可用的时间或边缘样本，此时对应误差的零值不具备比较意义。

## 打包发布

1. 运行 build.cmd，确认 bin 里有 Cinema.exe、CinemaCLI.exe、CinemaCore.dll、audio_library.json、使用说明.txt、AI_TOOL.md、BENCHMARK.md、example.json。
2. 运行 tests\smoke.cmd，通过后删掉 bin 里测试产生的文件（如 smoke 预览视频、截图）。
3. 把 bin 文件夹改名为「千星映像-v1.0」，右键压缩成 zip。
4. 在 GitHub 仓库页面点 Releases → Draft a new release，标签填 v1.0，把 zip 拖进附件区后发布。
