# Resource Demo

使用当前项目的 YooAsset DefaultPackage，演示显式初始化、`LoadAssetAsync<TextAsset>`、读取 `Asset<TextAsset>.Value`、取消和 `Dispose()`。

1. 安装 Framework、官方 YooAsset 和适配包；为 DefaultPackage 配置一个 TextAsset 采集地址。
2. Package Manager 导入 **Resource Demo**，执行 Tools → Novorizon → Demos → **Create Resource Demo Scene**。
3. Play 后点击 Initialize，填写地址，再点击 Load TextAsset 查看预览。
4. Release 归还此控制器的一次引用。再次加载成功后，控制器归还上一次的引用。加载失败时保留原预览。

示例在 Editor 中创建模拟参数，在 Player 中创建离线参数，统一传给 `InitializeAsync(parameters, token)`。Editor 需要采集配置，Player 需要平台匹配的内置内容。

销毁控制器会取消待完成获取并归还自己的资源引用。资源与初始化行为见 [资源说明](../../Documentation~/Resources.md)。
