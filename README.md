# PinchDrop MR · 捏合投放

在 PICO 4 Ultra 的彩色透视中，对准照片捏合，雪街会从卡片展开。松开手指，再次捏合，雪街收回并恢复照片。这个版本使用预先处理的固定雪街，侧后方包含 AI 扩展画面。

**Powered by XGRIDS**

## 打开项目

1. 准备 Unity 2022.3.62f3c1 和 Android Build Support（含 SDK、NDK、OpenJDK）。
2. 首次打开工程前，按下表从各自官方渠道取得两个 SDK，解压为嵌入包。确认对应目录下直接包含 `package.json`。仓库只保留依赖记录，SDK 需另行取得。
3. 在 Unity Hub 添加工程根目录，等待导入完成。切换到 Android 平台，打开 `Assets/Scenes/PinchDropMR.unity`。PICO SDK 会自动生成两个调试预制体。
4. 在设备端启用手势追踪，按本地环境设置 PICO 应用信息与 Android 签名。使用头显检查照片展开、松手再捏收回和再次展开。

| 依赖 | 版本 | 本地目录 |
| --- | --- | --- |
| PICO Integration SDK | 3.4.0 | `Packages/com.unity.xr.picoxr/` |
| XGRIDS LCC SDK | 2.3.0 | `Packages/com.xgrids.lccsdk/` |

## 场景与构建

- `Assets/Scripts/PhotoToSnow.cs` 控制卡片交互和转场，`ScenePinchGate.cs` 处理捏合触发与松手复位。
- `SnowScene.cs` 和 `StreetSplatRenderer.cs` 加载并渲染街景。近景数据为 `Assets/StreamingAssets/StreetSeamNear.lccpack`，远景网格和纹理位于 `Assets/SnowStreet/Spatial/Distance/`。
- `Assets/Scenes/PICO_TestScene.unity` 是构建脚本的输入模板，`MainScene.unity` 用于桌面加载测试。只有 `PinchDropMR.unity` 在构建设置中启用。
- `Tools/` 提供部分离线烘焙脚本。查看已烘焙场景无需重新生成素材，重新烘焙还需要独立输入数据和工具环境。

**重新导出前请备份场景。** `ImmersiveSnowBuild.Export` 会从模板重新生成并保存主场景。要保留 Spatial Transition 版本的近景与远景组合，请先设置环境变量 `PINCHDROP_SPATIAL_ARCHIVE=StreetSeamNear.lccpack`，并将 `PINCHDROP_GRADLE` 指向单独的 Gradle 输出目录。未指定近景归档时脚本默认选用旧版数据。

工程基础包名为 `com.pinchdrop.mr.snow`。验收 APK 另加了 `.spatialtransition` 后缀。此处只提供 Unity 工程及相关素材，外部 Gradle 打包环境、签名材料、APK 和设备录屏均未收录。
