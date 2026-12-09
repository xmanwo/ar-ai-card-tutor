# Live 分支与非 Unity 依赖交付

本次包含本地最新 Live、二维识别框、暗光训练模型、服务端和 UI 修改。
保留手动 Scan/Confirm 与 Live 两套独立状态，不自动判定回合。

- 已确认手牌不会因为瞬时错误改面。合法单牌连续两轮完整扫描消失，才移入弃牌。
- 新增牌先积累五次同面观察，再连续三轮完整扫描确认。近距离同名角标可对应相邻两牌；
  远距离同名角标之间有其他牌时仍允许两张。疑似同一牌面双角标的新增暂缓。
- 绿框内识别手牌；同一帧绿框外识别桌顶，紫框标注，五次一致才更新。
- 同类 +2/+4 叠加遵守 RuleSet 开关。摸牌数量为条件建议，不代表已判断轮到谁。
  静态同名顶牌不能证明又叠了一张，使用“确认同牌叠加”；已处理罚牌可点“罚牌已结算”。
- Wild 顶牌仍需指定颜色：停止 Live，Scan Discard 选色并 Confirm，再开启 Live。

## GitHub 克隆

最新默认启动入口为 `run_trained_hand_test.bat`，模型为
`yolo/uno-recognition-2026-11-20/models/best_hand_lowlight_20261202.pt`。
新权重随 Git 普通二进制文件上传，无需 Git LFS。
`requirements-lock-windows.txt` 记录当前电脑的 Python 包版本（Python 3.12、CUDA 12.8 的 PyTorch）。
Python/CUDA 二进制环境和训练图片不提交 GitHub；它们在本地依赖包中。
在另一台电脑从 Git 克隆后，安装 Python 3.12，先运行原 `setup_windows.bat`；
如需复现本机版本，在生成的虚拟环境中执行
`python -m pip install -r requirements-lock-windows.txt`。锁定清单位于识别服务目录。

## 本地离线包

`dist/uno-live-dependencies-20261203.zip` 不含 Unity 项目、Unity Editor、APK、
API Key 或个人截图；包含服务源码、BAT、全部四份现有模型、Python 与已安装包、
现有准备好的训练数据、依赖版本清单及来源说明。

1. 解压到独立目录（约需 10 GB 空间），不要直接在 ZIP 内运行。
2. 双击 `setup_local_runtime.bat`，它只使用包内 Python 创建本地虚拟环境，并重定位数据 YAML。
   移动解压目录后重新运行一次。
3. 双击 `run_trained_hand_test.bat`，在窗口输入自己的 DeepSeek Key；只在内存保留。
4. 连接 Quest，允许 USB 调试，运行 `connect_quest_usb.bat`。
   此包不包含 Android SDK；已有 Unity 的 SDK 可用，也可用 `ADB_EXE` 指定自己的 adb.exe。
5. Unity 最新代码需自行 Build And Run；服务端修改需要重启上述 BAT。

包面向 Windows x64；GPU 模式需要兼容的 NVIDIA 显卡和驱动。
`MANIFEST.json` 包含每个打包文件的 SHA-256、来源提交和版本。
准备好的数据可供后续训练；重新生成牌面合成数据仍需 GitHub Unity 项目里的 UNO 贴图。
部分旧评估脚本依赖本机 `.debug` 中的照片，未把这些私人测试图片带入包内。

## 验证状态

按用户要求停止追加检查。本次交付保留全部最新修改，最后补充改动尚未完成验证；
不表示已经完成 Quest 真机验收。打包、提交和上传不启动模型训练、Unity 测试或付费 API。
