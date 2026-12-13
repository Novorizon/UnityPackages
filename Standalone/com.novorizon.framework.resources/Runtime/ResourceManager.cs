using System;
using System.Threading;
using System.Threading.Tasks;
using Game.Framework;
using UnityEngine;
using YooAsset;
using Logger = Game.Framework.Logger;
using Object = UnityEngine.Object;

namespace Game.Resource
{
    /// <summary>管理 DefaultPackage。每次加载成功后，调用方负责释放自己的 Asset 引用。</summary>
    public static partial class ResourceManager
    {
        /// <summary>当前资源版本可用于读取资源和加载场景。</summary>
        public static bool IsReady => assetLifetime != null && !ShuttingDown;
        public static string PackageVersion { get; private set; }

        /// <summary>挂载调用方指定的文件系统。离线和模拟模式同时加载本地清单。</summary>
        public static async Task<bool> InitializeAsync(InitializeParameters parameters, CancellationToken token = default)
        {
            await UnityThread.SwitchToMainThread();
            if (parameters == null || token.IsCancellationRequested)
            {
                return false;
            }
            if (ShuttingDown && !await WaitForResourceOperationAsync(shutdown, token))
            {
                return false;
            }

            if (packageParameters != null && packageParameters != parameters)
            {
                Logger.Warn("Reset DefaultPackage before changing its initialization parameters.");
                return false;
            }

            if (IsReady || (packageParameters != null && !UsesLocalManifest && package.InitializeStatus == EOperationStatus.Succeed))
            {
                return true;
            }

            var pending = resourceOperation;
            if (pending == null || pending.IsCompleted)
            {
                pending = StartPackageOperation(stop => InitializePackageAsync(parameters, stop), token);
            }
            return await WaitForResourceOperationAsync(pending, token) && packageParameters == parameters && !ShuttingDown;
        }

        /// <summary>释放资源和场景、销毁 DefaultPackage，允许下一次初始化切换文件系统。</summary>
        public static Task<bool> ResetAsync(CancellationToken token = default)
        {
            if (token.IsCancellationRequested)
            {
                return Task.FromResult(false);
            }
            return WaitForResourceOperationAsync(ShutdownPackageAsync(), token);
        }

        /// <summary>先重置当前资源包，再按新参数初始化。重置失败、初始化失败或取消时返回 false。</summary>
        public static async Task<bool> ReinitializeAsync(InitializeParameters parameters, CancellationToken token = default)
        {
            if (parameters == null || !await ResetAsync(token))
            {
                return false;
            }

            return await InitializeAsync(parameters, token);
        }

        /// <summary>关闭资源包。场景卸载或包销毁失败时返回 false，可再次关闭。</summary>
        public static Task<bool> ShutdownAsync() => ShutdownPackageAsync();

        /// <summary>发起关闭。需要等待清理结束时使用 ShutdownAsync。</summary>
        public static void Dispose()
        {
            ShutdownAsync().Forget();
        }

        /// <summary>清单就绪且资源已在本地时返回 true。</summary>
        public static bool IsValid(string location)
        {
            return InvokeOnMainThread(() => IsReady && !string.IsNullOrWhiteSpace(location)
                && package.CheckLocationValid(location) && !package.IsNeedDownloadFromRemote(location));
        }

        /// <summary>同步加载。工作线程调用时等待 Unity 主线程执行并返回结果。</summary>
        public static Asset<T> LoadAsset<T>(string location) where T : Object
        {
            return InvokeOnMainThread(() => LoadAssetCore<T>(location));
        }

        /// <summary>同步加载并在主线程把引用交给接收方。</summary>
        public static void LoadAsset<T>(string location, Action<Asset<T>> callback) where T : Object
        {
            if (callback != null)
            {
                InvokeOnMainThread(() => callback(LoadAssetCore<T>(location)));
            }
        }

        /// <summary>异步加载一份独立资源引用。取消或失败返回 null，成功后由调用方 Dispose。</summary>
        public static async Task<Asset<T>> LoadAssetAsync<T>(string location, CancellationToken token = default) where T : Object
        {
            await UnityThread.SwitchToMainThread();
            return await LoadAssetCoreAsync<T>(location, token);
        }

        /// <summary>在主线程回调。非空结果的所有权交给接收方。</summary>
        public static async Task LoadAssetAsync<T>(string location, Action<Asset<T>> callback, CancellationToken token = default) where T : Object
        {
            if (callback != null)
            {
                await UnityThread.SwitchToMainThread();
                callback(await LoadAssetCoreAsync<T>(location, token));
            }
        }

        /// <summary>归还本次加载的引用，与 asset.Dispose() 等效。重复归还同一份引用只生效一次。</summary>
        public static void Release<T>(Asset<T> asset) where T : Object => asset?.Dispose();

        /// <summary>请 YooAsset 回收该地址的闲置资源。已持有的引用继续有效。</summary>
        public static void TryUnloadAsset(string location, int loopCount = 10)
        {
            PostToMainThread(() =>
            {
                if (loopCount > 0 && CanLoadAsset(location, nameof(TryUnloadAsset)))
                {
                    package.TryUnloadUnusedAsset(location, loopCount);
                }
            });
        }

