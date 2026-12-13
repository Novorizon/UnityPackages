using System;
using YooAsset;
using Object = UnityEngine.Object;

namespace Game.Resource
{
    /// <summary>一次成功加载取得的一份引用。使用 Value 后由持有者调用 Dispose。</summary>
    public sealed class Asset<T> : IDisposable where T : Object
    {
        private IDisposable owner;
        private readonly bool destroyValue;

        internal Asset(T value, IDisposable owner, bool destroyValue = false)
        {
            Value = value;
            this.owner = owner;
            this.destroyValue = destroyValue;
        }

        /// <summary>加载所得的 Unity 对象。释放完成后为 null。</summary>
        public T Value { get; private set; }

        /// <summary>只归还本次加载。工作线程调用时，释放操作排入 Unity 主线程队列。</summary>
        public void Dispose() => ResourceManager.PostToMainThread(Release);

        private void Release()
        {
            var reference = owner;
            if (reference == null)
            {
                return;
            }
            owner = null;
            var value = Value;
            Value = null;
            try
            {
                if (destroyValue && value != null)
                {
                    Object.Destroy(value);
                }
            }
            finally
            {
                // 关包时 YooAsset 可能已经归还了原生句柄。
                if (reference is not AssetHandle handle || handle.IsValid)
                {
                    reference.Dispose();
                }
            }
        }
    }
}
