using System;

namespace Game.Resource
{
    /// <summary>指定已挂载资源包的目标版本、下载限额和进度回调。</summary>
    public sealed class RemoteDownloadSetting
    {
        /// <summary>为空时查询该来源的最新版本，否则直接加载指定版本。</summary>
        public string PackageVersion;
        public int ConcurrentDownloads = 4;
        public int FailedTryAgain = 2;
        public IProgress<ResourceDownloadProgress> Progress;
    }

    public enum ResourceDownloadStatus
    {
        Failed,
        Downloaded,
        UpToDate,
        Cancelled,
        Busy,
        ResetRequired
    }

    /// <summary>资源操作的结果。成功时带有实际可用的版本。</summary>
    public readonly struct ResourceDownloadResult
    {
        public ResourceDownloadStatus Status { get; }
        public string PackageVersion { get; }
        public bool IsReady => Status == ResourceDownloadStatus.Downloaded || Status == ResourceDownloadStatus.UpToDate;

        internal ResourceDownloadResult(ResourceDownloadStatus status, string version = null)
        {
            Status = status;
            PackageVersion = version;
        }
    }
}
