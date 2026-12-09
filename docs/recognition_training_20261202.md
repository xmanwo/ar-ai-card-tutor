# 暗光与重叠手牌训练、角标重复计数修正

## 手动操作入口

项目根目录中双击：

1. `show_training_status.bat`：每 5 秒检查进度，状态改变时显示已完成轮数、验证指标及保存位置。
   关闭这个查看窗口不会中断训练。
2. `evaluate_training.bat`：本轮训练结束后，对比稳定旧模型和刚训练完成的新模型。
   窗口显示中文指标，报告及 `结果摘要.txt` 保存在其打印的 `output/comparison_...` 目录。
   不会调用大模型 API，也不会自动切换识别服务的权重。
3. `train_next.bat`：开始新的独立训练，默认 12 轮。模型、运行目录和日志都使用时间戳，
   不覆盖本轮或旧模型。有训练在进行时会拒绝重复启动。启动后保留这个训练窗口。
   需要改变轮数时，在终端运行 `train_next.bat --epochs 20`。

`train_next.bat` 使用现有 `data/uno_hand_lowlight_v2` 数据集；向其他文件夹随意放入
图片不会自动加入训练。增加真实拍摄图时，需补齐角标标注并分配训练/验证分组。
对同一批数据重复训练不保证继续提升准确率。

## 角标与实际牌数

模型检测的是牌角符号。一张完整牌的左上、右下角都被检测到是合理结果；
把它们计为两张牌属于角标归属问题，不应靠禁止检测第二个角标解决。

`corner_pairing.py` 使用图片里的彩色牌面和白色外边框寻找旋转后的牌面范围，
核对同名角标是否位于同一牌面的相对角。边界不完整时，非对称符号还可以
通过相反方向的局部外观支持配对。两张牌名字相同本身不构成合并依据。
每个角标只能参加一次配对，保留的角标也不能继续吞掉第三个角标。

`UNO_VISUAL_PAIRING=0` 可退回原几何配对，供问题复现。默认开启新的图像核验。
`/health` 和 `/config` 的 `visual_pairing` 表示服务进程实际加载的设置。
更改 Python 代码或模型后需要重启电脑服务，Unity 不需要为这次服务修改重新打包。

## 数据来源和处理

- 已有 `uno_hand_v1` 的训练、验证、测试分组原样保留。
- 新增真实数据来自 [Stormynova/Uno_Card_detection 的 UNO-DATASET--2](https://github.com/Stormynova/Uno_Card_detection/tree/538bc836fbd56693f3d73e2a7f17c9a85df07734/UNO-DATASET--2)。
  固定提交，下载时校验 Git blob 和 SHA-256。来源 YAML 声明 CC BY 4.0。
- 可用新增样本：139 张，其中暗室 32 张、复杂背景 36 张、普通背景 44 张、倾斜 27 张。
  原标注为 640×640 拉伸图中的像素 xyxy，而且每图只标了一个角标。
  转换为对应角标裁剪图的 YOLO 坐标，不把未标注的其他角标当成背景训练。
  破损标注、尺寸异常图和近重复场景被剔除。
- 另下载检查了 `UNO Dataset`，其 14 个类别没有颜色，不能直接混入现有 54 类，未用于训练。
- 新生成 1,200 张训练用扇形手牌图；其中三分之二加入暗光、空间阴影、传感噪声等增强。
  牌面使用项目中已有的 CC0 贴图。已有真实训练图也增加暗光变体。
- 验证和测试使用不同生成种子；真实图的全部变体保持在原分组。
  用户手机照片和 Quest 图片没有参与训练。

数据清单：`data/uno_hand_lowlight_v2/manifest.json`。
下载清单：`data/upstream_uno_extra/download_manifest.json`。
最终数量：训练 4,990 张、验证 451 张、测试 650 张。

这些新增真实数据主要是单牌角标，并非新的真实扇形多牌数据集；
重叠手牌部分主要通过带可见性检查的合成图增强。

## 训练和评估

从现有 `best_hand_candidate_20261121.pt` 微调，保存为独立文件
`best_hand_lowlight_20261202.pt`。最多 12 轮，640 输入，batch 12，AdamW，
学习率 0.0001；原权重不覆盖。

```powershell
& .\yolo\uno-recognition-2026-11-20\.venv\Scripts\python.exe tools\prepare_uno_lowlight.py
& .\yolo\uno-recognition-2026-11-20\.venv\Scripts\python.exe tools\train_uno_hand.py --epochs 12 --batch 12 --data data/uno_hand_lowlight_v2/data.yaml --initial yolo/uno-recognition-2026-11-20/models/best_hand_candidate_20261121.pt --name uno_hand_lowlight_v2_20261202 --candidate yolo/uno-recognition-2026-11-20/models/best_hand_lowlight_20261202.pt --status .debug/training_v2/status.json --lr 0.0001
& .\yolo\uno-recognition-2026-11-20\.venv\Scripts\python.exe tools\evaluate_uno_lowlight.py
& .\yolo\uno-recognition-2026-11-20\.venv\Scripts\python.exe tools\check_corner_ownership.py
```

训练状态在 `.debug/training_v2/status.json`，对比结果在
`output/lowlight_training_20261202/comparison.json`。
模型检查点仅按验证集选择；测试集只用于最终对比。

更换默认模型的预设试用条件：暗光角标 mAP50 提升；正常光及合成扇形角标
mAP50 回退不超过 0.02；已有 8 张牌手机照片的匹配数不下降、额外误检不增加。
不通过则保留当前默认模型。

合成扇形和暗光变体是可控压力测试，不能等同于真实 Quest 准确率。
原预训练权重的历史训练数据不完全清楚，公开测试图上的分数也有局限。
最终还需用头显实测暗光、牌面倾斜、同名牌及手部遮挡。
