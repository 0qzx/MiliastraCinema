# Miliastra Cinema • AI 协作接口 v1

用途一是帮助创作者把某个片段接入游戏。先看该次导出的 AI/manifest.json 和 AI/README_AI.md。用途二是在本机用 CLI 自动转换视频。工具没有网络 API，不需要密钥。

## 用现有片段接入技能

可复制给 AI 的任务：

> 阅读随附接口清单。先告诉我哪些是服务端节点，哪些是客户端脚本。按我当前工程接入技能释放、关键帧演出、打断和自然结束。列出信号精确名称、方向、类型、顺序和目标实体。请保留现有技能判定、冷却和 UI 层级。先检查冲突和未提供的信息，给我一份最小改动与验收清单。

- manifest.schema 为 miliastra-cinema/1。events 中 at 从截取后第 0 秒计算，id 为正整数。signals[].args 按出现顺序传递，int 是整数、float 是浮点数。没有参数时不要传占位值。模板索引只是生成配置，先与工程核对。
- 一个片段对应一份独立脚本。服务端触发时无需编辑 Player.lua。服务器发往客户端的目标玩家是「发送客户端脚本信号」自带端口。客户端收到的自定义参数为空。触发模块空闲时隐藏，不应通过关闭挂载容器来待机。
- 同一脚本内扩展可以查找注释 CINEMA_EXTENSION，在其下定义局部回调，绑定到工程已有的输入事件。playClip() 接受时返回 true，播放中或未启动时返回 false。stopClip() 清除预热待播或中止当前演出，实际中止才返回 true。不要在脚本顶层调用它们。其他脚本不能直接访问这两个局部函数。请根据项目真实接口注册和释放监听，不要凭空假设另一个脚本能调用客户端信号。
- 若必须编辑大脚本，定位最后一个独占行 frames={ 之前的代码。只修改小段逻辑；用本地文本工具保留后缀的每一个字节。不要把帧数据交给模型。每次重新生成会产生全新脚本，手写改动需保留补丁。
- 多个片段应使用不同 name，分别挂载。通用音乐与独立结算信号没有片段标识。帧事件是表现提示，不能作为服务端判定技能生效的唯一来源。测试重复触发、加载前发信号、关闭界面、掉线和技能打断。

## 清单补充

接口版本仍为 miliastra-cinema/1。请忽略未知的可选字段，旧输出可能不包含以下字段。

- toolVersion、framing、reuse、shapeLimit 记录工具版本、构图、复用开关和设定上限。peakShapes 和 meanShapes 是压缩后图元数的峰值与时间轴均值，覆盖所有帧。exactCopies 表示整帧引用数，predictedFrames 表示部分图元复用预测帧数。两者都保留时间轴位置。scriptBytes 仅统计完整 Lua 文件的 UTF-8 字节数。
- trigger.firstFrame 为 pre-rendered 时，就绪前已在屏幕外准备首帧。首次预热或中断后的重置期间，播放请求合并为一次。就绪每次初始化只发送一次。完成事件后可以直接发送新的播放请求，无需等待第二次就绪。
- 时间点取自当前项目，按相对起始时间排序。时间点编号可重复使用。自然结束会先补发到期事件，再发送完成。循环模式每轮重新触发，不发完成。取消不会发送完成。
- 试转不产生接口文件。工具里的复制按钮仅指向当前项目上一次成功正式导出的接口。如修改了信号、事件或时间范围，先重新导出。
- 新增的可选字段：sourceFps（原片帧率）和 updatesPerSecond（平均每秒图元更新量，可用来判断性能风险，手机建议不超过约 8000）；music（classic 或 fit）和 drumHits（鼓点次数）；keyMode（非黑底抠像时的方式）；area（播放区域）。events 里的 label 是事件名称，信号里仍然只传编号。
- 开启鼓点时会多一个客户端 → 服务器信号「音乐鼓点」（音效1:int、音效2:int、音量:int）。服务端用两个「玩家播放单次2D音效」节点播放，音效2 为 0 时跳过，见 README_AI.md 的音乐一节。

## 用 CLI 生成片段

在解压后的目录打开 PowerShell。路径含空格请加引号。

    .\CinemaCLI.exe probe "D:\Media\clip.mp4"
    .\CinemaCLI.exe check .\example.json
    .\CinemaCLI.exe export .\example.json .\Build01
    .\CinemaCLI.exe cuts .\example.json
    .\CinemaCLI.exe music .\music.json .\Music01
    .\CinemaCLI.exe image .\image.json .\Image01
    .\CinemaCLI.exe batch .\queue.json .\Batch01
    .\CinemaCLI.exe preview .\example.json .\preview.mp4 compare
    .\CinemaCLI.exe schema

probe 返回时长、尺寸和帧率。check 验证项目与可选轨道并尝试读取首帧，不执行全量转换，同时给出每帧 KB、预计每帧图元数和每秒图元更新量。cuts 分析原片，给出画面突变点（镜头切换）候选，按片段内秒数。music 读音乐项目（name、midi、voice auto/fit/classic、mode auto/trigger/loop、drums、container），导出只放音乐的 Music.lua。image 读图片项目（input 图片路径、name、mode show/signal、cap、width、framing、key auto/none/alpha/black/green/white/color、threshold、keyColor、keyTolerance、searchStrength、areaX/areaY/areaScale、container、image），把一张图拟合成 Image.lua；PNG 透明通道在 key 为 auto 时自动用作透明背景。batch 读取项目数组，按顺序导出到新目录的子目录，并写 queue.json；有失败项时退出码为 3。preview 转换后写 1280×720 预览视频，加 compare 为左右对比版。schema 输出项目文件的 JSON Schema。任何命令加 --progress json，进度按行输出 JSON。export 的目标目录必须不存在。成功时退出码为 0，标准输出是 UTF-8 JSON，进度与错误发往标准错误。失败请根据退出码和错误信息修正输入，不要删除已有成品。输出仅含 Player.lua、AI/manifest.json 和 AI/README_AI.md。

## 项目字段

以 example.json 为准。input 为必填，支持相对项目 JSON 所在目录的本地路径，或内置 @demo。使用 UTF-8 JSON，字段名大小写与示例一致。未识别的顶层字段会报错。命令行没有隐式联网、存档编辑或上传步骤。

| 字段 | 约束或取值 |
|---|---|
| schema | 整数 1 |
| name | 1–16 个中文、英文字母、数字或下划线，作为信号前缀 |
| mode | cinema 独立，trigger 触发，loop 循环 |
| start / end | 原片秒数，左闭右开，结束 0 到片尾 |
| fps / cap / budgetMB | 整数 1–30，整数 16–8000，0.1–20 十进制 MB。cap 超过 2000 时手机可能明显卡顿 |
| width | 拟合分辨率宽度（16:9）：512、704、960、1280、1920，默认 704。越大越细、越慢；Lua 大小只由 budgetMB 决定，播放器不变。manifest 里非默认时有 fitWidth |
| quality / framing | quick、balanced、fine 之一，默认 fine（桌面工具固定用 fine）；fit 或 crop |
| searchStrength | 整数 1–2000，每个新增图元的基础候选数。0 或省略跟随 quality 的 14 / 38 / 82（默认 fine 即 82）。fine 还会对非抠像画面额外优化。check 和 manifest.json 返回实际强度 |
| reuse | 布尔值，连续相同帧及组内参考帧复用，对其他画面尝试图元预测 |
| blackKey | -1 关闭，0–200 抠黑，仅 trigger / loop |
| container / image / text / cursor | 正整数模板索引，不能相同 |
| events | 数组，每条含 at 秒、id 正整数、可选 label（最多 16 字），最多 256 条 |
| signals | 开启服务端回传。关闭时清空 events 和 midi，仍可接收播放与停止 |
| danmaku | 布尔值，默认 false，仅 cinema。开启后导出异步弹幕，manifest.danmaku 为 true，signals 里多出 6 个弹幕信号（字符串列表协议 string-list-v1）；关闭或省略时导出的 Player.lua 不含弹幕代码 |
| srt / midi | 字符串路径或空字符串，按片段 0 秒对齐 |
| music | auto（默认，有切片库时多音色拟合，否则经典单音色）、classic、fit（没有切片库时报错） |
| drums | 默认 false。true 时 MIDI 第 10 通道转成「音乐鼓点」信号 |
| keyMode / keyColor / keyTolerance | 抠像方式 black、green、white、color；背景色整数 0xRRGGBB；容差 1–200，默认 28。非 black 时需要 blackKey ≥ 0，建议 6 |
| areaX / areaY / areaScale | 播放区域：中心偏移 ±640、±360（按 1280×720 画布，向右、向上为正），缩放 0.2–1。仅 trigger / loop |
| lead | 0–1.5 秒，非 cinema 固定 0 |

高级用法示例：把 example.json 复制到视频旁，input 改为文件名，name 改为技能名，按画面实际打点更改 events。如果背景不是纯黑，将 blackKey 设为 -1。执行 check 后再 export，用新生成的清单核对关卡。

## 1.3 视频质量

JSON 按实际参数保存。保持 reuse=true，按 searchStrength / denseFlow / residualFit / localRepair 顺序配置。快速为 38 / false / false / false，标准为 82 / false / false / false，精细为 240 / true / true / false，极致为 1200 / true / true / true。旧项目缺省三个开关均为 false。


### 1.4 异步弹幕

开启异步弹幕后，导出自由拼音输入面板及新版字符串列表协议。旧整数弹幕节点图不兼容：更改弹幕码成员类型，添加自身弹幕存档信号，上传时整体替换列表。详细接线由每次导出的 AI/README_AI.md 提供。受内置词库限制，不是系统键盘的无限制自由输入；客户端过滤不等于服务端审核。


### 1.4.1 弹幕获取

播放器按每秒视频 4 条估算目标。达到目标、连续 3 个成功批次没有新增弹幕或本轮已请求 20 批时停止。重播保留已去重的缓存，未达到目标时继续抽取。随机抽取可能重复，无法保证读到全部历史弹幕。
