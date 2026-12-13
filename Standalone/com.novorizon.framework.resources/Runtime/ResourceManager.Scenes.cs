using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Game.Framework;
using Logger = Game.Framework.Logger;
using UnityEngine.SceneManagement;
using YooAsset;

namespace Game.Resource
{
    public static partial class ResourceManager
    {
        private sealed class SceneLoad
        {
            internal SceneHandle Handle;
            internal int? SceneId;
            internal LoadSceneMode Mode;
            internal readonly TaskCompletionSource<Scene> Result = new TaskCompletionSource<Scene>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal Task<bool> Unload;
        }

        private static readonly Dictionary<string, SceneLoad> scenes = new Dictionary<string, SceneLoad>();
        private static readonly Dictionary<int, string> sceneLocations = new Dictionary<int, string>();

        /// <summary>异步加载场景。</summary>
        public static Task<Scene> LoadSceneAsync(string location) => LoadSceneAsync(location, LoadSceneMode.Single);

        /// <summary>异步加载场景。</summary>
        public static async Task<Scene> LoadSceneAsync(string location, LoadSceneMode mode)
        {
            await UnityThread.SwitchToMainThread();
            return await LoadSceneCoreAsync(location, mode);
        }

        /// <summary>异步加载场景。</summary>
        public static Task LoadSceneAsync(string location, Action<Scene> callback) => LoadSceneAsync(location, LoadSceneMode.Single, callback);

        /// <summary>异步加载场景。</summary>
        public static async Task LoadSceneAsync(string location, LoadSceneMode mode, Action<Scene> callback)
        {
            if (callback != null)
            {
                await UnityThread.SwitchToMainThread();
                callback(await LoadSceneCoreAsync(location, mode));
            }
        }

        /// <summary>卸载已持有的场景。重复请求复用同一次卸载。</summary>
        public static Task<bool> UnloadSceneAsync(string location) => UnloadSceneAsync(location, null);

        /// <summary>仅卸载此管理器拥有的场景。</summary>
        public static async Task<bool> UnloadSceneAsync(Scene scene)
        {
            await UnityThread.SwitchToMainThread();
            if (sceneLocations.TryGetValue(scene.handle, out var location))
            {
                return await UnloadSceneCore(location);
            }
            return false;
        }

        /// <summary>回调表示请求已结束，返回值表示卸载是否成功。</summary>
        public static async Task<bool> UnloadSceneAsync(string location, Action callback)
        {
            await UnityThread.SwitchToMainThread();
            bool success = await UnloadSceneCore(location);
            callback?.Invoke();
            return success;
        }

        private static bool CheckSceneRequest(string location, LoadSceneMode mode)
        {
            if (!string.IsNullOrWhiteSpace(location) && (mode == LoadSceneMode.Single || mode == LoadSceneMode.Additive))
            {
                return true;
            }
            Logger.Warn("Invalid resource scene location or load mode: " + location);
            return false;
        }

        private static Task<Scene> LoadSceneCoreAsync(string location, LoadSceneMode mode)
        {
            return GetScene(location, mode)?.Result.Task ?? Task.FromResult(default(Scene));
        }

        /// <summary>获取场景。</summary>
        private static SceneLoad GetScene(string location, LoadSceneMode mode)
        {
            if (!CheckReady(nameof(LoadSceneAsync)) || !CheckSceneRequest(location, mode))
            {
                return null;
            }
            if (scenes.TryGetValue(location, out var existing))
            {
                if (existing.Handle.IsValid && (!existing.Result.Task.IsCompleted || existing.Handle.SceneObject.isLoaded))
                {
                    if (existing.Mode != mode || existing.Unload != null)
                    {
                        Logger.Warn("Scene is already loading or loaded with another mode, or is unloading: " + location);
                        return null;
                    }

                    return existing;
                }

                RemoveScene(location, existing);
                if (existing.Handle.IsValid)
                {
                    existing.Handle.Release();
                }
            }

            SceneHandle handle;
            try
            {
                handle = package.LoadSceneAsync(location, mode);
            }
            catch (Exception error) when (IsResourceIoFailure(error))
            {
                Logger.Warn("Could not start loading scene " + location + ": " + error.Message);
                return null;
            }
            if (handle == null)
            {
                Logger.Warn("YooAsset did not provide a scene handle: " + location);
                return null;
            }

            var load = new SceneLoad { Mode = mode, Handle = handle };
            scenes.Add(location, load);
            CompleteSceneAsync(location, load).Forget();
            return load;
        }

