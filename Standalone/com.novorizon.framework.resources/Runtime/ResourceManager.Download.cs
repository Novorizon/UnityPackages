using System;
using System.Threading;
using System.Threading.Tasks;
using Game.Framework;
using YooAsset;
using Logger = Game.Framework.Logger;

namespace Game.Resource
{
    public static partial class ResourceManager
    {
        /// <summary>本次下载的进度快照。尚未开始下载时为空。</summary>
        public static ResourceDownloadProgress? DownloadProgress
        {
            get; private set;
        }

        /// <summary>在已挂载的在线包上更新清单并下载全部缺失资源。</summary>
        public static async Task<ResourceDownloadResult> DownloadAsync(RemoteDownloadSetting setting, CancellationToken token = default)
        {
            await UnityThread.SwitchToMainThread();
            if (token.IsCancellationRequested)
            {
                return new ResourceDownloadResult(ResourceDownloadStatus.Cancelled);
            }
            if (ShuttingDown || resourceOperation is { IsCompleted: false })
            {
                return DownloadFailure(ResourceDownloadStatus.Busy, "A resource operation is still running.");
            }
            if (packageParameters == null || UsesLocalManifest || package.InitializeStatus != EOperationStatus.Succeed)
            {
                return DownloadFailure(ResourceDownloadStatus.Failed, "Initialize an online package before downloading.");
            }
            if (setting == null || setting.ConcurrentDownloads < 1 || setting.FailedTryAgain < 0)
            {
                return DownloadFailure(ResourceDownloadStatus.Failed, "Invalid resource download setting.");
            }
            if (IsReady)
            {
                if (setting.PackageVersion == PackageVersion)
                {
                    return new ResourceDownloadResult(ResourceDownloadStatus.UpToDate, PackageVersion);
                }
                return DownloadFailure(ResourceDownloadStatus.ResetRequired, "Reset the resource package before selecting a new version.");
            }

            DownloadProgress = null;
            var pending = StartPackageOperation(stop => PrepareContentAsync(setting, stop), token);
            bool success = await WaitForResourceOperationAsync(pending, token);
            if (token.IsCancellationRequested || ShuttingDown || resourceOperation != pending)
            {
                return new ResourceDownloadResult(ResourceDownloadStatus.Cancelled);
            }
            if (!success)
            {
                return new ResourceDownloadResult(ResourceDownloadStatus.Failed);
            }

            var status = DownloadProgress?.TotalCount > 0 ? ResourceDownloadStatus.Downloaded : ResourceDownloadStatus.UpToDate;
            return new ResourceDownloadResult(status, PackageVersion);
        }

        private static async Task<bool> PrepareContentAsync(RemoteDownloadSetting download, CancellationToken token)
        {
            // 在第一次等待之前读取设置，避免本次下载受到调用方后续修改的影响。
            string version = download?.PackageVersion;
            int concurrentDownloads = download?.ConcurrentDownloads ?? 0;
            int failedTryAgain = download?.FailedTryAgain ?? 0;
            var progress = download?.Progress;
            if (string.IsNullOrWhiteSpace(version))
            {
                var request = package.RequestPackageVersionAsync();
                await request.Task;
                if (token.IsCancellationRequested)
                {
                    return false;
                }
                if (request.Status != EOperationStatus.Succeed || string.IsNullOrWhiteSpace(request.PackageVersion))
                {
                    Logger.Error(request.Error);
                    return false;
                }

                version = request.PackageVersion;
            }

            var manifest = package.UpdatePackageManifestAsync(version);
            await manifest.Task;
            if (token.IsCancellationRequested)
            {
                return false;
            }
            if (manifest.Status != EOperationStatus.Succeed)
            {
                Logger.Error(manifest.Error);
                return false;
            }

            if (download != null)
            {
                var downloader = package.CreateResourceDownloader(concurrentDownloads, failedTryAgain);
                void Publish(ResourceDownloadProgress value)
                {
                    if (!token.IsCancellationRequested)
                    {
                        DownloadProgress = value;
                        Report(progress, value);
                    }
                }
                downloader.DownloadUpdateCallback = value =>
                    Publish(new ResourceDownloadProgress(
                        value.TotalDownloadCount,
                        value.CurrentDownloadCount,
                        value.TotalDownloadBytes,
                        value.CurrentDownloadBytes));
                await RunDownloadAsync(downloader, token);

                if (token.IsCancellationRequested)
                {
                    return false;
                }
                if (downloader.Status != EOperationStatus.Succeed)
                {
                    Logger.Error(downloader.Error);
                    return false;
                }

                Publish(new ResourceDownloadProgress(
                    downloader.TotalDownloadCount,
                    downloader.TotalDownloadCount,
                    downloader.TotalDownloadBytes,
                    downloader.TotalDownloadBytes));

                // 最后一次进度回调也可能同步触发关闭。
                if (token.IsCancellationRequested)
                {
                    return false;
                }
            }

            assetLifetime = new CancellationTokenSource();
            PackageVersion = version;
            return true;
        }

        // 原生下载器必须先注册到 OperationSystem，取消后才能正常结束 Task。
        private static async Task RunDownloadAsync(ResourceDownloaderOperation downloader, CancellationToken token)
        {
            Task nativeDownload = downloader.Task;
            downloader.BeginDownload();
            using (token.Register(() => UnityThread.Post(() =>
            {
                if (!nativeDownload.IsCompleted)
                {
                    downloader.CancelDownload();
                }
            })))
            {
                // 调用方可先结束等待，管理器保留此任务直到原生下载器退出。
                await nativeDownload;
            }
        }

        // 隔离外部进度回调的异常，避免打断 YooAsset 的更新循环。
        private static void Report(IProgress<ResourceDownloadProgress> progress, ResourceDownloadProgress value)
        {
            try
            {
                progress?.Report(value);
            }
            catch (Exception error)
            {
                Logger.Exception(error);
            }
        }

        private static ResourceDownloadResult DownloadFailure(ResourceDownloadStatus status, string message)
        {
            Logger.Warn(message);
            return new ResourceDownloadResult(status);
        }
    }
}
