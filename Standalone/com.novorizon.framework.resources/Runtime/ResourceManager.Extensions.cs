///------------------------------------
/// Author：guanjinbiao
/// Mail：novogooglor@gmail.com
/// Date：2025-12-10
/// Description：资源管理器语法糖
///------------------------------------

using System;
using Game.Framework;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.U2D;

namespace Game.Resource
{
    public static partial class ResourceManager
    {
        // GameObject
        /// <summary>异步加载 GameObject。</summary>
        public static Task<Asset<GameObject>> LoadGameObjectAsync(string location) => LoadAssetAsync<GameObject>(location);

        /// <summary>异步加载 GameObject。</summary>
        public static Task LoadGameObjectAsync(string location, Action<Asset<GameObject>> callback) => LoadAssetAsync<GameObject>(location, callback);

        /// <summary>加载 GameObject。</summary>
        public static Asset<GameObject> LoadGameObject(string location) => LoadAsset<GameObject>(location);

        /// <summary>加载 GameObject。</summary>
        public static void LoadGameObject(string location, Action<Asset<GameObject>> callback) => LoadAsset<GameObject>(location, callback);

        // TextAsset
        /// <summary>异步加载文本资源。</summary>
        public static Task<Asset<TextAsset>> LoadTextAssetAsync(string location) => LoadAssetAsync<TextAsset>(location);

        /// <summary>异步加载文本资源。</summary>
        public static Task LoadTextAssetAsync(string location, Action<Asset<TextAsset>> callback) => LoadAssetAsync<TextAsset>(location, callback);

        /// <summary>加载文本资源。</summary>
        public static Asset<TextAsset> LoadTextAsset(string location) => LoadAsset<TextAsset>(location);

        /// <summary>加载文本资源。</summary>
        public static void LoadTextAsset(string location, Action<Asset<TextAsset>> callback) => LoadAsset<TextAsset>(location, callback);

        // SpriteAtlas
        /// <summary>异步加载精灵图集。</summary>
        public static Task<Asset<SpriteAtlas>> LoadSpriteAtlasAsync(string location) => LoadAssetAsync<SpriteAtlas>(location);

        /// <summary>异步加载精灵图集。</summary>
        public static Task LoadSpriteAtlasAsync(string location, Action<Asset<SpriteAtlas>> callback) => LoadAssetAsync<SpriteAtlas>(location, callback);

        /// <summary>加载精灵图集。</summary>
        public static Asset<SpriteAtlas> LoadSpriteAtlas(string location) => LoadAsset<SpriteAtlas>(location);

        /// <summary>加载精灵图集。</summary>
        public static void LoadSpriteAtlas(string location, Action<Asset<SpriteAtlas>> callback) => LoadAsset<SpriteAtlas>(location, callback);

        /// <summary>异步加载图集中的 Sprite。Dispose 同时销毁副本并归还图集引用。</summary>
        public static async Task<Asset<Sprite>> LoadSpriteAsync(string spriteAtlas, string location, CancellationToken token = default)
        {
            await UnityThread.SwitchToMainThread();
            return await LoadSpriteCoreAsync(spriteAtlas, location, token);
        }

        /// <summary>在主线程交付 Sprite 引用。</summary>
        public static async Task LoadSpriteAsync(string spriteAtlas, string location, Action<Asset<Sprite>> callback)
        {
            if (callback != null)
            {
                await UnityThread.SwitchToMainThread();
                callback(await LoadSpriteCoreAsync(spriteAtlas, location, default));
            }
        }

        /// <summary>同步加载图集中的 Sprite，使用结束后调用 Dispose。</summary>
        public static Asset<Sprite> LoadSprite(string spriteAtlas, string location)
        {
            return InvokeOnMainThread(() => LoadSpriteCore(spriteAtlas, location));
        }

        /// <summary>同步加载并在主线程交付 Sprite 引用。</summary>
        public static void LoadSprite(string spriteAtlas, string location, Action<Asset<Sprite>> callback)
        {
            if (callback != null)
            {
                InvokeOnMainThread(() => callback(LoadSpriteCore(spriteAtlas, location)));
            }
        }

        private static Asset<Sprite> LoadSpriteCore(string spriteAtlas, string location)
        {
            return CreateSprite(LoadAssetCore<SpriteAtlas>(spriteAtlas), location);
        }

        private static async Task<Asset<Sprite>> LoadSpriteCoreAsync(string spriteAtlas, string location, CancellationToken token)
        {
            var atlas = await LoadAssetCoreAsync<SpriteAtlas>(spriteAtlas, token);
            if (token.IsCancellationRequested)
            {
                atlas?.Dispose();
                return null;
            }
            return CreateSprite(atlas, location);
        }

        private static Asset<Sprite> CreateSprite(Asset<SpriteAtlas> atlas, string name)
        {
            if (atlas == null)
            {
                return null;
            }

            try
            {
                var sprite = atlas.Value.GetSprite(name);
                if (sprite == null)
                {
                    return null;
                }

                var result = new Asset<Sprite>(sprite, atlas, destroyValue: true);
                atlas = null;
                return result;
            }
            finally
            {
                atlas?.Dispose();
            }
        }
    }
}
