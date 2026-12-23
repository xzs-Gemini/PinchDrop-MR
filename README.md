# PinchDrop MR · 捏合投放

在走廊里抬起手，捏一下悬浮的照片。雪地先从照片边缘铺开，接着，路灯、停着的车和路旁的树占满视野。向左转头，树旁还有一条通往远处的小路。松开手指再捏一次，走廊从视野边缘重新出现，雪街收回到面前的卡片里。

**PinchDrop MR** 是一个运行在 **PICO 4 Ultra** 上的混合现实原型。它把一张雪街照片做成了可以原地环顾的空间场景。整个体验用裸手完成，无需手柄。

| 透视模式下的卡片原图 | 展开后使用的正面扩展纹理 |
| :---: | :---: |
| ![雪街卡片原图，路灯照亮雪地，车辆停在右侧](Assets/SnowStreet/SnowStreet.jpg) | ![扩展后的雪街纹理，左侧出现近处的树干，右侧增加了沿街车辆](Assets/SnowStreet/Spatial/StreetColour.png) |

上图展示工程素材。头显里还能看到双眼视差、转头后的侧景，以及卡片与现实环境之间的动态过渡。

[体验步骤](#体验步骤) · [场景制作](#场景制作) · [交互实现](#交互实现) · [运行工程](#运行工程) · [验证与排错](#验证与排错)

## 体验步骤

| 操作 | 头显中的反馈 |
| --- | --- |
| ① 戴好头显，抬起手，分开拇指和食指 | 彩色透视保留周围环境，雪街照片悬浮在前方约 49 厘米处，略低于视线。 |
| ② 用任意一只手指向照片，或把食指靠近卡片，再捏合拇指和食指 | 照片逐渐淡出，雪街从卡片中心向四周展开。捏合生效后就可以松手。 |
| ③ 原地转头，看看路边和身后 | 街景停留在空间中。可以先看正面的路灯和车，再转向左侧的树干、建筑和小路。低头时，脚边仍保留部分真实环境。 |
| ④ 展开完成后，张开手指再捏一次 | 这次无需对准任何物体。即使已经转向侧面，照片也会出现在当前朝向的前方，街景向它收拢。 |
| ⑤ 松手，重新对准卡片捏合 | 可以再次进入雪街，无需重启应用。 |

**收回场景和退出应用是两个操作。** 第二次捏合会回到照片。演示末尾长握拳后出现的是 PICO 系统菜单，退出应用由系统处理。

## 场景制作

原始输入只有一张现场照片。照片提供了路面、车辆和灯光的正面细节，镜头外的建筑、树木和道路由 AI 扩图与补充几何延展。侧后方包含推测生成的内容，不能当作现场的全景记录。

### 从一张照片到可以转头观察的雪街

1. **保留正面细节。** 离线使用 ML-SHARP 估计单张图像的三维高斯表示，再利用深度信息构建 [正面网格](Assets/SnowStreet/Spatial/Front.snowmesh)。把原有颜色投到网格上，保留雪地、车身和灯光纹理。
2. **补齐侧面视野。** 将扩展视图与正面场景对齐，用 [覆盖遮罩](Assets/SnowStreet/Spatial/SectorSeamCoverage.png) 控制交界处的显示范围。观察左侧近树时，树干轮廓与后方建筑之间的相对运动尤其明显。
3. **把渲染预算留给近处。** 近树、车缘等轮廓在视点移动时容易露出接缝，保留这些区域的三维高斯。远处街景预先烘焙为带深度的纹理网格，减少头显逐帧处理的高斯数量。
4. **让虚拟路面贴合真实地面。** 检测到有效的地面追踪时，程序把拟合出的路面法线对齐到竖直方向，按固定比例放置街道。坐下时观察高度会变化，车和楼的尺寸保持不变。缺少地面追踪时，程序退回按眼睛高度定位的预览模式。

| 当前主场景用到的数据 | 在画面中的作用 |
| --- | --- |
| [StreetSeamNear.lccpack](Assets/StreamingAssets/StreetSeamNear.lccpack) | 从 639,621 个高斯中保留 156,105 个，覆盖近景和关键交界区域。 |
| [Spatial/Distance](Assets/SnowStreet/Spatial/Distance/) | 其余 483,516 个高斯用于离线生成六组远景网格和贴图。 |
| [Spatial](Assets/SnowStreet/Spatial/) | 包含正面深度表面、侧景几何、道路纹理、材质与遮罩。 |

[StreetSplatRenderer.cs](Assets/Scripts/StreetSplatRenderer.cs) 根据左右眼投影估算两眼合起来能看到的范围，并为头部移动留出余量。它先筛掉视野外的高斯，再让双眼共享一份深度排序结果。视角变化很小时可以复用上一次的排序。

**体验范围**　适合原地转头、小幅侧身观察。大幅走动可能暴露遮挡背后的空洞、拉伸或接缝。当前版本只加载随应用打包的雪街，尚未实现从相册选图或在头显上实时生成新场景。仅替换 `SnowStreet.jpg` 会改变卡片，展开后仍会看到原来的雪街。

## 交互实现

[PhotoToSnow.cs](Assets/Scripts/PhotoToSnow.cs) 管理从照片到街景再回到照片的五个状态。

```text
Card  ── 对准照片捏合 ──►  Loading  ── 资源就绪 ──►  Revealing
  ▲                                                   │
  │                                                 展开完成
  │                                                   ▼
  └────── 照片恢复 ──────  Closing  ◄── 再次捏合 ────  Open
```

### 为什么第一次要对准照片，第二次可以在空中捏合？

在照片状态，手部射线要指向卡片，或者食指要靠近卡片。仅仅把手指向照片不会触发转场。进入雪街后，照片已经隐藏，此时任一只手做出一次新的捏合即可收回。收回时只重新定位卡片，整条街道仍然保持原来的朝向。

[ScenePinchGate.cs](Assets/Scripts/ScenePinchGate.cs) 为两只手分别记录张开和捏合状态。持续捏住、另一只手保持捏合，或手离开追踪范围后以捏合姿势重新出现，都不会自动触发下一次操作。

<details>
<summary>查看手势门槛与转场参数</summary>

| 参数 | 当前实现 |
| --- | --- |
| 张开 | 指尖间距至少 36 mm，持续至少 35 ms，允许下一次捏合。 |
| 捏合 | 指尖间距不超过 24 mm，或 SDK 已判断为捏合且间距不超过 32 mm。持续至少 9 ms 才触发。 |
| 追踪中断 | 无有效输入或相邻采样间隔超过 180 ms 时清空状态，需要重新张开手指。 |
| 展开与收回 | 动画设定分别为 2.8 秒和 2.1 秒。首次解包与等待资源就绪的时间另计。 |

指尖间距会按有效的手部比例归一化。关节位置不可用时，使用 PICO SDK 提供的食指捏合状态。两个门槛之间保留缓冲区，减少手指在边界附近抖动带来的重复触发。

</details>

### 如何从真实房间过渡到虚拟街道？

[RoomVisibility.shader](Assets/Shaders/RoomVisibility.shader) 分别计算每只眼睛的视线与卡片中心方向的夹角。随着显示范围扩大，街景先出现在照片附近，再覆盖周边视野。[PhotoDissolve.shader](Assets/Shaders/PhotoDissolve.shader) 同步淡出卡片。收回时反向播放，真实环境从四周逐渐显露。地面追踪有效时，脚边约 0.45 米以内保留透视，从这里到约 1.25 米处逐渐过渡为雪地。

## 运行工程

### 1. 准备环境

| 项目 | 本工程使用的配置 |
| --- | --- |
| 设备 | PICO 4 Ultra，开启手势追踪与彩色透视 |
| 编辑器 | Unity 2022.3.62f3c1，Built-in Render Pipeline |
| Android 工具 | Unity Android Build Support、SDK、NDK、OpenJDK |
| Android 构建 | ARM64、IL2CPP、最低 API 29、Vulkan |
| XR 渲染 | PICO XR Loader、Multiview、保留帧缓冲 Alpha |

```bash
git clone https://github.com/xzs-Gemini/PinchDrop-MR.git
cd PinchDrop-MR
```

**首次用 Unity 打开前，先补齐两个嵌入式 SDK。** 从各厂商官方渠道取得对应版本，解压后检查下表中的文件是否存在。仓库保留了 [依赖锁定文件](Packages/packages-lock.json)，两个 SDK 本体需单独取得。即使当前设备使用自定义高斯渲染器，编译时仍需要 XGRIDS 的类型定义。

| 依赖 | 版本 | 应能直接找到的文件 |
| --- | --- | --- |
| PICO Integration SDK | 3.4.0 | `Packages/com.unity.xr.picoxr/package.json` |
| XGRIDS LCC SDK | 2.3.0 | `Packages/com.xgrids.lccsdk/package.json` |

### 2. 打开已有场景并部署

1. 在 Unity Hub 添加包含 `Assets`、`Packages` 和 `ProjectSettings` 的工程根目录。等待包解析、脚本编译和网格导入完成。
2. 在 **File → Build Settings** 切换到 Android。打开 [PinchDropMR.unity](Assets/Scenes/PinchDropMR.unity)，确认构建场景中只有它处于勾选状态。
3. 检查 Android 平台的 XR 设置，确认启用 PICO XR Loader、手势追踪和视频透视。按本地开发环境填写 PICO 应用配置及 Android 签名信息。
4. 连接已开启开发者模式并允许 USB 调试的头显。使用 **Build And Run** 直接安装时，先取消勾选 **Export Project**。首次启动按提示授予手部追踪权限。
5. 对准照片捏合，等待展开后松手再捏。确认卡片恢复后，再进入一次，检查第二轮能否正常加载。

工程基础包名为 `com.pinchdrop.mr.snow`，历史验收 APK 通过外部 Gradle 配置追加了 `.spatialtransition`。仓库未包含签名材料、外部打包环境或预编译 APK。

<details>
<summary>开发者选项 · 重新生成主场景并导出 Gradle 工程</summary>

**先保存并备份场景修改。** [ImmersiveSnowBuild.Export](Assets/Editor/ImmersiveSnowBuild.cs) 会打开 [PICO_TestScene.unity](Assets/Scenes/PICO_TestScene.unity) 作为模板，重新生成并覆盖主场景。直接使用已提交的场景时可以跳过这一步。

在工程根目录打开 PowerShell，关闭同一工程的 Unity 编辑器，按本机安装位置修改第一行。Gradle 输出目录应与源码目录分开。

```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f3c1\Editor\Unity.exe'
$env:PINCHDROP_SPATIAL_ARCHIVE = 'StreetSeamNear.lccpack'
$env:PINCHDROP_GRADLE = Join-Path (Split-Path -Parent $PWD.Path) 'PinchDrop-Gradle'
& $unity -batchmode -quit -projectPath "$PWD" -buildTarget Android -executeMethod ImmersiveSnowBuild.Export -logFile "$PWD\export.log"
```

检查 `export.log` 中的构建结果。这里导出的是 Gradle 工程，后续还需要构建和签名。若省略 `PINCHDROP_SPATIAL_ARCHIVE`，脚本会选用旧版 `StreetSectors.lccpack`，跳过当前版本的六组远景网格。

</details>

### 3. 按任务查找源码

| 想调整的内容 | 入口 |
| --- | --- |
| 卡片距离、手势命中、转场时长、路面定位 | [PhotoToSnow.cs](Assets/Scripts/PhotoToSnow.cs) |
| 左右手触发条件、松手复位、追踪丢失处理 | [ScenePinchGate.cs](Assets/Scripts/ScenePinchGate.cs) |
| 归档解包、缓存、渲染器选择与场景隐藏 | [SnowScene.cs](Assets/Scripts/SnowScene.cs) |
| 高斯筛选、排序、绘制 | [StreetSplatRenderer.cs](Assets/Scripts/StreetSplatRenderer.cs) · [StreetSplats.shader](Assets/Shaders/StreetSplats.shader) |
| 自定义网格导入、远景烘焙 | [StreetMeshImporter.cs](Assets/Editor/StreetMeshImporter.cs) · [BakeStreetDistance.py](Tools/BakeStreetDistance.py) |
| 桌面加载测试 | [MainScene.unity](Assets/Scenes/MainScene.unity) · [PicoDesktopSmoke.cs](Assets/Editor/PicoDesktopSmoke.cs) |

[Tools](Tools/) 提供部分离线处理脚本。运行已烘焙的雪街无需安装 Python 或 Blender。制作新街景还需要扩展视图、重建数据、配套工具环境和侧景工程，仓库没有提供一键生成整套素材的流程。

## 验证与排错

### 实机记录

在 PICO 4 Ultra 的一次固定正视测试中，单眼渲染纹理为 **1920 × 1920**。进入雪街时，渲染器从 156,105 个近景高斯中选出 52,316 个参与首轮绘制。展开完成后，连续 12 次每秒采样均为 **65 FPS**。转场期间同一次测试曾记录到 46 FPS。视角、转头速度和录屏状态都会影响结果。

### 重放交互流程

[SpatialPinchCycleCheck.cs](Assets/Editor/SpatialPinchCycleCheck.cs) 使用模拟手部输入，实际加载场景并检查展开、收回和再次展开。它还检查仅射线触碰、持续捏合、短时丢失追踪、另一只手保持捏合时会不会误触发。

在已补齐 SDK 的工程根目录运行以下 PowerShell 命令。请关闭同一工程的编辑器，按本机路径修改 `$unity`。测试依赖相机渲染，请保留图形设备。测试结束后脚本会自行退出 Unity。

```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f3c1\Editor\Unity.exe'
& $unity -batchmode -projectPath "$PWD" -executeMethod SpatialPinchCycleCheck.Run -logFile "$PWD\cycle.log"
```

在 `cycle.log` 中搜索 `[Spatial cycle] PASS` 或 `[Spatial cycle] FAIL`。模拟输入可以检查交互逻辑，真实手指的追踪稳定性和双眼观看效果仍需佩戴头显验证。

### 常见问题

| 现象 | 优先检查 |
| --- | --- |
| 编译时找不到 `Unity.XR.PXR` 或 `LCCCore` | 核对两个 SDK 的版本和目录层级，尤其注意压缩包解开后是否多套了一层文件夹。 |
| 应用启动后看不到照片 | 确认入口为 `PinchDropMR.unity`，PICO XR Loader 已启动，头显已获得有效的头部追踪。 |
| 照片可见，捏合没有反应 | 确认系统和应用均允许手部追踪。先明显张开两指，再对准卡片捏合。若已出现 `Photo pinched.` 日志，继续检查加载阶段。 |
| 捏合后迟迟不展开 | 搜索 `Snow load failed`，检查 `StreamingAssets` 下的近景归档、场景的 `spatialArchive` 和设备存储空间。 |
| 转头后找不到收回入口 | 等待展开完成，在追踪范围内松手再捏即可。收回时无需转回最初方向。 |
| 路面悬浮或高度不对 | 查找 `Floor tracking is unavailable`，检查头显地面标定及 XR Origin 的 Floor 追踪模式。 |

可在连接头显后用 PowerShell 筛选应用日志，定位流程停在哪一步。

```powershell
adb logcat -s Unity | Select-String -SimpleMatch '[PinchDrop MR]'
```

---

**Powered by XGRIDS** · 本工程使用 PICO Integration SDK 和 XGRIDS LCC SDK。各 SDK 的使用与分发遵循对应厂商的许可条款。
