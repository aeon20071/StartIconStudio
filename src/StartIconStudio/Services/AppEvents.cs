namespace StartIconStudio.Services;

/// <summary>跨页面的轻量通知：内容变了，缓存页重新加载。</summary>
public static class AppEvents
{
    public static event Action? ContentChanged;

    public static void RaiseContentChanged() => ContentChanged?.Invoke();
}
