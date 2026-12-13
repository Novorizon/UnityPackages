# 资源初始化、加载与释放

本指南对应 `Game.Resource.ResourceManager` 与官方 YooAsset 2.3.18。可选程序集为 `Game.Framework.Resources`，使用项目中已安装的官方 `YooAsset` 程序集；不会向 UI 注入具体加载库。

## 初始化与运行模式

项目为 **DefaultPackage** 配置采集规则。在 Unity 主线程创建 YooAsset 原生参数，按需修改后传给 `ResourceManager.InitializeAsync(parameters, token)`。以下代码展示离线模式，数值仅作示例。

```csharp
var parameters = YooAssetsSettings.CreateOfflinePlayModeParameters();
parameters.BundleLoadingMaxConcurrency = 8;
parameters.AutoUnloadBundleWhenUnused = true;
if (!await ResourceManager.InitializeAsync(parameters, token))
{
    return;
}
```

| 参数工厂 | 初始化成功后的状态 |
| --- | --- |
| `CreateOfflinePlayModeParameters()` | 内置清单已挂载，可加载资源。 |
| `CreateEditorSimulateModeParameters()` | 模拟清单已挂载，可加载资源。仅限 Unity Editor。 |
| `CreateHostPlayModeParameters(mainUrl, fallbackUrl)` | 已挂载内置与缓存文件系统。还需调用 `DownloadAsync` 更新清单、下载缺失文件。 |

