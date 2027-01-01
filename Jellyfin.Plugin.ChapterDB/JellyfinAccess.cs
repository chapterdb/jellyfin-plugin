using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ChapterDB;

internal sealed class JellyfinAccess
{
    private readonly Func<InternalItemsQuery, IReadOnlyList<BaseItem>> _items;
    private readonly Func<BaseItem, IReadOnlyList<ChapterInfo>> _read;
    private readonly Action<BaseItem, IReadOnlyList<ChapterInfo>> _save;
    private readonly Func<Guid, BaseItem?>? _byId;

    public JellyfinAccess(object library, object repository, object chapterManager)
    {
        _items = Bind<Func<InternalItemsQuery, IReadOnlyList<BaseItem>>>(library, "GetItemList", typeof(InternalItemsQuery));
        // Jellyfin's LibraryManager also has a generic GetItemById<T>(Guid): ask for the non-generic one only,
        // or the lookup is ambiguous and Jellyfin cannot create the plugin's tasks.
        _byId = Find(library, "GetItemById", typeof(Guid)) is { ReturnType: var t } m
            && typeof(BaseItem).IsAssignableFrom(t)
            ? id => (BaseItem?)m.Invoke(library, new object[] { id })
            : null;
        // Jellyfin 10.11 moved chapters out of IItemRepository and changed library return types.
        if (Find(chapterManager, "GetChapters", typeof(Guid)) is not null)
        {
            var read = Bind<Func<Guid, IReadOnlyList<ChapterInfo>>>(chapterManager, "GetChapters", typeof(Guid));
            _read = item => read(item.Id);
        }
        else
        {
            _read = Bind<Func<BaseItem, IReadOnlyList<ChapterInfo>>>(repository, "GetChapters", typeof(BaseItem));
        }

        if (Find(chapterManager, "SaveChapters", typeof(BaseItem), typeof(IReadOnlyList<ChapterInfo>)) is not null)
        {
            _save = Bind<Action<BaseItem, IReadOnlyList<ChapterInfo>>>(chapterManager, "SaveChapters", typeof(BaseItem), typeof(IReadOnlyList<ChapterInfo>));
        }
        else if (Find(chapterManager, "SaveChapters", typeof(Video), typeof(IReadOnlyList<ChapterInfo>)) is not null)
        {
            var save = Bind<Action<Video, IReadOnlyList<ChapterInfo>>>(chapterManager, "SaveChapters", typeof(Video), typeof(IReadOnlyList<ChapterInfo>));
            _save = (item, chapters) => save((Video)item, chapters);
        }
        else
        {
            var save = Bind<Action<Guid, IReadOnlyList<ChapterInfo>>>(chapterManager, "SaveChapters", typeof(Guid), typeof(IReadOnlyList<ChapterInfo>));
            _save = (item, chapters) => save(item.Id, chapters);
        }
    }

    public IReadOnlyList<BaseItem> GetItems(InternalItemsQuery query) => _items(query);
    public IReadOnlyList<ChapterInfo> GetChapters(BaseItem item) => _read(item);

    public BaseItem? GetItem(Guid id)
        => _byId is not null ? _byId(id) : GetItems(new InternalItemsQuery { ItemIds = new[] { id } }).FirstOrDefault(i => i.Id == id);
    public void SaveChapters(BaseItem item, IReadOnlyList<ChapterInfo> chapters) => _save(item, chapters);

    private static T Bind<T>(object service, string name, params Type[] parameters) where T : Delegate
        => (Find(service, name, parameters) ?? throw new MissingMethodException(service.GetType().FullName, name)).CreateDelegate<T>(service);

    /// <summary>The public, non-generic instance method with exactly these parameter types.</summary>
    private static System.Reflection.MethodInfo? Find(object service, string name, params Type[] parameters)
        => service.GetType().GetMethod(name, 0, parameters);
}