        // Single 切换和外部卸载也会触发此事件，原生句柄由 YooAsset 归还。
        private static void OnSceneUnloaded(Scene scene)
        {
            if (sceneLocations.TryGetValue(scene.handle, out var location) && scenes.TryGetValue(location, out var load) && load.SceneId == scene.handle)
            {
                RemoveScene(location, load);
            }
        }

        private static void RemoveScene(string location, SceneLoad load)
        {
            if (!scenes.TryGetValue(location, out var current) || current != load)
            {
                return;
            }

            scenes.Remove(location);
            if (load.SceneId is int id && sceneLocations.TryGetValue(id, out var owner) && owner == location)
            {
                sceneLocations.Remove(id);
                if (sceneLocations.Count == 0)
                {
                    SceneManager.sceneUnloaded -= OnSceneUnloaded;
                }
            }
        }

        private static async Task CompleteSceneAsync(string location, SceneLoad load)
        {
            try
            {
                var loading = load.Handle.Task;
                if (loading != null)
                {
                    await loading;
                }

                if (load.Handle.IsValid && load.Handle.Status == EOperationStatus.Succeed)
                {
                    var scene = load.Handle.SceneObject;
                    if (scene.IsValid() && scene.isLoaded)
                    {
                        if (sceneLocations.Count == 0)
                        {
                            SceneManager.sceneUnloaded += OnSceneUnloaded;
                        }
                        load.SceneId = scene.handle;
                        sceneLocations[scene.handle] = location;
                        load.Result.TrySetResult(scene);
                        return;
                    }
                }

                Logger.Warn("Could not load scene " + location + ": " + (load.Handle.IsValid ? load.Handle.LastError : "Invalid handle."));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                Logger.Exception(error);
            }

            RemoveScene(location, load);
            ReleaseIfSceneUnloaded(load.Handle);
            load.Result.TrySetResult(default);
        }

        /// <summary>归还已卸载或加载失败的 YooAsset 场景句柄。</summary>
        private static void ReleaseIfSceneUnloaded(SceneHandle handle)
        {
            if (handle == null || !handle.IsValid)
            {
                return;
            }
            if (handle.Status == EOperationStatus.Succeed && handle.SceneObject.IsValid() && handle.SceneObject.isLoaded)
            {
                // YooAsset 自己的 SceneHandles 列表持有此句柄，sceneUnloaded 时自动释放。
                // 仅解绑管理器时不能卸载仍被场景使用的 Bundle。
                return;
            }
            handle.Release();
        }

        private static Task<bool> UnloadSceneCore(string location)
        {
            if (string.IsNullOrWhiteSpace(location))
            {
                return Task.FromResult(false);
            }
            if (!scenes.TryGetValue(location, out var load))
            {
                return Task.FromResult(true);
            }
            if (load.Unload != null)
            {
                return load.Unload;
            }

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            load.Unload = completion.Task;
            CompleteUnloadAsync(location, load, completion).Forget();
            return completion.Task;
        }

        private static async Task CompleteUnloadAsync(string location, SceneLoad load, TaskCompletionSource<bool> completion)
        {
            bool success = false;
            try
            {
                var scene = await load.Result.Task;
                if (scene.IsValid() && scene.isLoaded && load.Handle.IsValid)
                {
                    var operation = load.Handle.UnloadAsync();
                    await operation.Task;
                    if (operation.Status != EOperationStatus.Succeed)
                    {
                        Logger.Warn("Could not unload scene " + location + ": " + operation.Error);
                        return;
                    }
                }

                RemoveScene(location, load);
                success = true;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                Logger.Exception(error);
            }
            finally
            {
                load.Unload = null;
                completion.TrySetResult(success);
            }
        }

        private static async Task<bool> UnloadAllScenesAsync()
        {
            bool success = true;
            foreach (var location in new List<string>(scenes.Keys))
            {
                success &= await UnloadSceneCore(location);
            }
            return success;
        }
    }
}
