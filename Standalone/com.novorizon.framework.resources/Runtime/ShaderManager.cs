///------------------------------------
/// Author：guanjinbiao
/// Mail：novogooglor@gmail.com
/// Date：2025-12-10
/// Description：shader预热
///------------------------------------
using UnityEngine;

namespace Game.Resource
{
    /// <summary>在 Unity 主线程预热着色器变体。需要保持驻留时由调用方持有集合。</summary>
    public static class ShaderManager
    {
        /// <summary>同步加载并预热，返回前归还临时引用。加载失败或集合为空时返回 false。</summary>
        public static bool Warmup(string path)
        {
            return ResourceManager.InvokeOnMainThread(() =>
            {
                using var asset = ResourceManager.LoadAssetCore<ShaderVariantCollection>(path);
                return WarmupCollection(asset?.Value);
            });
        }

        /// <summary>预热已有集合。调用方持有的资源引用不会被释放。</summary>
        public static bool Warmup(ShaderVariantCollection collection)
        {
            return ResourceManager.InvokeOnMainThread(() => WarmupCollection(collection));
        }

        private static bool WarmupCollection(ShaderVariantCollection collection)
        {
            if (collection == null || collection.variantCount == 0)
            {
                return false;
            }
            if (!collection.isWarmedUp)
            {
                collection.WarmUp();
            }
            return collection.isWarmedUp;
        }
    }
}
