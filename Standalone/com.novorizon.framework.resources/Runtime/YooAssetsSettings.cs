///------------------------------------
/// Author：guanjinbiao
/// Mail：novogooglor@gmail.com
/// Date：2025-12-11
/// Description：YooAssets 配置
///------------------------------------

using System;
using Game.Framework;
using Logger = Game.Framework.Logger;
using System.IO;
using System.Reflection;
using UnityEngine;
using YooAsset;

namespace Game.Resource
{
    /// <summary>创建 YooAsset 初始化参数。业务入口可直接指定模式和服务器地址。</summary>
    public static class YooAssetsSettings
    {
        public static string YooCache = "YooCache";
        private static string yooCachePath;
        public static string YooCachePath
        {
            get => yooCachePath ?? ReadSettings(() => Path.Combine(Application.persistentDataPath, YooCache));
            set => yooCachePath = value;
        }

        public static string DefaultHostServer = "";
        public static string FallbackHostServer = "";

        /// <summary>使用编译配置选择默认模式。显式选择模式时直接调用对应工厂。</summary>
        public static InitializeParameters CreateParameters()
        {
#if UNITY_EDITOR
            return CreateEditorSimulateModeParameters();
#elif HOST_PLAY_MODE && !OFFLINE_PLAY_MODE
            return CreateHostPlayModeParameters();
#else
            return CreateOfflinePlayModeParameters();
#endif
        }

        /// <summary>创建编辑器 Simulate 模式参数。</summary>
        public static InitializeParameters CreateEditorSimulateModeParameters()
        {
#if UNITY_EDITOR
            return ReadSettings(BuildEditorParameters);
#else
            Logger.Warn("Resource simulation requires the Unity Editor.");
            return null;
#endif
        }

#if UNITY_EDITOR
        private static InitializeParameters BuildEditorParameters()
        {
            try
            {
                var build = EditorSimulateModeHelper.SimulateBuild("DefaultPackage");
                if (!string.IsNullOrWhiteSpace(build?.PackageRootDirectory))
                {
                    return new EditorSimulateModeParameters
                    {
                        EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(build.PackageRootDirectory)
                    };
                }
            }
            catch (TargetInvocationException error)
            {
                Logger.Warn("YooAsset simulation build failed: " + error.GetBaseException().Message);
                return null;
            }
            catch (Exception error) when (ResourceManager.IsResourceIoFailure(error) || error is TypeLoadException)
            {
                Logger.Warn("YooAsset simulation build failed: " + error.Message);
                return null;
            }
            Logger.Error("YooAsset could not build the simulated DefaultPackage.");
            return null;
        }
#endif

        /// <summary>创建 OfflinePlay 模式参数。</summary>
        public static InitializeParameters CreateOfflinePlayModeParameters()
        {
            return new OfflinePlayModeParameters
            {
                BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters()
            };
        }

        /// <summary>创建宿主 Play Mode 参数。</summary>
        public static InitializeParameters CreateHostPlayModeParameters()
        {
            return CreateHostPlayModeParameters(DefaultHostServer, FallbackHostServer);
        }

        /// <summary>创建宿主 Play Mode 参数。</summary>
        public static InitializeParameters CreateHostPlayModeParameters(string mainUrl, string fallbackUrl = null)
        {
            var remote = CreateRemoteServices(mainUrl, fallbackUrl);
            if (remote == null)
            {
                return null;
            }

            return new HostPlayModeParameters
            {
                BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                CacheFileSystemParameters = FileSystemParameters.CreateDefaultCacheFileSystemParameters(remote, null, YooCachePath)
            };
        }

        /// <summary>创建 CustomPlay 模式参数。</summary>
        public static InitializeParameters CreateCustomPlayModeParameters() => CreateCustomPlayModeParameters(DefaultHostServer, FallbackHostServer);

        /// <summary>使用业务提供的地址创建自定义文件系统组合。</summary>
        public static InitializeParameters CreateCustomPlayModeParameters(string mainUrl, string fallbackUrl = null)
        {
            var remote = CreateRemoteServices(mainUrl, fallbackUrl);
            if (remote == null)
            {
                return null;
            }

            var parameters = new CustomPlayModeParameters();
            parameters.FileSystemParameterList.Add(FileSystemParameters.CreateDefaultBuildinFileSystemParameters());
            parameters.FileSystemParameterList.Add(FileSystemParameters.CreateDefaultCacheFileSystemParameters(remote, null, YooCachePath));
            return parameters;
        }

        // 编辑器工具可能在框架启动前直接从主线程读取配置。
        private static T ReadSettings<T>(Func<T> read) => UnityThread.IsInitialized ? ResourceManager.InvokeOnMainThread(read) : read();

        private static RemoteServices CreateRemoteServices(string mainUrl, string fallbackUrl)
        {
            mainUrl = NormalizeUrl(mainUrl);
            fallbackUrl = string.IsNullOrWhiteSpace(fallbackUrl) ? mainUrl : NormalizeUrl(fallbackUrl);
            if (!IsRemoteUrl(mainUrl) || (fallbackUrl != mainUrl && !IsRemoteUrl(fallbackUrl)))
            {
                Logger.Warn("Configure valid resource host URLs before enabling remote play mode.");
                return null;
            }
            return new RemoteServices(mainUrl, fallbackUrl);
        }

        private static string NormalizeUrl(string url) => url?.Trim().TrimEnd('/');

        private static bool IsRemoteUrl(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var parsed) && !string.IsNullOrEmpty(parsed.Host) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);

        private sealed class RemoteServices : IRemoteServices
        {
            private readonly string MainUrl;
            private readonly string FallbackUrl;

            internal RemoteServices(string mainUrl, string fallbackUrl)
            {
                MainUrl = mainUrl;
                FallbackUrl = fallbackUrl;
            }

            string IRemoteServices.GetRemoteMainURL(string fileName) => $"{MainUrl}/{fileName}";
            string IRemoteServices.GetRemoteFallbackURL(string fileName) => $"{FallbackUrl}/{fileName}";
        }
    }
}
