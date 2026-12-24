namespace StartIconStudio.Models;

/// <summary>「按开发者分组」时的一个分组：Key 是开发者名，自身就是该组内的应用列表。</summary>
public sealed class AppGroup : List<StartApp>
{
    public AppGroup(string key, IEnumerable<StartApp> items)
        : base(items)
    {
        Key = key;
    }

    public string Key { get; }

    public string CountLabel => $"{Count} 项";

    public override string ToString() => $"{Key}（{Count}）";
}
