# Novorizon Resources

这是可选包 `com.novorizon.framework.resources`，适用于 Unity 2022.3 与官方 YooAsset **2.3.18**。依赖同版本主框架；主框架和 UI 包都不强制使用 YooAsset。

程序集为 `Game.Framework.Resources`，命名空间为 `Game.Resource`。使用本地 `package.json` 或对应的 `.tgz` 安装，项目需同时安装主框架和官方 YooAsset 2.3.18。不要将本包、另一份 Assets 源码和其他版本的 YooAsset 同时重复导入。

## 迁移到 Resources

移除旧包 `com.novorizon.framework.yooasset` 后安装本包，不要同时安装两个包。更新 asmdef 和 link.xml 中的资源程序集名，重新生成 Player、AOT 元数据与热更 DLL。原生 YooAsset 依赖保持不变。

- 预热入口改为静态 `ShaderManager.Warmup(path)` 或 `ShaderManager.Warmup(collection)`。需要保留集合时由业务持有加载引用。
- `UnloadSceneAsync`、`ShutdownAsync` 返回 `Task<bool>`，可检查结果或直接等待。
- 移除未参与文件系统配置的 `PadInstallTimePath`。自定义模式可用 `CreateCustomPlayModeParameters(mainUrl, fallbackUrl)`。
- 同一初始化过程由发起者的取消令牌控制。后来加入的等待者取消时只结束自己的等待。

## 从哪里开始

| 需要完成的事 | 入口 |
| --- | --- |
| 初始化、加载、场景、图集、Shader、释放规则 | [资源指南](Documentation~/Resources.md) |
| 检查项目的 DefaultPackage 与缓存行为 | [Resource Demo](Samples~/Demo/README.md) |
| 使用其他资源库或 Unity Resources 驱动 UI | [UI 资源接口指南](../../Packages/com.novorizon.framework.ui/Documentation~/Features.md#资源加载接口) |

Resource Demo 演示逐次加载与归还，可从 Package Manager Samples 按需导入，菜单 **Tools > Novorizon > Demos > Create Resource Demo Scene** 创建独立测试场景。Play 后界面先显示配置提示；只有点击按钮才初始化、加载或释放。它需要项目已有的 YooAsset 采集配置与资源，不自带 AssetBundle，也不会在导入时联网。

## 初始化与下载

```csharp
var parameters = YooAssetsSettings.CreateHostPlayModeParameters(cdnUrl, fallbackUrl);
if (!await ResourceManager.InitializeAsync(parameters, token))
{
    return;
}

var result = await ResourceManager.DownloadAsync(new RemoteDownloadSetting
{
    PackageVersion = selectedVersion,
    Progress = progress
}, token);
if (!result.IsReady)
{
    // 启动流程根据 result.Status 决定是否重试或切换到内置资源。
    return;
}
```

- `InitializeAsync` 接收 YooAsset 原生 `InitializeParameters`。项目可在调用前配置文件系统和 Bundle 加载策略。在线主地址必填，备用地址省略时复用主地址。
- 内置和编辑器模拟参数在初始化时挂载本地清单。在线参数在初始化时挂载文件系统，下载成功后 `IsReady` 才为 true。
- `RemoteDownloadSetting` 只设置 `PackageVersion`、`ConcurrentDownloads`、`FailedTryAgain` 和 `Progress`。省略版本时向当前文件系统查询最新版本。
- 下载结果区分 `Downloaded`、`UpToDate`、`Failed`、`Cancelled`、`Busy` 和 `ResetRequired`。没有缺失文件时返回 `UpToDate`，同时提供可用版本。读取状态使用 `IsReady`、`PackageVersion` 和 `DownloadProgress`。
- 已就绪时重复请求同一来源和精确版本直接返回 `UpToDate`。切换来源、版本，或开始新一轮最新版本检查前，先释放资源和场景消费者并等待 `ResetAsync`。启动方持有发行选择和回退策略。
- 切换资源模式可调用 `ReinitializeAsync(parameters, token)`。它先重置旧包，再初始化目标模式，适用于启动方决定改用内置资源。
- 取消会结束当前等待，下载取消派发到 Unity 主线程，重置仍等待原生操作退出。调用 `ShutdownAsync` 会关闭通过本节模式入口管理的 DefaultPackage。工作线程可以发起请求。同步查询或加载会等待主线程返回，主线程不能同时阻塞等待调用方。

## 加载与释放

```csharp
using var asset = await ResourceManager.LoadAssetAsync<TextAsset>(location, token);
if (asset != null)
{
    Debug.Log(asset.Value.text);
}
```

同步 `LoadAsset<T>`、异步 `LoadAssetAsync<T>` 和回调都交付一份独立的 `Asset<T>`。使用 `Value` 访问资源，成功后由持有者 `Dispose()`。加载失败或取消返回 `null`。长期使用的 Prefab 必须等到所有实例销毁后再释放。图集返回的 `Asset<Sprite>` 在释放时同时销毁 Sprite 副本并归还图集引用。

业务模块在关闭时逐一调用 `asset.Dispose()` 或 `ResourceManager.Release(asset)`，两者等效。`TryUnloadAsset` 和 `TryUnloadUnusedAsset` 只回收闲置资源。切换资源包前先结束消费者，再调用 `ResetAsync()` 或 `ShutdownAsync()`。详见[资源指南](Documentation~/Resources.md)。

## 场景和关闭

资源就绪后调用 `ResourceManager.LoadSceneAsync(location, mode)`。同地址、同模式的加载共享记录。管理器持有场景句柄，业务负责切换顺序并用 `UnloadSceneAsync(scene)` 卸载。

关闭前先停止资源消费者。UI 应在原生实例销毁完成后归还 Prefab。关闭流程会等待在途的初始化和下载退出，再尝试卸载所有登记的场景。若有卸载失败，管理器保留失败记录、资源引用和包，供重试。

退出时可等待 `ShutdownAsync()`。切换模式时用 `ReinitializeAsync`，切换来源或版本前用 `ResetAsync`，检查返回的布尔结果再继续。
