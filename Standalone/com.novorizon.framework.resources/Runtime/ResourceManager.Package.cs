using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Game.Framework;
using YooAsset;
using Logger = Game.Framework.Logger;

namespace Game.Resource
{
    public static partial class ResourceManager
    {
        private static ResourcePackage package;
        private static InitializeParameters packageParameters;
        private static CancellationTokenSource resourceOperationStop;
        private static Task<bool> shutdown;
        private static Task<bool> resourceOperation;
        // 只用于结束本次资源包上仍在等待的加载。已交付的引用归调用方所有。
        private static CancellationTokenSource assetLifetime;

        private static bool ShuttingDown => shutdown is { IsCompleted: false };
        private static bool UsesLocalManifest => packageParameters is OfflinePlayModeParameters or EditorSimulateModeParameters;

        private static async Task<bool> InitializePackageAsync(InitializeParameters parameters, CancellationToken token)
        {
            if (packageParameters == null)
            {
                if (!YooAssets.Initialized)
                {
                    YooAssets.Initialize();
                }
                var candidate = YooAssets.TryGetPackage("DefaultPackage") ?? YooAssets.CreatePackage("DefaultPackage");
                if (candidate.InitializeStatus != EOperationStatus.None)
                {
                    Logger.Warn("Reset the existing DefaultPackage before initializing it.");
                    return false;
                }
                YooAssets.SetDefaultPackage(candidate);
                package = candidate;
                packageParameters = parameters;
            }

            if (package.InitializeStatus != EOperationStatus.Succeed)
            {
                var initialization = package.InitializeAsync(packageParameters);
                await initialization.Task;
                if (token.IsCancellationRequested)
                {
                    return false;
                }
                if (initialization.Status != EOperationStatus.Succeed)
                {
                    Logger.Error(initialization.Error);
                    return false;
                }
            }

            // 在线模式由 DownloadAsync 选择版本。离线和编辑器模拟直接挂载本地清单。
            return !UsesLocalManifest || await PrepareContentAsync(null, token);
        }

        private static async Task<bool> ShutdownPackageAsync()
        {
            await UnityThread.SwitchToMainThread();
            if (ShuttingDown)
            {
                return await shutdown;
            }

            // 取消可能同步触发新的关闭请求，先登记本次关闭任务。
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            shutdown = completion.Task;
            bool success = false;
            try
            {
                CancelResourceOperation();
                assetLifetime?.Cancel();
                assetLifetime?.Dispose();
                assetLifetime = null;
                if (resourceOperation != null)
                {
                    await resourceOperation;
                }

                // 场景卸载失败时保留资源包与场景记录，供下一次关闭重试。
                if (await UnloadAllScenesAsync())
                {
                    success = package == null || await DestroyPackageAsync();
                }
            }
            catch (Exception error)
            {
                Logger.Exception(error);
            }
            finally
            {
                PackageVersion = null;
                resourceOperation = null;
                packageParameters = null;
                DownloadProgress = null;
                completion.TrySetResult(success);
            }
            return success;
        }

        private static async Task<bool> DestroyPackageAsync()
        {
            var destroy = package.DestroyAsync();
            await destroy.Task;
            if (destroy.Status != EOperationStatus.Succeed || !YooAssets.RemovePackage(package))
            {
                Logger.Warn("Could not close DefaultPackage: " + destroy.Error);
                return false;
            }

            YooAssets.SetDefaultPackage(null);
            package = null;
            return true;
        }

        private static Task<bool> StartPackageOperation(Func<CancellationToken, Task<bool>> operation, CancellationToken token)
        {
            // 下载进度回调可能同步触发关闭，需要先登记原生操作，供关闭流程等待。
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            resourceOperation = completion.Task;
            ExecuteAsync().Forget();
            return completion.Task;

            async Task ExecuteAsync()
            {
                bool success = false;
                try
                {
                    using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                    resourceOperationStop = stop;
                    success = await operation(stop.Token);
                }
                catch (OperationCanceledException)
                {
                    // 取消与加载失败都返回 false。
                }
                catch (Exception error)
                {
                    Logger.Exception(error);
                }
                finally
                {
                    resourceOperationStop = null;
                    completion.TrySetResult(success);
                }
            }
        }

        private static void CancelResourceOperation()
        {
            try
            {
                resourceOperationStop?.Cancel();
            }
            catch (AggregateException error)
            {
                Logger.Exception(error);
            }
        }

        // 取消等待不会中断已开始的关闭流程，原生任务仍由管理器持有。
        private static async Task<bool> WaitForResourceOperationAsync(Task<bool> operation, CancellationToken token)
        {
            try
            {
                return await TaskUtil.WaitAsync(operation, token) && !token.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        internal static bool IsResourceIoFailure(Exception error) => error is IOException || error is UnauthorizedAccessException || error is TimeoutException;
    }
}