在线模式的主地址必填，备用地址可选。未提供备用地址时复用主地址。地址无效时工厂返回 `null`。也可以在项目中创建自定义 YooAsset 参数。Host、Web 和 Custom 走两步流程，详见[在线初始化与下载](../README.md#初始化与下载)。

同一资源包使用同一份参数对象。初始化后不要修改参数。切换文件系统或地址时，先关闭资源消费者，再把新参数交给 `ReinitializeAsync`。需要管理多个包时，由项目直接管理 YooAsset 的 `ResourcePackage`。

## 加载普通资源

```csharp
using var text = await ResourceManager.LoadAssetAsync<TextAsset>(textLocation, token);
if (text != null)
{
    RenderText(text.Value.text);
}
```

同步接口 `LoadAsset<T>(location)` 和异步接口都返回 `Asset<T>`。通过 `Value` 取得 Unity 对象。每次成功加载独立持有一份引用，同一资源可共享底层 Provider 和 Bundle。用完对该份引用调用 `Dispose()`，重复释放同一个包装只生效一次。复制包装变量并不会增加引用。

同步和异步回调接收 `Action<Asset<T>>`。回调为空时跳过加载。资源缺失、类型不符或取消时返回 `null`，未交付的原生句柄由加载流程归还。回调接收方负责保存、释放成功取得的引用。

`IsValid(location)` 检查采集地址以及资源和依赖是否已在本地。线程调用限制见下文。

## 实例与 Prefab

用 `LoadAssetAsync<GameObject>` 加载 Prefab，由业务层调用 `Object.Instantiate(prefab.Value)`。所有实例销毁后再调用 `prefab.Dispose()` 归还原始引用。`Object.Destroy` 延迟到帧末，池化的实例在真正淘汰前仍需保留 Prefab。

## 场景

```csharp
using UnityEngine.SceneManagement;

Scene scene = await ResourceManager.LoadSceneAsync(sceneLocation, LoadSceneMode.Additive);
// ...
bool unloaded = await ResourceManager.UnloadSceneAsync(scene);
```

默认重载是 Single，会切换当前场景；工具/演示优先使用 Additive 并保留明确的卸载所有者。相同地址的加载/卸载共享任务，未完成或已加载时不能以另一个 LoadSceneMode 再占用。通过返回的 Scene.handle 关联原地址，scene.name 不需要与 location 相同。

`ResourceManager` 内部持有 YooAsset 的 `SceneHandle`。业务通过 `LoadSceneAsync` 的返回值或回调取得 Unity 的 `Scene`，并通过 `UnloadSceneAsync` 请求卸载。场景卸载返回成功状态，回调只表示请求结束。按地址重复卸载已清理的场景返回 `true`，传入未登记的 `Scene` 返回 `false`。需要直接控制原生句柄时，使用自管的 `ResourcePackage`，由调用方负责卸载。

## RawFile

当前 ResourceManager 没有 RawFile 包装接口。项目需要原始文件时，使用已初始化的官方 ResourcePackage，自行持有并释放 RawFileHandle：

```csharp
using YooAsset;

async System.Threading.Tasks.Task<string> ReadRawTextAsync(ResourcePackage package, string location)
{
    RawFileHandle handle = package.LoadRawFileAsync(location);
    try
    {
        await handle.Task;
        if (handle.Status != EOperationStatus.Succeed)
        {
            UnityEngine.Debug.LogWarning(handle.LastError);
            return null;
        }
        return handle.GetRawFileText();
    }
    finally
    {
        handle.Release();
    }
}
```

该地址必须以 RawFile 对应方式采集。另有 GetRawFileData/GetRawFilePath；数据读取、文本解码可能分配内存。此例由调用方持有并释放原生 RawFileHandle。

## 图集与 Shader

```csharp
var sprite = await ResourceManager.LoadSpriteAsync(atlasLocation, spriteName, token);
// 把 sprite.Value 赋给 Image，移除后调用 sprite.Dispose()。
```

`LoadSpriteAsync` 为每次调用取得图集 Handle，再从图集创建指定名称的 Sprite 副本。归还 Sprite 会释放该副本和对应的图集引用。

需要延迟绑定图集的项目自行订阅 `SpriteAtlasManager.atlasRequested`，将 Tag 映射为项目资源路径。通过 `LoadAssetAsync<SpriteAtlas>` 取得图集后交给 Unity。项目负责取消订阅，并在使用结束时调用 `atlas.Dispose()` 归还引用。

`ShaderManager.Warmup(path)` 在主线程同步加载并预热变体集合，返回前归还本次加载的引用。返回值表示集合是否完成预热。缺少集合或未包含变体时返回 `false`。若希望预热后继续保留着色器，请在业务层持有 `Asset<ShaderVariantCollection>`，将 `asset.Value` 传给 `Warmup`，在使用结束后释放。预热不会自动防止后续卸载。

## 释放与关闭

| 方法 | 影响范围 |
| --- | --- |
| `asset.Dispose()` 或 `ResourceManager.Release(asset)` | 两种写法任选一种，只归还本次加载的引用。Sprite 副本也会在主线程销毁。 |
| `TryUnloadAsset(location, loopCount)` | 按地址尝试回收闲置资源，保留所有仍在使用的引用。无需每次释放都调用。 |
| `TryUnloadUnusedAsset(loopCount)` | 请 YooAsset 与 Unity 清理未使用资源。 |
| `ResetAsync()`、`ShutdownAsync()` | 结束当前包的资源操作并统一清理。 |
| `ReinitializeAsync(parameters, token)` | 重置当前包后按新参数初始化，任一步失败或取消时返回 false。 |

窗口关闭或功能结束时，逐个归还持有的 `Asset<T>`。`ResourceManager.Release(asset)` 直接调用 `asset?.Dispose()`，接收加载得到的包装对象。同一份 `Asset<T>` 重复释放只生效一次。同一地址加载两次会得到两份独立引用，两份都需要释放。关闭资源包会取消在途加载并让 YooAsset 清理残留的原生句柄。项目应在重置或关闭前释放所有包装，之后不得再使用旧的 `Value`。

关闭会等待原生初始化或下载完成，再尝试卸载全部已登记的场景。场景卸载失败时保留失败记录、资源引用和包，供重试。`ShutdownAsync()` 和 `ResetAsync()` 均返回成功状态。取消等待不打断已开始的清理。

## 对接 UI 的接口

项目通过 `UIManager.Initialize` 安装 YooAsset 适配器。适配器调用 `ResourceManager.LoadAssetAsync<GameObject>(location, token)` 保留 `Asset<GameObject>`，将 `Value` 交给 UI 工厂。工厂在实例销毁完成后调用适配器的 `Release(prefab)`，适配器释放对应的一份引用。

详情见 [UI 功能文档](../../../Packages/com.novorizon.framework.ui/Documentation~/Features.md#资源加载接口)。

## 验证与排查

Resource Demo 的加载目标来自项目自己的 DefaultPackage；初次运行只显示配置提示。缺少采集器、地址无效、包构建与平台不一致、尚未初始化和类型错误都会失败，应先看初始化结果与 YooAsset Console 错误。

合同构建和回归可核对 API、独立引用、取消、释放和场景映射，不模拟真实 Bundle、网络、GPU、Editor 文件系统或 IL2CPP。上线前在实际 Unity 2022.3 + YooAsset 2.3.18 工程验证 Editor、Offline、Host 和目标设备。

启动和资源重置失败时返回 `false`，下载返回状态，场景加载失败返回默认 `Scene`。用 `scene.IsValid()` 检查结果。资源未就绪时 `IsValid(location)` 返回 `false`。

框架启动并记录 Unity 主线程后，异步加载和场景操作会自动切到主线程，回调也在主线程执行。工作线程调用同步加载和 `IsValid` 会派发并等待主线程返回。不要在主线程用 `Wait()`、`.Result` 或 `Join()` 等待正在使用这些同步接口的工作线程。后台任务优先使用异步加载。

从工作线程调用 `Dispose()` 会将释放排入主线程队列。读取 `Value` 不会切换调用者的线程。业务代码从后台任务访问 Unity 对象前，应先 `await UnityThread.SwitchToMainThread()`。
