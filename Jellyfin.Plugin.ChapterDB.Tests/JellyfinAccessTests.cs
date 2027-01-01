using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public class JellyfinAccessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewChapterServiceReadsAndSavesTheRequestedItem(bool videoOnly)
    {
        var item = new Movie { Id = Guid.NewGuid() };
        var chapters = new ChapterInfo[] { new() { Name = "Opening", StartPositionTicks = 123 } };
        var data = new Dictionary<Guid, IReadOnlyList<ChapterInfo>>();
        object manager = videoOnly ? new VideoChapterManager(data) : new ChapterManager(data);
        var access = new JellyfinAccess(new Library(item), new object(), manager);

        access.SaveChapters(item, chapters);

        Assert.Equal("Opening", Assert.Single(access.GetChapters(item)).Name);
        Assert.Equal(123, Assert.Single(data[item.Id]).StartPositionTicks);
        Assert.Equal(item.Id, Assert.Single(access.GetItems(new InternalItemsQuery())).Id);
        Assert.Empty(access.GetChapters(new Movie { Id = Guid.NewGuid() }));
    }

    [Fact]
    public void Jellyfin1010StillReadsAndSavesChapters()
    {
        var item = new Movie { Id = Guid.NewGuid() };
        var repository = new LegacyRepository();
        var access = new JellyfinAccess(new LegacyLibrary(item), repository, new LegacyChapterManager(repository));
        access.SaveChapters(item, new[] { new ChapterInfo { Name = "Legacy opening" } });
        Assert.Equal("Legacy opening", Assert.Single(access.GetChapters(item)).Name);
        Assert.Equal(item.Id, Assert.Single(access.GetItems(new InternalItemsQuery())).Id);
    }

    [Fact]
    public void FindsItemsByIdBesideAGenericOverload()
    {
        // Jellyfin's LibraryManager has GetItemById(Guid) and GetItemById<T>(Guid); 0.6.1 builds before
        // this fix threw AmbiguousMatchException, so Jellyfin could not create the plugin's tasks.
        var item = new Movie { Id = Guid.NewGuid() };
        var access = new JellyfinAccess(new LibraryWithGenericLookup(item), new object(),
            new ChapterManager(new Dictionary<Guid, IReadOnlyList<ChapterInfo>>()));
        Assert.Same(item, access.GetItem(item.Id));
        Assert.Null(access.GetItem(Guid.NewGuid()));
    }

    public class LibraryWithGenericLookup(BaseItem item)
    {
        public IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery query) => new[] { item };
        public BaseItem? GetItemById(Guid id) => id == item.Id ? item : null;
        public T? GetItemById<T>(Guid id) where T : BaseItem => GetItemById(id) as T;
    }

    public class Library(BaseItem item)
    {
        public IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery query) => new[] { item };
    }

    public class LegacyLibrary(BaseItem item)
    {
        public List<BaseItem> GetItemList(InternalItemsQuery query) => new() { item };
    }

    public class ChapterManager(Dictionary<Guid, IReadOnlyList<ChapterInfo>> data)
    {
        public IReadOnlyList<ChapterInfo> GetChapters(Guid id) => data.GetValueOrDefault(id) ?? Array.Empty<ChapterInfo>();
        public void SaveChapters(BaseItem item, IReadOnlyList<ChapterInfo> chapters) => data[item.Id] = chapters;
    }

    public class VideoChapterManager(Dictionary<Guid, IReadOnlyList<ChapterInfo>> data)
    {
        public IReadOnlyList<ChapterInfo> GetChapters(Guid id) => data.GetValueOrDefault(id) ?? Array.Empty<ChapterInfo>();
        public void SaveChapters(Video item, IReadOnlyList<ChapterInfo> chapters) => data[item.Id] = chapters;
    }

    public class LegacyRepository
    {
        public Dictionary<Guid, List<ChapterInfo>> Data { get; } = new();
        public List<ChapterInfo> GetChapters(BaseItem item) => Data.GetValueOrDefault(item.Id) ?? new();
    }

    public class LegacyChapterManager(LegacyRepository repository)
    {
        public void SaveChapters(Guid id, IReadOnlyList<ChapterInfo> chapters) => repository.Data[id] = chapters.ToList();
    }
}