        /// <summary>先回收包内闲置资源，再等待 Unity 释放未使用的对象。</summary>
        public static async Task TryUnloadUnusedAsset(int loopCount = 10)
        {
            await UnityThread.SwitchToMainThread();
            if (loopCount <= 0 || !CheckReady(nameof(TryUnloadUnusedAsset)))
            {
                return;
            }
            var current = package;
            var unload = current.UnloadUnusedAssetsAsync(loopCount);
            await unload.Task;
            if (!IsReady || current != package)
            {
                return;
            }
            if (unload.Status != EOperationStatus.Succeed)
            {
                Logger.Warn("Could not unload unused resources: " + unload.Error);
                return;
            }
            var operation = Resources.UnloadUnusedAssets();
            if (!operation.isDone)
            {
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                operation.completed += _ => completion.TrySetResult(true);
                await completion.Task;
            }
        }

        internal static Asset<T> LoadAssetCore<T>(string location) where T : Object
        {
            if (!CanLoadAsset(location, nameof(LoadAsset)))
            {
                return null;
            }

            var lifetime = assetLifetime.Token;
            AssetHandle handle = null;
            try
            {
                handle = package.LoadAssetSync<T>(location);
                return lifetime.IsCancellationRequested ? null : TakeAsset<T>(ref handle, location);
            }
            catch (Exception error) when (IsResourceIoFailure(error))
            {
                Logger.Warn("Could not load resource " + location + ": " + error.Message);
                return null;
            }
            finally
            {
                ReleaseUnclaimed(handle);
            }
        }

        private static async Task<Asset<T>> LoadAssetCoreAsync<T>(string location, CancellationToken token) where T : Object
        {
            if (token.IsCancellationRequested || !CanLoadAsset(location, nameof(LoadAssetAsync)))
            {
                return null;
            }

            var lifetime = assetLifetime.Token;
            AssetHandle handle = null;
            try
            {
                handle = package.LoadAssetAsync<T>(location);
                var loading = handle?.Task;
                if (loading != null && !loading.IsCompletedSuccessfully)
                {
                    using var linked = token.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(lifetime, token) : null;
                    await TaskUtil.WaitAsync(loading, linked?.Token ?? lifetime);
                }
                if (token.IsCancellationRequested || lifetime.IsCancellationRequested)
                {
                    return null;
                }

                return TakeAsset<T>(ref handle, location);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception error) when (IsResourceIoFailure(error))
            {
                Logger.Warn("Could not load resource " + location + ": " + error.Message);
                return null;
            }
            finally
            {
                ReleaseUnclaimed(handle);
            }
        }

        private static Asset<T> TakeAsset<T>(ref AssetHandle handle, string location) where T : Object
        {
            if (handle == null || !handle.IsValid || handle.Status != EOperationStatus.Succeed)
            {
                string detail = handle != null && handle.IsValid ? handle.LastError : "Invalid YooAsset handle.";
                Logger.Warn("Could not load resource " + location + ": " + detail);
                return null;
            }

            var value = handle.GetAssetObject<T>();
            if (value == null)
            {
                Logger.Warn("Resource " + location + " did not provide " + typeof(T).Name + ".");
                return null;
            }

            var asset = new Asset<T>(value, handle);
            handle = null;
            return asset;
        }

        private static void ReleaseUnclaimed(AssetHandle handle)
        {
            if (handle != null && handle.IsValid)
            {
                handle.Release();
            }
        }

        private static bool CanLoadAsset(string location, string operation)
        {
            if (!CheckReady(operation))
            {
                return false;
            }
            if (string.IsNullOrWhiteSpace(location))
            {
                Logger.Warn("Resource location is empty.");
                return false;
            }
            return true;
        }

        private static bool CheckReady(string operation)
        {
            if (IsReady)
            {
                return true;
            }
            Logger.Warn("Resource package is unavailable for " + operation + ". Initialize it first.");
            return false;
        }

        // 同步接口必须等到结果可用。主线程不得反向阻塞等待发起请求的工作线程。
        internal static T InvokeOnMainThread<T>(Func<T> operation)
        {
            if (UnityThread.IsMainThread)
            {
                return operation();
            }

            return InvokeAsync(operation).GetAwaiter().GetResult();
        }

        private static async Task<T> InvokeAsync<T>(Func<T> operation)
        {
            await UnityThread.SwitchToMainThread();
            return operation();
        }

        private static void InvokeOnMainThread(Action operation)
        {
            if (UnityThread.IsMainThread)
            {
                operation();
                return;
            }
            InvokeAsync(operation).GetAwaiter().GetResult();
        }

        private static async Task InvokeAsync(Action operation)
        {
            await UnityThread.SwitchToMainThread();
            operation();
        }

        // 释放和按地址回收无需等待结果。
        internal static void PostToMainThread(Action operation)
        {
            if (UnityThread.IsMainThread)
            {
                operation();
                return;
            }
            UnityThread.Post(operation);
        }
    }
}
